using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Crafts;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>How far a bot is with making a pack</summary>
public enum BotPackMaking
{
    /// <summary>Nothing going on</summary>
    None,

    /// <summary>On the way to the workbench or working at it</summary>
    Busy,

    /// <summary>The pack is on the bot's back</summary>
    Made,

    /// <summary>The bot did not get to the workbench, lacked something or the server refused</summary>
    Failed
}

/// <summary>
/// The decisions about making a pack that need no game state, so they can be tested on their own
/// </summary>
public static class BotPackMakerRules
{
    /// <summary>
    /// What the materials a bot lacks cost it. A bot that brings a part of them itself pays that much less.
    /// </summary>
    /// <param name="fullCost">The price of all materials of a pack, in copper</param>
    /// <param name="materials">What the recipe asks for, what the bot has of it and what one piece is worth</param>
    public static int MaterialCost(int fullCost, IEnumerable<(int Need, int Have, long UnitValue)> materials)
    {
        if (fullCost <= 0)
            return 0;

        long all = 0;
        long missing = 0;
        foreach (var (need, have, unitValue) in materials)
        {
            var value = Math.Max(1, unitValue);
            all += Math.Max(0, need) * value;
            missing += Math.Max(0, need - Math.Max(0, have)) * value;
        }

        return all == 0 ? 0 : (int)(fullCost * missing / all);
    }
}

