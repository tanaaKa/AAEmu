using System.Collections.Concurrent;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Crafts;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about crafting that need no game state, so they can be tested on their own
/// </summary>
public static class BotCraftRules
{
    /// <summary>How many times a recipe can be made from what is in the bag</summary>
    public static int Batches(IEnumerable<(int Need, int Have)> materials, int maxBatch)
    {
        var batches = Math.Max(0, maxBatch);
        foreach (var (need, have) in materials)
        {
            if (need > 0)
                batches = Math.Min(batches, Math.Max(0, have) / need);
        }

        return batches;
    }

    /// <summary>What the materials a bot does not have for one batch would cost</summary>
    public static long MissingCost(IEnumerable<(int Need, int Have, long UnitValue)> materials)
    {
        long cost = 0;
        foreach (var (need, have, unitValue) in materials)
            cost += Math.Max(0, need - Math.Max(0, have)) * Math.Max(0, unitValue);

        return cost;
    }

    /// <summary>A thing is worth making for sale when it sells for clearly more than what goes into it</summary>
    public static bool WorthSelling(long productValue, long materialValue, int minProfitPercent)
    {
        return productValue > 0 && productValue * 100 >= materialValue * (100 + Math.Max(0, minProfitPercent));
    }

    /// <summary>
    /// A bot buys what it lacks for a recipe when it has most of it already and can pay for the rest
    /// </summary>
    /// <param name="missingCost">What the missing materials cost</param>
    /// <param name="materialValue">What all materials of one batch are worth</param>
    /// <param name="budget">What the bot may spend</param>
    /// <param name="maxMissingPercent">The largest share of the materials, by value, a bot buys</param>
    public static bool WorthBuyingFor(long missingCost, long materialValue, long budget, int maxMissingPercent)
    {
        return missingCost > 0 && missingCost <= budget && missingCost * 100 <= materialValue * Math.Clamp(maxMissingPercent, 0, 100);
    }

    /// <summary>A lot of materials is fairly priced when one piece costs no more than a markup on what it is worth</summary>
    public static bool FairMaterialPrice(long lotPrice, int count, long fairUnitValue, int maxMarkupPercent)
    {
        if (lotPrice <= 0 || count <= 0 || fairUnitValue <= 0)
            return false;

        return lotPrice * 100 <= fairUnitValue * count * Math.Max(100, maxMarkupPercent);
    }

    /// <summary>
    /// How much a bot wants to make a recipe, higher is better. Something it will use itself comes first, then its
    /// favourite vocation, then the profit.
    /// </summary>
    public static long Score(bool ownUse, bool favouriteVocation, long profit)
    {
        return (ownUse ? 1_000_000_000L : 0) + (favouriteVocation ? 100_000_000L : 0) + Math.Clamp(profit, 0, 99_999_999L);
    }

    /// <summary>The vocation a bot likes best, decided by its name so that it stays the same</summary>
    public static int FavouriteVocation(string botName, IReadOnlyList<int> vocations)
    {
        if (vocations == null || vocations.Count == 0)
            return 0;

        var hash = 17;
        foreach (var c in botName ?? "")
            hash = unchecked(hash * 41 + char.ToLowerInvariant(c));

        return vocations[(hash % vocations.Count + vocations.Count) % vocations.Count];
    }
}

