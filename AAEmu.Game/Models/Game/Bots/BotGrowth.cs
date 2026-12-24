using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Static;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The choices behind a bot's title, skill tree swaps and gear upgrades, kept apart from the game so they can be tested
/// </summary>
public static class BotGrowthRules
{
    /// <summary>
    /// A number from 0 to 99 that is always the same for one bot and one purpose
    /// </summary>
    public static int Lot(string botName, int purpose)
    {
        var hash = 17 + purpose * 7919;
        foreach (var c in botName ?? "")
            hash = unchecked(hash * 31 + char.ToLowerInvariant(c));
        return (hash % 100 + 100) % 100;
    }

    /// <summary>
    /// The title a bot shows out of the ones it earned
    /// </summary>
    /// <returns>0 for a bot that shows none</returns>
    public static uint PickTitle(IReadOnlyList<uint> earned, string botName, int showPercent)
    {
        if (earned == null || earned.Count == 0 || Lot(botName, 1) >= showPercent)
            return 0;

        return earned[Lot(botName, 2) % earned.Count];
    }

    /// <summary>
    /// The chance of a swap at one look, from the share of bots that swap on a day
    /// </summary>
    public static double SwapChance(float percentPerDay, int checkMinutes)
    {
        if (percentPerDay <= 0f || checkMinutes <= 0)
            return 0d;

        return Math.Min(1d, percentPerDay / 100d * checkMinutes / 1440d);
    }

    /// <summary>
    /// Which tree goes and which one comes. The first tree stays, it is what the bot's gear was picked for.
    /// </summary>
    /// <returns>False when the bot has fewer than two trees or every tree already</returns>
    public static bool PickSwap(AbilityType first, AbilityType second, AbilityType third, int slotRoll, int treeRoll,
        out AbilityType leaving, out AbilityType coming)
    {
        leaving = AbilityType.None;
        coming = AbilityType.None;

        var replaceable = new List<AbilityType>();
        if (second != AbilityType.None)
            replaceable.Add(second);
        if (third != AbilityType.None)
            replaceable.Add(third);
        if (first == AbilityType.None || replaceable.Count == 0)
            return false;

        var free = new List<AbilityType>();
        for (var tree = AbilityType.Fight; tree < AbilityType.None; tree++)
        {
            if (tree != first && tree != second && tree != third)
                free.Add(tree);
        }

        if (free.Count == 0)
            return false;

        leaving = replaceable[Math.Abs(slotRoll) % replaceable.Count];
        coming = free[Math.Abs(treeRoll) % free.Count];
        return true;
    }

    /// <summary>
    /// Whether a worn item is worth a regrade scroll
    /// </summary>
    public static bool MayRegrade(int grade, int maxGrade, int breakRatio, bool riskBreaking)
    {
        return grade < maxGrade && (riskBreaking || breakRatio <= 0);
    }

    /// <summary>
    /// Whether one more lunagem goes in an item. A failed try empties the item, so bots stop early.
    /// </summary>
    public static bool MaySocket(int gemsInItem, int sockets, int maxPerItem)
    {
        return gemsInItem < sockets && gemsInItem < maxPerItem;
    }
}