/// <summary>
/// Has a bot make the pack for a trade run at the specialty workbench of the zone, with the packet the craft window
/// sends. What it gathered itself goes into the pack first, and the rest is bought for it.
/// </summary>
public class BotPackMaker(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private enum Stage
    {
        None,
        Travelling,
        Working
    }

    /// <summary>The labor a specialty workbench asks for a pack</summary>
    public const int MakeLabor = 60;

    /// <summary>How close to the workbench a bot stands, in meters</summary>
    private const float StandDistance = 2.5f;

    /// <summary>How far around itself a bot looks for the workbench it came for, in meters</summary>
    private const float LookRadius = 12f;

    /// <summary>A bot disturbed at the workbench starts over this many times</summary>
    private const int MaxAttempts = 3;

    private static readonly TimeSpan s_workTime = TimeSpan.FromSeconds(20);

    private static volatile Dictionary<uint, Craft> s_recipes;
    private static int s_trips;
    private static int s_made;
    private static int s_notReached;
    private static int s_failed;
    private static long s_materialCost;

    private readonly BotTraveller _traveller = new(bot);
    private readonly List<(uint ItemId, int Count)> _bought = [];
    private Stage _stage;
    private Craft _craft;
    private int _attempts;
    private int _cost;
    private DateTime _workUntil;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_trips} trips to a specialty workbench, {s_made} packs made there with {Interlocked.Read(ref s_materialCost)} copper of bought materials, "
        + $"{s_notReached} workbenches not reached, {s_failed} packs that did not work out";

    /// <summary>True from setting out to the workbench until the pack is made</summary>
    public bool IsBusy => _stage != Stage.None;

    /// <summary>What the bot is doing, in a few words, for the bot list</summary>
    public string Status => _stage == Stage.Working ? "making a pack" : "going to a specialty workbench";

    /// <summary>
    /// Whether a pack has a recipe and a workbench for it is in reach
    /// </summary>
    public static bool CanMake(Character character, uint packTemplateId)
    {
        return Recipes().TryGetValue(packTemplateId, out var craft)
               && BotCrafter.NearestBench(BotCrafter.Benches(character.ParentWorld), craft.ReqDoodadId, character.Transform.World.Position,
                   Config.PackBenchMaxDistance) != null;
    }

    /// <summary>
    /// Sends the bot to the workbench a pack is made at
    /// </summary>
    /// <returns>False when nothing makes the pack or no such workbench is in reach</returns>
    public bool Start(Character character, uint packTemplateId, DateTime now)
    {
        Reset();
        if (!Recipes().TryGetValue(packTemplateId, out var craft))
            return false;

        var position = character.Transform.World.Position;
        var bench = BotCrafter.NearestBench(BotCrafter.Benches(character.ParentWorld), craft.ReqDoodadId, position, Config.PackBenchMaxDistance);
        if (bench == null || !_traveller.TravelTo(character, BotTravelRules.StandOff(position, bench.Value, StandDistance), now))
            return false;

        _craft = craft;
        _attempts = 0;
        _stage = Stage.Travelling;
        Interlocked.Increment(ref s_trips);
        return true;
    }

    /// <summary>
    /// Advances the work by one tick. Called while the bot is on its own and not fighting.
    /// </summary>
    public BotPackMaking Update(Character character, DateTime now)
    {
        switch (_stage)
        {
            case Stage.Travelling:
                if (_traveller.Update(character, now))
                    return BotPackMaking.Busy;
                if (_traveller.Arrived)
                    return Work(character, now);

                Interlocked.Increment(ref s_notReached);
                Reset();
                return BotPackMaking.Failed;

            case Stage.Working:
                if (BotPackRunner.TradePackOf(character) != null)
                {
                    Interlocked.Increment(ref s_made);
                    Interlocked.Add(ref s_materialCost, _cost);
                    if (_cost > 0)
                        character.SubtractMoney(SlotType.Inventory, _cost, ItemTaskType.StoreBuy);
                    _bought.Clear();
                    Reset();
                    return BotPackMaking.Made;
                }

                if ((character.SkillTask != null || character.Craft.IsCrafting) && now < _workUntil)
                    return BotPackMaking.Busy;

                PutBack(character);
                return Work(character, now);

            default:
                return BotPackMaking.None;
        }
    }

    /// <summary>
    /// Forgets the pack, for when the bot dies or leaves the world. Does not touch the mover.
    /// </summary>
    public void Reset()
    {
        _traveller.Reset();
        _stage = Stage.None;
        _craft = null;
        _bought.Clear();
        _cost = 0;
    }

    /// <summary>
    /// Starts the craft at the workbench the bot stands at
    /// </summary>
    private BotPackMaking Work(Character character, DateTime now)
    {
        var bench = WorldManager.GetAround<Doodad>(character, LookRadius)
            .Where(doodad => doodad != null && doodad.TemplateId == _craft.ReqDoodadId)
            .MinBy(doodad => character.GetDistanceTo(doodad));
        var labor = SkillManager.Instance.GetSkillTemplate(_craft.SkillId)?.ConsumeLaborPower ?? 0;
        if (bench == null || _attempts++ >= MaxAttempts
            || !BotFarmerRules.CanAffordLabor(character.LaborPower, labor + BotPackRunner.SellLabor, Config.LaborReserve, Config.FreeLabor)
            || !BotGatherer.EnsureLabor(character, _craft.SkillId) || !Stock(character))
        {
            Interlocked.Increment(ref s_failed);
            Reset();
            return BotPackMaking.Failed;
        }

        bot.Mover.Stop();
        bot.Mover.Look(bench.Transform.World.Position);
        var craftId = _craft.Id;
        var benchObjId = bench.ObjId;
        // Field order of CSExecuteCraft
        bot.Send<CSExecuteCraft>(stream =>
        {
            stream.Write(craftId);
            stream.WriteBc(benchObjId);
            stream.Write(1);
        });

        _stage = Stage.Working;
        _workUntil = now + s_workTime;
        return BotPackMaking.Busy;
    }

    /// <summary>
    /// Fills up the bag with what the recipe asks for and the bot does not have. It pays once the pack is made.
    /// </summary>
    private bool Stock(Character character)
    {
        var bag = character.Inventory.Bag;
        if (bag.FreeSlotCount < _craft.CraftMaterials.Count + 2)
            return false;

        var materials = _craft.CraftMaterials.Select(material =>
        {
            var template = ItemManager.Instance.GetTemplate(material.ItemId);
            return (material.ItemId, material.Amount, Have: character.Inventory.GetItemsCount(SlotType.Inventory, material.ItemId),
                Value: template == null ? 0 : BotTrader.FairValue(template.Refund, template.Price));
        }).ToList();

        var cost = BotPackMakerRules.MaterialCost(Config.PackCost, materials.Select(material => (material.Amount, material.Have, material.Value)));
        _cost = BotPackRunner.PackCharge(character.Money, cost, Config.PackCostRequired);
        if (_cost < 0)
            return false;

        foreach (var (itemId, amount, have, _) in materials)
        {
            var missing = amount - have;
            if (missing <= 0)
                continue;
            if (!bag.AcquireDefaultItem(ItemTaskType.StoreBuy, itemId, missing))
            {
                PutBack(character);
                return false;
            }

            _bought.Add((itemId, missing));
        }

        return true;
    }

    /// <summary>
    /// Takes out of the bag again what was bought for a pack that did not work out
    /// </summary>
    private void PutBack(Character character)
    {
        foreach (var (itemId, count) in _bought)
            character.Inventory.Bag.ConsumeItem(ItemTaskType.Destroy, itemId, count, null);
        _bought.Clear();
    }

    /// <summary>
    /// The recipes for packs that are made at a workbench, by the pack
    /// </summary>
    private static Dictionary<uint, Craft> Recipes()
    {
        var known = s_recipes;
        if (known != null)
            return known;

        var recipes = new Dictionary<uint, Craft>();
        foreach (var craft in CraftManager.Instance.GetCrafts())
        {
            if (craft.ReqDoodadId == 0 || craft.CraftProducts.Count != 1 || craft.CraftMaterials.Count == 0 || craft.ActabilityLimit > 0)
                continue;

            var packId = craft.CraftProducts[0].ItemId;
            if (BotPackRunner.IsTradePack(ItemManager.Instance.GetTemplate(packId)))
                recipes.TryAdd(packId, craft);
        }

        s_recipes = recipes;
        Logger.Info($"Bot pack making: {recipes.Count} packs have a recipe for a workbench");
        return recipes;
    }
}
