using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Auction;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What kind of thing a bot saves its money for</summary>
public enum BotGoalKind
{
    Wagon,
    Ship,
    Glider,
    Mount
}

/// <summary>The one thing a bot saves its money for</summary>
public sealed record BotGoal(BotGoalKind Kind, uint ItemId, long Price);

/// <summary>
/// The decisions about savings that need no game state, so they can be tested on their own
/// </summary>
public static class BotSavingsRules
{
    /// <summary>
    /// What a bot puts away for its goal out of what it has beyond its reserve
    /// </summary>
    public static long SetAside(long money, long reserve, long price, int sharePercent)
    {
        return Math.Min(Math.Max(0, price), Math.Max(0, money - reserve) * Math.Clamp(sharePercent, 0, 100) / 100);
    }

    /// <summary>Whether a bot can pay for its goal and still has its reserve afterwards</summary>
    public static bool CanAfford(long money, long reserve, long price) => money >= reserve + price;

    /// <summary>How far a bot is with its savings, from 0 to 100</summary>
    public static int Progress(long money, long reserve, long price)
    {
        return price <= 0 ? 100 : (int)Math.Clamp(Math.Max(0, money - reserve) * 100 / price, 0, 100);
    }

    /// <summary>
    /// The best glider a bot of a level can fly with, when that is better than the one it has
    /// </summary>
    /// <param name="ownedLevel">The highest level any glider of the bot asks for</param>
    /// <param name="lot">A number from 0 to 99 that stays the same for one bot</param>
    /// <returns>Null when it has as good a one already</returns>
    public static GliderCandidate? BetterGlider(IEnumerable<GliderCandidate> gliders, int level, int ownedLevel, int lot)
    {
        var better = gliders.Where(glider => glider.Price > 0 && glider.LevelRequirement <= level && glider.LevelRequirement > ownedLevel).ToList();
        if (better.Count == 0)
            return null;

        var top = better.Max(glider => glider.LevelRequirement);
        var best = better.Where(glider => glider.LevelRequirement == top).OrderBy(glider => glider.Id).ToList();
        return best[lot % best.Count];
    }

    /// <summary>
    /// Whether an item name is that of a grown animal to ride on
    /// </summary>
    public static bool IsMountName(string itemName, IEnumerable<string> words)
    {
        if (string.IsNullOrWhiteSpace(itemName) || itemName.Contains(" pet", StringComparison.OrdinalIgnoreCase)
            || itemName.Contains("mirage", StringComparison.OrdinalIgnoreCase))
            return false;

        return BotPetRules.IsPetName(itemName, words);
    }
}