/// <summary>
/// What a character does about itself between fights: it shows a title, now and then swaps a skill tree, and
/// improves the gear it wears with regrade scrolls and lunagems
/// </summary>
public class BotGrowth(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>What kind of item a regrade scroll works on, as the scroll's skill names it</summary>
    private const int ScrollForWeapons = 1;
    private const int ScrollForArmor = 2;
    private const int ScrollForAccessories = 24;

    private static readonly object s_lock = new();
    private static Dictionary<int, ItemTemplate> s_scrolls;
    private static List<ItemTemplate> s_gems;
    private static List<uint> s_titles;
    private static int s_titlesShown;
    private static int s_titlesGiven;
    private static int s_swaps;
    private static int s_regrades;
    private static int s_regradesUp;
    private static int s_gemTries;
    private static int s_gemsSet;

    private DateTime _nextCheck;
    private DateTime _nextUpgrade;
    private bool _titleDone;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_titlesShown} titles shown ({s_titlesGiven} handed out), {s_swaps} skill trees swapped, "
        + $"{s_regrades} regrades ({s_regradesUp} went up), {s_gemTries} lunagem tries ({s_gemsSet} held)"
        + (s_scrolls == null ? "" : $", {s_scrolls.Count} kinds of regrade scroll and {s_gems.Count} lunagems known");

    public void Reset()
    {
        _nextCheck = default;
        _titleDone = false;
    }

    /// <summary>
    /// Called between fights
    /// </summary>
    /// <returns>The trees changed, so the bot has skills to learn</returns>
    public bool Update(Character character, DateTime now)
    {
        if (now < _nextCheck)
            return false;

        var minutes = Math.Max(1, Config.GrowthCheckMinutes);
        if (_nextCheck == default)
        {
            // Bots that log in together do not all look at themselves in the same moment
            _nextCheck = now + TimeSpan.FromSeconds(Random.Shared.Next(30, minutes * 60 + 31));
            return false;
        }

        _nextCheck = now + TimeSpan.FromMinutes(minutes);
        if (character.IsDead || character.IsInBattle || character.IsInDuel || character.SkillTask != null)
            return false;

        try
        {
            ShowTitle(character);
            var swapped = SwapTree(character, minutes);
            ImproveGear(character, now);
            return swapped;
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} had trouble looking after its character");
            return false;
        }
    }

    private void ShowTitle(Character character)
    {
        if (!Config.Titles || _titleDone)
            return;

        var titles = character.Appellations;
        if (titles.Appellations.Count == 0 && BotGrowthRules.Lot(bot.Name, 3) < Config.TitleGivePercent)
        {
            var all = Titles();
            if (all.Count > 0)
            {
                titles.Add(all[BotGrowthRules.Lot(bot.Name, 4) * 31 % all.Count]);
                Interlocked.Increment(ref s_titlesGiven);
            }
        }

        // Earning another title later makes the bot choose again
        _titleDone = true;
        var wanted = BotGrowthRules.PickTitle(titles.Appellations, bot.Name, Config.TitleShowPercent);
        if (wanted == titles.ActiveAppellation)
            return;

        bot.Send<CSChangeAppellationPacket>(stream => stream.Write(wanted));
        if (titles.ActiveAppellation == wanted && wanted != 0)
            Interlocked.Increment(ref s_titlesShown);
    }

    private bool SwapTree(Character character, int checkMinutes)
    {
        if (!Config.TreeSwaps || character.Level < Config.TreeSwapMinLevel || character.Money < Config.TreeSwapPrice)
            return false;
        if (bot.Social.Leader != null)
            return false;
        if (Random.Shared.NextDouble() >= BotGrowthRules.SwapChance(Config.TreeSwapPercentPerDay, checkMinutes))
            return false;

        uint npcObjId = 0;
        if (Config.TreeSwapNpcRadius > 0f)
        {
            var manager = WorldManager.GetAround<Npc>(character, Config.TreeSwapNpcRadius)
                .FirstOrDefault(npc => npc.Template is { AbilityChanger: true } && !npc.IsDead);
            if (manager == null)
                return false;
            npcObjId = manager.ObjId;
        }

        AbilityType leaving, coming;
        if (Config.RoleBuilds
                ? !BotBuildRules.PickSwap(BotBuilds.TreesOf(character), Random.Shared.Next(), out leaving, out coming)
                : !BotGrowthRules.PickSwap(character.Ability1, character.Ability2, character.Ability3, Random.Shared.Next(), Random.Shared.Next(), out leaving, out coming))
            return false;

        // Field order of CSSwapAbilityPacket
        bot.Send<CSSwapAbilityPacket>(stream =>
        {
            stream.WriteBc(npcObjId);
            stream.Write((byte)leaving);
            stream.Write((byte)coming);
            stream.Write(false);
        });

        if (character.Ability2 != coming && character.Ability3 != coming)
            return false;

        if (Config.TreeSwapPrice > 0)
            character.SubtractMoney(SlotType.Inventory, Config.TreeSwapPrice);
        Interlocked.Increment(ref s_swaps);
        Logger.Info($"Bot {bot.Name} swapped {leaving} for {coming} and is now {character.Ability1}/{character.Ability2}/{character.Ability3}");
        return true;
    }

    private void ImproveGear(Character character, DateTime now)
    {
        if ((!Config.Regrade && !Config.Lunagems) || now < _nextUpgrade)
            return;

        if (_nextUpgrade == default)
        {
            _nextUpgrade = now + TimeSpan.FromMinutes(Random.Shared.Next(1, Math.Max(2, Config.GearUpgradeMinutes)));
            return;
        }

        _nextUpgrade = now + TimeSpan.FromMinutes(Math.Max(1, Config.GearUpgradeMinutes));
        LookUpItems();

        var worn = character.Inventory.Equipment.Items.OfType<EquipItem>().ToList();
        if (worn.Count == 0)
            return;

        var item = worn[Random.Shared.Next(worn.Count)];
        var gemFirst = Config.Lunagems && (!Config.Regrade || Random.Shared.Next(2) == 0);
        if (gemFirst ? !SetGem(character, item) && Config.Regrade : Config.Regrade)
            RegradeItem(character, item);
    }

    private void RegradeItem(Character character, EquipItem item)
    {
        var kind = item.Template switch
        {
            WeaponTemplate => ScrollForWeapons,
            ArmorTemplate => ScrollForArmor,
            AccessoryTemplate => ScrollForAccessories,
            _ => 0
        };
        if (kind == 0 || !s_scrolls.TryGetValue(kind, out var scroll))
            return;

        var grade = ItemManager.Instance.GetGradeTemplate(item.Grade);
        if (grade == null || !BotGrowthRules.MayRegrade(item.Grade, Config.RegradeMaxGrade, grade.EnchantBreakRatio, Config.RegradeRiskBreaking))
            return;

        var price = Config.RegradeScrollPrice > 0 ? Config.RegradeScrollPrice : Math.Max(0, scroll.Price);
        var before = item.Grade;
        if (!UseOn(character, scroll, price, item))
            return;

        Interlocked.Increment(ref s_regrades);
        if (item.Grade > before)
            Interlocked.Increment(ref s_regradesUp);
    }

    /// <returns>True when a gem was tried</returns>
    private bool SetGem(Character character, EquipItem item)
    {
        if (s_gems.Count == 0)
            return false;

        var inItem = item.GemIds.Count(id => id != 0);
        if (!BotGrowthRules.MaySocket(inItem, item.GemIds.Length, Config.LunagemsPerItem))
            return false;

        var gem = s_gems[Random.Shared.Next(s_gems.Count)];
        if (!UseOn(character, gem, Math.Max(0, gem.Price), item))
            return false;

        Interlocked.Increment(ref s_gemTries);
        if (item.GemIds.Count(id => id != 0) > inItem)
            Interlocked.Increment(ref s_gemsSet);
        return true;
    }

    /// <summary>
    /// Buys a scroll or a gem and uses it on a worn item the way a client does
    /// </summary>
    private bool UseOn(Character character, ItemTemplate template, long price, EquipItem target)
    {
        if (character.Money < price || character.Inventory.Bag.FreeSlotCount < 1)
            return false;

        var skillTemplate = SkillManager.Instance.GetSkillTemplate(template.UseSkillId);
        if (skillTemplate == null)
            return false;

        var created = ItemManager.Instance.Create(template.Id, 1, 0);
        if (created == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, created))
            return false;

        var used = character.Inventory.Bag.Items.FirstOrDefault(bagItem => bagItem != null && bagItem.TemplateId == template.Id);
        if (used == null)
            return false;

        if (price > 0)
            character.SubtractMoney(SlotType.Inventory, (int)price);

        var caster = new SkillItem { ObjId = character.ObjId, ItemId = used.Id, ItemTemplateId = template.Id };
        var skill = new Skill(skillTemplate, character);
        var result = skill.Use(character, caster, new SkillCastItemTarget { ObjId = character.ObjId, Id = target.Id },
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        return result == SkillResult.Success;
    }

    private static List<uint> Titles()
    {
        return s_titles ??= CharacterManager.Instance.GetAppellationIds();
    }

    /// <summary>
    /// Finds the regrade scrolls and the lunagems once, by what their skills do
    /// </summary>
    private static void LookUpItems()
    {
        if (s_scrolls != null)
            return;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_scrolls != null)
                return;