/// <summary>
/// Has a bot make things at a workbench from what it carries, the way a player does it with the craft window.
/// Ore becomes ingots and logs become lumber by the same recipes as gear, potions and food. What a bot lacks for
/// a recipe it buys at the auction house, and what it makes and does not need goes up for sale there.
/// </summary>
public class BotCrafter(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private enum Stage
    {
        None,
        Travelling,
        Working
    }

    /// <summary>The vocations a bot can take a liking to, by their number in the game data</summary>
    private static readonly int[] s_vocations =
    [
        (int)ActabilityType.Alchemy, (int)ActabilityType.Cooking, (int)ActabilityType.Handicrafts, (int)ActabilityType.Metalwork,
        (int)ActabilityType.Masonry, (int)ActabilityType.Tailoring, (int)ActabilityType.Leatherwork, (int)ActabilityType.Weaponry,
        (int)ActabilityType.Carpentry, (int)ActabilityType.Machining, (int)ActabilityType.Printing
    ];

    /// <summary>How close to a workbench a bot stands, in meters</summary>
    private const float BenchReach = 6f;

    /// <summary>Most recipes a bot looks at in one go</summary>
    private const int MaxCandidates = 300;

    private static readonly TimeSpan s_planKept = TimeSpan.FromHours(2);

    private static volatile Dictionary<uint, List<Craft>> s_byMaterial;
    private static readonly ConcurrentDictionary<uint, Dictionary<uint, List<JVector>>> s_benches = new();

    private static int s_recipes = -1;
    private static int s_plans;
    private static int s_trips;
    private static int s_made;
    private static int s_batches;
    private static int s_noBench;
    private static int s_failed;
    private static int s_materialsWanted;
    private static int s_materialsBought;
    private static int s_forSale;
    private static long s_nextErrorLog;

    private readonly BotTraveller _traveller = new(bot);
    private Stage _stage;
    private Craft _craft;
    private bool _ownUse;
    private int _batches;
    private int _productBefore;
    private DateTime _nextPlan;
    private DateTime _workUntil;
    private DateTime _planUntil;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{(Config.Crafting ? "on" : "off")}, {(s_recipes < 0 ? "recipes not looked up yet" : $"{s_recipes} recipes known")}, " +
        $"{s_plans} recipes picked, {s_trips} trips to a workbench, {s_batches} batches made ({s_made} items), {s_noBench} without a workbench in reach, " +
        $"{s_failed} that did not work, {s_materialsWanted} times short of materials, {s_materialsBought} lots of materials bought, " +
        $"{s_forSale} kinds of product put aside for the auction house";

    /// <summary>Materials the bot is keeping for the recipe it has in mind, which it neither sells nor throws out</summary>
    public HashSet<uint> Reserved { get; } = [];

    /// <summary>Materials the bot wants to buy for that recipe, with how many of each</summary>
    public Dictionary<uint, int> Wanted { get; } = [];

    /// <summary>Things the bot made to sell</summary>
    public HashSet<uint> ForSale { get; } = [];

    /// <summary>True while the bot is on its way to a workbench or working at one</summary>
    public bool IsBusy => _stage != Stage.None;

    /// <summary>
    /// The materials a character is keeping for a recipe. Null for anyone who is not a bot.
    /// </summary>
    public static HashSet<uint> ReservedBy(Character character)
    {
        return BotManager.Instance.GetBot(character.Name)?.Brain.Crafter.Reserved;
    }

    /// <summary>
    /// Tells the crafter that materials it wanted were bought and are on their way by mail
    /// </summary>
    public void Bought(uint templateId, int count)
    {
        Interlocked.Increment(ref s_materialsBought);
        if (!Wanted.TryGetValue(templateId, out var wanted))
            return;

        if (wanted <= count)
            Wanted.Remove(templateId);
        else
            Wanted[templateId] = wanted - count;
    }

    /// <summary>
    /// Advances the crafting by one tick. Called while the bot is on its own and not fighting.
    /// </summary>
    /// <returns>True while the bot is busy with it and should do nothing else</returns>
    public bool Update(Character character, DateTime now)
    {
        if (!Config.Crafting)
        {
            if (_stage != Stage.None)
                Reset();
            return false;
        }

        try
        {
            switch (_stage)
            {
                case Stage.Travelling:
                    if (_traveller.Update(character, now))
                        return true;
                    if (!_traveller.Arrived)
                    {
                        Interlocked.Increment(ref s_failed);
                        _stage = Stage.None;
                        return false;
                    }

                    return StartWork(character, now);
                case Stage.Working:
                    if ((character.SkillTask != null || character.Craft.IsCrafting) && now < _workUntil)
                        return true;

                    Finish(character);
                    return false;
                default:
                    if (now < _nextPlan)
                        return false;

                    var minutes = Math.Max(1, Config.CraftCheckMinutes);
                    _nextPlan = now + TimeSpan.FromMinutes(minutes * (0.75 + Random.Shared.NextDouble() * 0.5));
                    return Plan(character, now);
            }
        }
        catch (Exception e)
        {
            var ticks = DateTime.UtcNow.Ticks;
            var next = Interlocked.Read(ref s_nextErrorLog);
            if (ticks >= next && Interlocked.CompareExchange(ref s_nextErrorLog, ticks + TimeSpan.TicksPerMinute, next) == next)
                Logger.Warn(e, $"Bot {bot.Name} had trouble crafting");

            _traveller.Cancel(false);
            _stage = Stage.None;
            return false;
        }
    }

    /// <summary>
    /// Looks through the recipes that use something the bot carries and picks one to make now, or one to buy the rest for
    /// </summary>
    private bool Plan(Character character, DateTime now)
    {
        // A plan the bot could not finish in a couple of hours is dropped, and its materials are free again
        if (now >= _planUntil)
        {
            Reserved.Clear();
            Wanted.Clear();
        }

        var byMaterial = Recipes();
        var have = new Dictionary<uint, int>();
        foreach (var item in character.Inventory.Bag.Items.ToList())
            have[item.TemplateId] = have.GetValueOrDefault(item.TemplateId) + item.Count;

        var candidates = new HashSet<Craft>();
        foreach (var templateId in have.Keys)
        {
            if (!byMaterial.TryGetValue(templateId, out var crafts))
                continue;
            foreach (var craft in crafts)
            {
                if (candidates.Count < MaxCandidates)
                    candidates.Add(craft);
            }
        }

        if (candidates.Count == 0)
            return false;

        var market = BotTrader.MarketPrices();
        var questItems = BotOutfitter.QuestItems(character);
        var favourite = BotCraftRules.FavouriteVocation(bot.Name, s_vocations);
        var budget = Config.Budget
            ? BotPopulationRules.ForWhims(character.Money, BotPopulationRules.Reserve(character.Level, Config.BudgetReservePerLevel))
            : character.Money;
        var position = character.Transform.World.Position;
        var benches = Benches(character.ParentWorld);

        Craft makeNow = null;
        var makeScore = long.MinValue;
        var makeBatches = 0;
        var makeOwnUse = false;
        JVector? makeBench = null;
        Craft buyFor = null;
        var buyScore = long.MinValue;

        foreach (var craft in candidates)
        {
            var skill = SkillManager.Instance.GetSkillTemplate(craft.SkillId);
            if (skill == null || craft.CraftProducts.Count == 0 || craft.IsPack || craft.ResultsInBackpack)
                continue;

            var vocation = skill.ActabilityGroupId;
            var points = vocation > 0 ? character.Actability.Actabilities.GetValueOrDefault((uint)vocation)?.Point ?? 0 : 0;
            if (craft.ActabilityLimit > points)
                continue;

            long productValue = 0;
            var ownUse = false;
            foreach (var product in craft.CraftProducts)
            {
                var template = ItemManager.Instance.GetTemplate(product.ItemId);
                if (template == null)
                    continue;

                productValue += ValueOf(template, market) * Math.Max(1, product.Amount);
                ownUse |= BotOutfitter.WantsGear(character, template, 0)
                          || (BotConsumables.IsConsumable(template) && template.LevelRequirement <= character.Level
                              && have.GetValueOrDefault(template.Id) < Config.ConsumableStock);
            }

            long materialValue = 0;
            var needed = false;
            var inputs = new List<(int Need, int Have, long UnitValue)>();
            foreach (var material in craft.CraftMaterials)
            {
                var template = ItemManager.Instance.GetTemplate(material.ItemId);
                needed |= questItems.Contains(material.ItemId) || (template != null && BotConsumables.IsConsumable(template));
                var unit = template == null ? 0 : ValueOf(template, market);
                inputs.Add((material.Amount, have.GetValueOrDefault(material.ItemId), unit));
                materialValue += unit * material.Amount;
            }

            // What a quest asks for and what the bot eats and drinks does not go into a recipe
            if (needed)
                continue;

            if (!ownUse && !(Config.CraftForSale && BotCraftRules.WorthSelling(productValue, materialValue, Config.CraftMinProfitPercent)))
                continue;

            var score = BotCraftRules.Score(ownUse, vocation == favourite, productValue - materialValue);
            var batches = BotCraftRules.Batches(inputs.Select(input => (input.Need, input.Have)), Config.CraftMaxBatch);
            if (batches > 0)
            {
                if (score <= makeScore)
                    continue;

                // A recipe without a workbench is made on the spot
                JVector? bench = null;
                if (craft.ReqDoodadId != 0)
                {
                    bench = NearestBench(benches, craft.ReqDoodadId, position, Config.CraftMaxDistance);
                    if (bench == null)
                    {
                        Interlocked.Increment(ref s_noBench);
                        continue;
                    }
                }

                makeNow = craft;
                makeScore = score;
                makeBatches = batches;
                makeOwnUse = ownUse;
                makeBench = bench;
            }
            else if (Config.CraftBuyMaterials && score > buyScore
                     && BotCraftRules.WorthBuyingFor(BotCraftRules.MissingCost(inputs), materialValue, budget, Config.CraftMaxMissingPercent))
            {
                buyFor = craft;
                buyScore = score;
            }
        }

        if (makeNow != null)
        {
            Keep(makeNow, now);
            Wanted.Clear();
            _craft = makeNow;
            _batches = makeBatches;
            _ownUse = makeOwnUse;
            Interlocked.Increment(ref s_plans);

            if (makeBench == null)
                return StartWork(character, now);

            if (!_traveller.TravelTo(character, BotTravelRules.StandOff(position, makeBench.Value, 2.5f), now))
            {
                Interlocked.Increment(ref s_failed);
                return false;
            }

            _stage = Stage.Travelling;
            Interlocked.Increment(ref s_trips);
            return true;
        }

        if (buyFor != null)
        {
            // The auction house helper buys what is missing on the bot's next turn there
            Keep(buyFor, now);
            Wanted.Clear();
            foreach (var material in buyFor.CraftMaterials)
            {
                var missing = material.Amount - have.GetValueOrDefault(material.ItemId);
                if (missing > 0)
                    Wanted[material.ItemId] = missing;
            }

            Interlocked.Increment(ref s_materialsWanted);
        }

        return false;
    }

    private void Keep(Craft craft, DateTime now)
    {
        Reserved.Clear();
        foreach (var material in craft.CraftMaterials)
            Reserved.Add(material.ItemId);
        _planUntil = now + s_planKept;
    }

    /// <summary>
    /// Starts the craft the way the craft window does it, with the workbench the bot stands at
    /// </summary>
    private bool StartWork(Character character, DateTime now)
    {
        _stage = Stage.None;
        var craft = _craft;
        if (craft == null)
            return false;

        uint benchObjId = 0;
        if (craft.ReqDoodadId != 0)
        {
            Doodad bench = null;
            var benchDistance = float.MaxValue;
            foreach (var doodad in WorldManager.GetAround<Doodad>(character, BenchReach * 2f))
            {
                if (doodad == null || doodad.TemplateId != craft.ReqDoodadId)
                    continue;

                var distance = character.GetDistanceTo(doodad);
                if (distance < benchDistance)
                {
                    bench = doodad;
                    benchDistance = distance;
                }
            }

            if (bench == null)
            {
                Interlocked.Increment(ref s_noBench);
                return false;
            }

            benchObjId = bench.ObjId;
        }

        var cost = SkillManager.Instance.GetSkillTemplate(craft.SkillId)?.ConsumeLaborPower ?? 0;
        if (!BotFarmerRules.CanAffordLabor(character.LaborPower, cost * _batches, Config.LaborReserve, Config.FreeLabor)
            || !BotGatherer.EnsureLabor(character, craft.SkillId))
            return false;

        var product = craft.CraftProducts[0].ItemId;
        _productBefore = character.Inventory.GetItemsCount(product);
        bot.Mover.Stop();
        var craftId = craft.Id;
        var count = _batches;
        // Field order of CSExecuteCraft
        bot.Send<CSExecuteCraft>(stream =>
        {
            stream.Write(craftId);
            stream.WriteBc(benchObjId);
            stream.Write(count);
        });

        _stage = Stage.Working;
        _workUntil = now + TimeSpan.FromSeconds(15 + 20 * _batches);
        return true;
    }

    private void Finish(Character character)
    {
        _stage = Stage.None;
        var craft = _craft;
        _craft = null;
        Reserved.Clear();
        Wanted.Clear();
        if (craft == null)
            return;

        var product = craft.CraftProducts[0].ItemId;
        var made = character.Inventory.GetItemsCount(product) - _productBefore;
        if (made <= 0)
        {
            Interlocked.Increment(ref s_failed);
            return;
        }

        Interlocked.Add(ref s_made, made);
        Interlocked.Add(ref s_batches, Math.Max(1, made / Math.Max(1, craft.CraftProducts[0].Amount)));
        if (!_ownUse)
        {
            foreach (var entry in craft.CraftProducts)
            {
                if (ForSale.Add(entry.ItemId))
                    Interlocked.Increment(ref s_forSale);
            }
        }

        var name = LocalizationManager.Instance.Get("items", "name", product, "");
        Logger.Info($"Bot {bot.Name} made {made} x {name} ({product}) with recipe {craft.Id}, {(_ownUse ? "for itself" : "to sell")}");
    }

    /// <summary>
    /// What one piece is worth to a crafter, which is the lowest buyout at the auction house and otherwise the usual value
    /// </summary>
    private static long ValueOf(ItemTemplate template, Dictionary<uint, long> market)
    {
        var fair = BotTrader.FairValue(template.Refund, template.Price);
        return market.TryGetValue(template.Id, out var price) && price > 0 ? price : fair;
    }

    /// <summary>
    /// The nearest workbench of a kind, null when none is in reach
    /// </summary>
    internal static JVector? NearestBench(Dictionary<uint, List<JVector>> benches, uint doodadTemplateId, JVector from, float maxDistance)
    {
        if (!benches.TryGetValue(doodadTemplateId, out var places))
            return null;

        JVector? best = null;
        var bestDistance = maxDistance;
        foreach (var place in places)
        {
            var distance = MathUtil.CalculateDistance(from, place);
            if (distance < bestDistance)
            {
                best = place;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>
    /// The recipes by what goes into them, found once
    /// </summary>
    private static Dictionary<uint, List<Craft>> Recipes()
    {
        var known = s_byMaterial;
        if (known != null)
            return known;

        var byMaterial = new Dictionary<uint, List<Craft>>();
        var count = 0;
        foreach (var craft in CraftManager.Instance.GetCrafts())
        {
            if (craft.CraftMaterials.Count == 0 || craft.CraftProducts.Count == 0)
                continue;

            count++;
            foreach (var material in craft.CraftMaterials)
            {
                if (!byMaterial.TryGetValue(material.ItemId, out var list))
                    byMaterial[material.ItemId] = list = [];
                list.Add(craft);
            }
        }

        s_recipes = count;
        s_byMaterial = byMaterial;
        Logger.Info($"Bot crafting: {count} recipes with {byMaterial.Count} kinds of material");
        return byMaterial;
    }

    /// <summary>
    /// Where the workbenches of a world stand, by the kind of workbench
    /// </summary>
    internal static Dictionary<uint, List<JVector>> Benches(WorldInstance world)
    {
        if (world == null)
            return [];

        return s_benches.GetOrAdd(world.Id, _ =>
        {
            var wanted = new HashSet<uint>();
            foreach (var craft in CraftManager.Instance.GetCrafts())
            {
                if (craft.ReqDoodadId != 0)
                    wanted.Add(craft.ReqDoodadId);
            }

            var benches = new Dictionary<uint, List<JVector>>();
            var spawners = world.SpawnManager?.GetAllDoodadSpawners();
            if (spawners == null)
                return benches;

            var places = 0;
            foreach (var spawner in spawners)
            {
                var where = spawner.Position;
                if (where == null || !wanted.Contains(spawner.UnitId))
                    continue;

                if (!benches.TryGetValue(spawner.UnitId, out var list))
                    benches[spawner.UnitId] = list = [];
                list.Add(new JVector(where.X, where.Y, where.Z));
                places++;
            }

            Logger.Info($"Bot crafting: {places} workbenches of {benches.Count} kinds in world {world.Id}, recipes ask for {wanted.Count} kinds");
            return benches;
        });
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        _traveller.Reset();
        _stage = Stage.None;
        _craft = null;
        Reserved.Clear();
        Wanted.Clear();
    }
}