/// <summary>
/// Gives a bot something to save its money for. It keeps a share of what it earns out of the auction house until it can pay
/// for a wagon, a ship, a better glider or a special mount.
/// </summary>
public class BotSavings(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private static readonly TimeSpan s_interval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_mailTime = TimeSpan.FromHours(1);
    private static readonly int[] s_reached = new int[4];
    private static int s_fromAuction;
    private static volatile IReadOnlyList<GliderCandidate> s_gliders;
    private static volatile IReadOnlyList<(uint Id, int Price)> s_mounts;

    private volatile BotGoal _goal;
    private DateTime _nextCheck;
    private DateTime _onItsWayUntil;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics
    {
        get
        {
            var goals = BotManager.Instance.GetBots().Select(other => other.Brain.Savings._goal).Where(goal => goal != null).ToList();
            return $"{goals.Count} bots save for something ({string.Join(", ", goals.GroupBy(goal => goal.Kind).OrderBy(group => group.Key).Select(group => $"{group.Count()} {NameOf(group.Key)}"))}), "
                   + $"bought {s_reached[(int)BotGoalKind.Wagon]} wagons, {s_reached[(int)BotGoalKind.Ship]} ships, {s_reached[(int)BotGoalKind.Glider]} gliders and "
                   + $"{s_reached[(int)BotGoalKind.Mount]} mounts with their savings, {s_fromAuction} of them at the auction house";
        }
    }

    /// <summary>What the bot saves for, null when it has everything it wants</summary>
    public BotGoal Goal => _goal;

    /// <summary>What the bot saves for and how far it is, for /bot info with its name</summary>
    public string Describe(Character character)
    {
        if (_goal is not { } goal)
            return "nothing";

        return $"{TitleOf(goal)}, {BotSavingsRules.Progress(character.Money, PlainReserve(character), goal.Price)}% of {goal.Price} copper";
    }

    /// <summary>
    /// The money a bot does not spend on things it does not need, which grows with what it puts away for its goal
    /// </summary>
    public long Reserve(Character character)
    {
        var reserve = PlainReserve(character);
        return _goal is { } goal ? reserve + BotSavingsRules.SetAside(character.Money, reserve, goal.Price, Config.SavingsPercent) : reserve;
    }

    private static long PlainReserve(Character character)
    {
        return Config.Budget ? BotPopulationRules.Reserve(character.Level, Config.BudgetReservePerLevel) : 0;
    }

    public void Reset()
    {
        _goal = null;
        _nextCheck = default;
        _onItsWayUntil = default;
    }

    /// <summary>
    /// Looks after the goal of the bot, called between fights
    /// </summary>
    public void Update(Character character, DateTime now)
    {
        if (now < _nextCheck)
            return;
        _nextCheck = now + s_interval + TimeSpan.FromSeconds(Random.Shared.Next(20));

        try
        {
            // The glider is in the bag while a pack is on the back
            if (!Config.Savings || bot.Brain.PackRunner.IsBusy || bot.Brain.Glider.IsAirborne || BotPackRunner.TradePackOf(character) != null)
                return;

            WearBetterGlider(character);
            _goal = PickGoal(character);
            if (_goal is not { } goal || now < _onItsWayUntil || character.Inventory.Bag.FreeSlotCount < 2
                || !BotSavingsRules.CanAfford(character.Money, PlainReserve(character), goal.Price))
                return;

            if (!Buy(character, goal))
                return;

            Reached(character, goal);
            WearBetterGlider(character);
            _goal = PickGoal(character);
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} had trouble with its savings");
        }
    }

    /// <summary>
    /// The cheapest lot at the auction house that is what the bot saves for
    /// </summary>
    public AuctionLot FindLot(Character character, DateTime now)
    {
        if (_goal is not { } goal || now < _onItsWayUntil)
            return null;

        var budget = Math.Min(goal.Price, character.Money - PlainReserve(character));
        return AuctionManager.Instance.AuctionLots.Values
            .Where(lot => lot.Item?.TemplateId == goal.ItemId && lot.ClientId != character.Id && lot.DirectMoney > 0 && lot.DirectMoney <= budget
                          && lot.EndTime > now.AddMinutes(1))
            .MinBy(lot => lot.DirectMoney);
    }

    /// <summary>The goal comes by mail, so the bot does not buy a second one meanwhile</summary>
    public void Ordered(Character character, DateTime now)
    {
        if (_goal is not { } goal)
            return;

        _onItsWayUntil = now + s_mailTime;
        Interlocked.Increment(ref s_fromAuction);
        Reached(character, goal);
    }

    private void Reached(Character character, BotGoal goal)
    {
        Interlocked.Increment(ref s_reached[(int)goal.Kind]);
        var title = TitleOf(goal);
        Logger.Info($"Bot {bot.Name} saved up for {title} and bought it");
        bot.Social.Chatter.React(character, BotChatEvent.GoalReached, title, Config.SavingsChatPercent);
    }

    private BotGoal PickGoal(Character character)
    {
        if (Config.PackRuns && Config.GiveCarts && Config.PackCartPrice > 0 && BotCart.IsDriver(bot, character) && !BotCart.HasWagon(character))
            return new BotGoal(BotGoalKind.Wagon, BotCart.WagonItemId, Config.PackCartPrice);

        if (Config.GiveShips && Config.ShipPrice > 0 && BotSailor.IsSailor(bot, character) && !BotSailor.OwnsShip(character))
            return new BotGoal(BotGoalKind.Ship, BotSailor.ShipItemId, Config.ShipPrice);

        if (Config.Gliders && Config.GliderItemId == 0
            && BotSavingsRules.BetterGlider(Gliders(), character.Level, OwnedGliders(character).Select(item => item.Template.LevelRequirement).DefaultIfEmpty(0).Max(),
                BotGrowthRules.Lot(bot.Name, 11)) is { } glider)
            return new BotGoal(BotGoalKind.Glider, glider.Id, glider.Price);

        if (Config.Mounts && Config.MountItemId == 0 && character.Level >= Config.SavingsMountMinLevel && BotGrowthRules.Lot(bot.Name, 12) < Config.SavingsMountPercent
            && !character.Inventory.Bag.Items.Any(item => item != null && IsSpecialMount(item.TemplateId)))
        {
            var mounts = Mounts().Where(mount => BotPet.CanCall(character, mount.Id)).ToList();
            if (mounts.Count > 0)
            {
                var mount = mounts[BotGrowthRules.Lot(bot.Name, 13) % mounts.Count];
                return new BotGoal(BotGoalKind.Mount, mount.Id, mount.Price);
            }
        }

        return null;
    }

    /// <summary>
    /// No merchant sells these, so the bot pays what the thing is worth
    /// </summary>
    private bool Buy(Character character, BotGoal goal)
    {
        if (!character.Inventory.Bag.AcquireDefaultItem(ItemTaskType.StoreBuy, goal.ItemId, 1))
            return false;

        character.SubtractMoney(SlotType.Inventory, (int)goal.Price, ItemTaskType.StoreBuy);
        return true;
    }

    #region Gliders and mounts

    private static List<Item> OwnedGliders(Character character)
    {
        var gliders = character.Inventory.Bag.Items.Where(item => item != null && BotGliderRules.IsGlider(item.Template)).ToList();
        if (BotGlider.WornGlider(character) is { } worn)
            gliders.Add(worn);
        return gliders;
    }

    /// <summary>
    /// Puts on the better glider from the bag and throws the old one away
    /// </summary>
    private static void WearBetterGlider(Character character)
    {
        if (BotGlider.WornGlider(character) is not { } worn)
            return;

        var better = character.Inventory.Bag.Items
            .Where(item => item != null && BotGliderRules.IsGlider(item.Template) && item.Template.LevelRequirement <= character.Level)
            .MaxBy(item => item.Template.LevelRequirement);
        if (better == null || better.Template.LevelRequirement <= worn.Template.LevelRequirement)
            return;

        if (character.Inventory.SplitOrMoveItem(ItemTaskType.SwapItems, better.Id, SlotType.Inventory, (byte)better.Slot, worn.Id, SlotType.Equipment, (byte)EquipmentItemSlot.Backpack)
            && BotGlider.WornGlider(character)?.Id == better.Id)
            character.Inventory.Bag.ConsumeItem(ItemTaskType.Destroy, worn.TemplateId, 1, worn);
    }

    /// <summary>The gliders somebody can make, others are gifts or prizes</summary>
    private static IReadOnlyList<GliderCandidate> Gliders()
    {
        if (s_gliders is { } known)
            return known;

        var crafted = CraftManager.Instance.GetCrafts().SelectMany(craft => craft.CraftProducts).Select(product => product.ItemId).ToHashSet();
        return s_gliders = BotGlider.Gliders().Where(glider => glider.Price > 0 && crafted.Contains(glider.Id)).ToList();
    }

    /// <summary>Whether an item is one of the mounts bots save for</summary>
    public static bool IsSpecialMount(uint itemId) => Mounts().Any(mount => mount.Id == itemId);

    private static IReadOnlyList<(uint Id, int Price)> Mounts()
    {
        if (s_mounts is { } known)
            return known;

        var found = new List<(uint Id, int Price)>();
        foreach (var template in ItemManager.Instance.GetAllItems())
        {
            if (template is SummonMateTemplate { UseSkillId: > 0, NpcId: > 0 } && template.Price >= Config.SavingsMountMinPrice
                && BotSavingsRules.IsMountName(LocalizationManager.Instance.Get("items", "name", template.Id, template.Name ?? ""), Config.SavingsMountWords))
                found.Add((template.Id, template.Price));
        }

        Logger.Info($"Bot savings: {found.Count} mounts to save for ({string.Join(", ", found.Select(mount => mount.Id))})");
        return s_mounts = found;
    }

    #endregion

    private static string NameOf(BotGoalKind kind) => kind.ToString().ToLowerInvariant();

    private static string TitleOf(BotGoal goal)
    {
        return goal.Kind switch
        {
            BotGoalKind.Wagon => "Farm Wagon",
            BotGoalKind.Ship => "Clipper",
            _ => LocalizationManager.Instance.Get("items", "name", goal.ItemId, "")
        };
    }
}