#pragma warning restore CA1508

            var scrolls = new Dictionary<int, ItemTemplate>();
            var gems = new List<ItemTemplate>();
            foreach (var template in ItemManager.Instance.GetAllItems())
            {
                if (template.UseSkillId == 0 || template.Id == Item.DawnStone)
                    continue;

                // Bots pay for these with coins, what costs honor or badges has to be earned
                if (template.HonorPrice > 0 || template.LivingPointPrice > 0)
                    continue;

                var skill = SkillManager.Instance.GetSkillTemplate(template.UseSkillId);
                if (skill?.Effects == null)
                    continue;

                foreach (var effect in skill.Effects)
                {
                    if (effect.Template is not SpecialEffect special)
                        continue;

                    if (special.SpecialEffectTypeId == SpecialType.GradeEnchant)
                    {
                        // Among several scrolls for one kind of item the cheapest is the plain one
                        if (!scrolls.TryGetValue(special.Value3, out var known) || template.Price < known.Price)
                            scrolls[special.Value3] = template;
                    }
                    else if (special.SpecialEffectTypeId == SpecialType.ItemSocketing && template.Price <= Config.LunagemMaxPrice)
                    {
                        gems.Add(template);
                    }
                }
            }

            Logger.Info($"Bot gear upgrades: regrade scrolls {string.Join(", ", scrolls.Select(entry => $"kind {entry.Key} item {entry.Value.Id}"))}, {gems.Count} lunagems");
            s_gems = gems;
            s_scrolls = scrolls;
        }
    }
}
