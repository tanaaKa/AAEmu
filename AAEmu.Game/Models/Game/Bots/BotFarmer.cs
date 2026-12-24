using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.CommonFarm.Static;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Skills.Static;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Has a bot farm: it walks to a public farm, or stays where it is when there is none near and the server is
/// set up to allow it, puts a few seeds in the ground the way a client does, goes about its business, and
/// comes back to harvest when the plants are ripe.
/// </summary>
public class BotFarmer(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private enum FarmState
    {
        Idle,
        GoToFarm,
        Plant,
        Harvest
    }

    /// <summary>A seed or sapling and what grows from it</summary>
    private sealed record Seed(uint ItemId, uint DoodadId, FarmGroupKind Kind, double GrowthHours, int Price, uint UseSkillId, string Name);

    /// <summary>A bot counts as arrived this close to the point it plants at, in meters</summary>
    private const float ArriveDistance = 3f;

    /// <summary>A placed plant is looked for this close to the spot it was sent to, in meters</summary>
    private const float PlacedTolerance = 0.6f;

    /// <summary>The ground of a spot may be this much higher or lower than where the bot stands, in meters</summary>
    private const float MaxSpotSlope = 2.5f;

    /// <summary>Plants this close to the one just harvested are harvested in the same go, in meters</summary>
    private const float SameFieldDistance = 40f;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_refreshInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_travelTimeout = TimeSpan.FromMinutes(6);
    private static readonly TimeSpan s_plantTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_gotoInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_ignoreTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_retryWithoutData = TimeSpan.FromMinutes(30);

    private static readonly object s_lock = new();
    private static List<BotFarmSite> s_farms;
    private static List<List<JVector>> s_farmCorners;
    private static List<Seed> s_seeds;
    private static long s_nextErrorLogTicks;

    private static int s_visits;
    private static int s_openGroundVisits;
    private static int s_ownLandVisits;
    private static int s_plantAttempts;
    private static int s_planted;
    private static int s_plantRefused;
    private static int s_harvestAttempts;
    private static int s_harvested;
    private static int s_harvestRefused;
    private static int s_noSite;
    private static int s_noSeeds;
    private static int s_noLabor;
    private static int s_noSpot;
    private static int s_seedsGiven;
    private static int s_feedGiven;

    private readonly List<Doodad> _plants = [];
    private readonly Dictionary<uint, DateTime> _ignoredUntil = [];
    private FarmState _state;
    private DateTime _stateSince;
    private DateTime _nextCheck;
    private DateTime _nextRefresh;
    private DateTime _nextPlantAt;
    private DateTime _nextAction;
    private DateTime _nextGoto;
    private bool _plantTimeSet;

    private JVector _site;
    private FarmGroupKind _siteKind;
    private bool _ownLand;
    private Seed _seed;
    private Queue<JVector> _spots;
    private int _wanted;
    private int _placedThisVisit;
    private int _refusalsInRow;

    private Doodad _harvest;
    private uint _harvestSkillId;
    private bool _used;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// For the bot list: how much was planted and harvested since the server started, why not more, and what
    /// the game data offers to farm with
    /// </summary>
    public static string Diagnostics
    {
        get
        {
            var data = s_farms == null || s_seeds == null
                ? "game data not looked at yet"
                : $"{s_farms.Count} public farms ({s_farms.Count(farm => BotFarmerRules.IsPlantableKind(farm.Kind))} to plant on), " +
                  $"{s_seeds.Count(seed => seed.Kind == FarmGroupKind.Farm)} seeds, {s_seeds.Count(seed => seed.Kind == FarmGroupKind.Nursery)} saplings";
            return $"{s_planted} planted of {s_plantAttempts} tries ({s_plantRefused} refused) on {s_visits} visits ({s_openGroundVisits} on open ground), " +
                   $"{s_harvested} harvested of {s_harvestAttempts} tries ({s_harvestRefused} refused), {s_seedsGiven} seeds given, {s_feedGiven} feed given, " +
                   $"held back: {s_noSite} no place, {s_noSeeds} no seeds, {s_noLabor} no labor, {s_noSpot} no free spot; {data}";
        }
    }

    /// <summary>True while the bot is on its way to a farm or a plant, or working there</summary>
    public bool IsBusy => _state != FarmState.Idle;

    /// <summary>What the bot is doing on the farm, in a word, empty when it is not farming</summary>
    public string Status => _state switch
    {
        FarmState.GoToFarm => "going to farm",
        FarmState.Plant => "planting",
        FarmState.Harvest => "harvesting",
        _ => ""
    };

    /// <summary>Number of plants the bot knows it has in the ground</summary>
    public int PlantCount => _plants.Count;

    /// <summary>
    /// Drops what the bot was doing on the farm. Its plants stay known.
    /// </summary>
    public void Reset()
    {
        _state = FarmState.Idle;
        _harvest = null;
        _used = false;
        _spots = null;
        _seed = null;
    }

    /// <summary>
    /// Advances the farming by one tick
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time</param>
    /// <param name="mayStart">False when the bot has something better to do than starting on farm work</param>
    /// <returns>True while the bot is busy farming and should be left to it</returns>
    public bool Update(Character character, DateTime now, bool mayStart)
    {
        if (!Config.Farm)
        {
            if (_state != FarmState.Idle)
                Reset();
            return false;
        }

        try
        {
            return _state switch
            {
                FarmState.GoToFarm => UpdateTravel(character, now),
                FarmState.Plant => UpdatePlanting(character, now),
                FarmState.Harvest => UpdateHarvest(character, now),
                _ => mayStart && UpdateIdle(character, now)
            };
        }
        catch (Exception e)
        {
            Reset();
            _nextCheck = now + TimeSpan.FromMinutes(1);

            // One line a minute for all bots together: a broken farm must not fill the log
            var next = Interlocked.Read(ref s_nextErrorLogTicks);
            if (now.Ticks >= next && Interlocked.CompareExchange(ref s_nextErrorLogTicks, now.Ticks + TimeSpan.TicksPerMinute, next) == next)
                Logger.Warn(e, $"Bot {bot.Name} had trouble farming");
            return false;
        }
    }

    /// <summary>
    /// The skill that harvests a doodad in the state it is in now
    /// </summary>
    /// <returns>0 when there is nothing to harvest from it right now</returns>
    public static uint HarvestSkill(Doodad doodad)
    {
        var funcs = doodad.CurrentFuncs;
        if (funcs == null)
            return 0;

        foreach (var func in funcs)
        {
            var skillId = BotGatherer.UseSkillOf(func);
            if (skillId == 0)
                continue;

            // A crop is harvested with a farming skill, a tree with a logging or gathering one, an animal is fed and sheared with husbandry
            var vocation = SkillManager.Instance.GetSkillTemplate(skillId)?.ActabilityGroupId ?? 0;
            if (BotGatherer.IsGatherUse(func.FuncType, skillId, vocation) || (ActabilityType)vocation is ActabilityType.Farming or ActabilityType.Husbandry)
                return skillId;
        }

        return 0;
    }

    private static bool IsGone(Doodad doodad)
    {
        return doodad.ObjId == 0 || !doodad.IsVisible;
    }

    private static bool IsRipe(Doodad doodad)
    {
        return !IsGone(doodad) && BotFarmerRules.IsRipe(HarvestSkill(doodad), doodad.FuncGroupId, doodad.GetFuncGroupId());
    }

    private static bool MayHarvest(Character character, Doodad doodad)
    {
        if (BotFarmerRules.MayHarvest(IsPlayerOwned(doodad), doodad.OwnerId, character.Id, doodad.OwnerType == DoodadOwnerType.System))
            return true;

        // A thief also takes what others planted on open ground, and leaves footprints doing it
        if (doodad.OwnerType != DoodadOwnerType.Character || !BotJusticeRules.IsThief(character.Name, Config.ThiefPercent))
            return false;

        var owner = WorldManager.Instance.GetCharacterById(doodad.OwnerId);
        return BotJusticeRules.MaySteal(true, true, doodad.OwnerId, character.Id,
            owner == null ? null : BotManager.IsBot(owner), Config.ThievesRobPlayers);
    }

    /// <summary>
    /// True for what a character put in the ground, on open ground or on a plot of land
    /// </summary>
    private static bool IsPlayerOwned(Doodad doodad)
    {
        return doodad.OwnerType == DoodadOwnerType.Character || doodad.OwnerType == DoodadOwnerType.Housing;
    }

    private static int LaborCost(uint skillId)
    {
        return skillId == 0 ? 0 : SkillManager.Instance.GetSkillTemplate(skillId)?.ConsumeLaborPower ?? 0;
    }

    private static bool HasLabor(Character character, int cost)
    {
        if (BotFarmerRules.CanAffordLabor(character.LaborPower, cost, Config.LaborReserve, Config.FreeLabor))
            return true;

        Interlocked.Increment(ref s_noLabor);
        return false;
    }

    private bool UpdateIdle(Character character, DateTime now)
    {
        if (now < _nextCheck)
            return false;

        _nextCheck = now + s_checkInterval;
        if (character.Level < Config.FarmMinLevel || character.IsInBattle || character.IsUnderWater
            || character.ParentWorld == null || character.ParentWorld.Id != WorldManager.DefaultInstanceId)
            return false;

        if (!_plantTimeSet)
        {
            // Not all bots at once after a server start
            _plantTimeSet = true;
            _nextPlantAt = now + TimeSpan.FromMinutes(Random.Shared.NextDouble() * Math.Max(1, Config.FarmIntervalMinutes));
        }

        RefreshPlants(character, now);
        if (StartHarvest(character, now, Config.FarmSearchRadius))
            return true;

        return now >= _nextPlantAt && StartPlanting(character, now);
    }

    #region Harvesting

    /// <summary>
    /// Looks up the bot's plants from the server's list of what players put in the ground, so that plants are
    /// remembered across restarts and plants the server took out are forgotten
    /// </summary>
    private void RefreshPlants(Character character, DateTime now)
    {
        foreach (var expired in _ignoredUntil.Where(pair => pair.Value <= now).Select(pair => pair.Key).ToList())
            _ignoredUntil.Remove(expired);

        // A plant whose protection ran out belongs to nobody and is anybody's to pick, the gatherer does that
        _plants.RemoveAll(plant => IsGone(plant) || !IsPlayerOwned(plant) || plant.OwnerId != character.Id);

        if (now < _nextRefresh)
            return;

        _nextRefresh = now + s_refreshInterval;
        List<Doodad> owned;
        try
        {
            owned = character.ParentWorld.SpawnManager?.GetPlayerDoodads(character.Id);
        }
        catch (InvalidOperationException)
        {
            // The list changed under the search: another thread put something in the ground. Next time.
            _nextRefresh = now + s_checkInterval;
            return;
        }

        if (owned == null)
            return;

        foreach (var doodad in owned)
        {
            if (doodad == null || IsGone(doodad) || !IsPlayerOwned(doodad) || doodad.Template == null)
                continue;
            if (doodad.Template.TotalDoodadGrowthTime <= 0 || _plants.Contains(doodad))
                continue;

            _plants.Add(doodad);
        }
    }

    private bool StartHarvest(Character character, DateTime now, float maxDistance)
    {
        if (_plants.Count == 0)
            return false;

        var position = character.Transform.World.Position;
        var states = _plants
            .Select(plant => (plant.Transform.World.Position, !_ignoredUntil.ContainsKey(plant.ObjId) && IsRipe(plant) && MayHarvest(character, plant)))
            .ToList();
        var index = BotFarmerRules.NearestRipe(states, position, maxDistance);
        if (index < 0)
            return false;

        var plant = _plants[index];
        var skillId = HarvestSkill(plant);
        if (!HasLabor(character, LaborCost(skillId)))
            return false;

        _harvest = plant;
        _harvestSkillId = skillId;
        _used = false;
        SetState(FarmState.Harvest, now);
        return true;
    }

    private bool UpdateHarvest(Character character, DateTime now)
    {
        // The cast runs by itself, and the bot must not walk off while it does
        if (character.SkillTask != null)
            return true;

        var plant = _harvest;
        if (plant == null)
        {
            Reset();
            return false;
        }

        if (_used)
        {
            // The cast is over. A harvested plant is gone or has gone back to growing.
            if (IsRipe(plant))
                _ignoredUntil[plant.ObjId] = now + s_ignoreTime;
            else
                Interlocked.Increment(ref s_harvested);

            if (IsGone(plant))
                _plants.Remove(plant);

            Reset();
            return StartHarvest(character, now, SameFieldDistance);
        }

        if (IsGone(plant) || now - _stateSince > s_travelTimeout || !MayHarvest(character, plant)
            || HarvestSkill(plant) != _harvestSkillId || !IsRipe(plant))
        {
            // Someone else took it, or the bot could not get to it
            GiveUpOn(plant, now);
            return false;
        }

        var position = character.Transform.World.Position;
        var target = plant.Transform.World.Position;
        if (BotFarmerRules.Distance2D(position, target) > BotGatherer.UseReach)
        {
            Walk(BotSteering.ApproachPoint(position, target, BotGatherer.UseDistance), now);
            return true;
        }

        if (!bot.Mover.IsIdle)
            bot.Mover.Stop();
        if (character.IsRiding)
            return true;

        if (!HasLabor(character, LaborCost(_harvestSkillId)) || !BotGatherer.EnsureLabor(character, _harvestSkillId))
        {
            GiveUpOn(plant, now);
            return false;
        }

        if (!EnsureReagents(character, _harvestSkillId))
        {
            GiveUpOn(plant, now);
            return false;
        }

        // A scroll that speeds the work up is read first
        if (bot.Brain.PointShopper.ReadScrollFor(character, _harvestSkillId, now))
            return true;

        Interlocked.Increment(ref s_harvestAttempts);
        var result = BotGatherer.UseDoodad(character, plant, _harvestSkillId);
        if (result != SkillResult.Success)
        {
            // The first few are worth a line in the log, after that the count in the bot list is enough
            if (Interlocked.Increment(ref s_harvestRefused) <= 10)
                Logger.Warn($"Bot {bot.Name} could not harvest doodad {plant.TemplateId} with skill {_harvestSkillId}: {result}");
            GiveUpOn(plant, now);
            return false;
        }

        _used = true;
        return true;
    }

    /// <summary>
    /// Makes sure the bot carries what a skill uses up, such as feed for an animal, buying what it lacks when the server is set up that way
    /// </summary>
    /// <returns>False when the bot lacks something and cannot get it</returns>
    private static bool EnsureReagents(Character character, uint skillId)
    {
        var reagents = SkillManager.Instance.GetSkillReagentsBySkillId(skillId);
        if (reagents == null || reagents.Count == 0)
            return true;

        // One of them is enough for a skill that takes the first it finds
        var firstOnly = SkillManager.Instance.GetSkillTemplate(skillId)?.FirstReagentOnly ?? false;
        if (firstOnly && reagents.Any(reagent => character.Inventory.GetItemsCount(reagent.ItemId) >= reagent.Amount))
            return true;

        foreach (var reagent in reagents)
        {
            var missing = reagent.Amount - character.Inventory.GetItemsCount(reagent.ItemId);
            if (missing > 0)
            {
                var template = ItemManager.Instance.GetTemplate(reagent.ItemId);
                var price = BotFarmerRules.FeedPrice(template?.Price ?? 0, missing);
                if (!Config.FarmGiveFeed || template == null || character.Money < price || character.Inventory.Bag.FreeSlotCount < 1)
                    return false;

                var item = ItemManager.Instance.Create(reagent.ItemId, missing, 0);
                if (item == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
                    return false;

                if (price > 0)
                    character.SubtractMoney(SlotType.Inventory, (int)price);
                Interlocked.Add(ref s_feedGiven, missing);
            }

            if (firstOnly)
                break;
        }

        return true;
    }

    private void GiveUpOn(Doodad plant, DateTime now)
    {
        if (IsGone(plant))
            _plants.Remove(plant);
        else
            _ignoredUntil[plant.ObjId] = now + s_ignoreTime;
        Reset();
    }

    #endregion

    #region Planting

    private bool StartPlanting(Character character, DateTime now)
    {
        // A bot with land of its own near plants there, and keeps more on it than on a public farm
        var position = character.Transform.World.Position;
        var plot = Config.LandGarden && bot.Brain.Land.HasGarden ? bot.Brain.Land.Plot : null;
        var onOwnLand = plot.HasValue && BotFarmerRules.Distance2D(position, plot.Value.Center) <= Config.FarmSearchRadius;
        var maxPlants = onOwnLand ? Math.Max(Config.FarmMaxPlants, Config.LandMaxPlants) : Config.FarmMaxPlants;
        var wanted = BotFarmerRules.PlantsToPlace(_plants.Count, maxPlants, Config.FarmPlantsPerVisit);
        if (wanted <= 0)
        {
            PlanNextPlanting(now);
            return false;
        }

        var seeds = Seeds();
        var farms = Farms();
        if (seeds == null || farms == null)
            return false;
        if (seeds.Count == 0)
        {
            // Nothing in the game data to plant, and that does not change while the server runs
            _nextPlantAt = now + s_retryWithoutData;
            Interlocked.Increment(ref s_noSeeds);
            return false;
        }

        var farmIndex = onOwnLand ? -1 : BotFarmerRules.NearestFarm(farms, position, Config.FarmSearchRadius);
        FarmGroupKind kind;
        JVector site;
        if (onOwnLand)
        {
            kind = FarmGroupKind.Invalid;
            site = new JVector(plot.Value.Center.X + plot.Value.Radius * 0.5f, plot.Value.Center.Y, plot.Value.Center.Z);
        }
        else if (farmIndex >= 0)
        {
            kind = farms[farmIndex].Kind;
            site = PointInFarm(character, farms[farmIndex], farmIndex);
        }
        else if (Config.FarmOpenGround && IsOpenGround(character, position))
        {
            kind = FarmGroupKind.Invalid;
            site = position;
        }
        else
        {
            Interlocked.Increment(ref s_noSite);
            PlanNextPlanting(now);
            return false;
        }

        // On a public farm planting is free, anywhere else it costs what using the seed costs
        var seed = onOwnLand ? ChooseOwnLandSeed(character, seeds) : ChooseSeed(character, seeds, kind);
        if (seed == null || (kind == FarmGroupKind.Invalid && !HasLabor(character, LaborCost(seed.UseSkillId))))
        {
            if (seed == null)
                Interlocked.Increment(ref s_noSeeds);
            PlanNextPlanting(now);
            return false;
        }

        var have = EnsureSeeds(character, seed, wanted);
        if (have <= 0)
        {
            Interlocked.Increment(ref s_noSeeds);
            PlanNextPlanting(now);
            return false;
        }

        _seed = seed;
        _site = site;
        _siteKind = kind;
        _ownLand = onOwnLand;
        _wanted = Math.Min(wanted, have);
        _placedThisVisit = 0;
        _refusalsInRow = 0;
        _spots = null;
        _nextGoto = default;

        Interlocked.Increment(ref s_visits);
        if (onOwnLand)
        {
            Interlocked.Increment(ref s_ownLandVisits);
            SetState(FarmState.GoToFarm, now);
        }
        else if (kind == FarmGroupKind.Invalid)
        {
            Interlocked.Increment(ref s_openGroundVisits);
            SetState(FarmState.Plant, now);
        }
        else
        {
            SetState(FarmState.GoToFarm, now);
        }

        return true;
    }

    private bool UpdateTravel(Character character, DateTime now)
    {
        if (now - _stateSince > s_travelTimeout)
        {
            // Could not get there: not again for a while
            Interlocked.Increment(ref s_noSite);
            FinishPlanting(now);
            return false;
        }

        if (BotFarmerRules.Distance2D(character.Transform.World.Position, _site) > ArriveDistance)
        {
            Walk(_site, now);
            return true;
        }

        SetState(FarmState.Plant, now);
        return true;
    }

    private bool UpdatePlanting(Character character, DateTime now)
    {
        if (character.SkillTask != null)
            return true;

        var seed = _seed;
        if (seed == null || now - _stateSince > s_plantTimeout)
        {
            FinishPlanting(now);
            return false;
        }

        // A rider gets off first, the brain's rider does that once the bot stands still
        if (!bot.Mover.IsIdle)
            bot.Mover.Stop();
        if (character.IsRiding)
            return true;

        if (_spots == null)
        {
            _spots = new Queue<JVector>(FindSpots(character));
            if (_spots.Count == 0)
            {
                Interlocked.Increment(ref s_noSpot);
                FinishPlanting(now);
                return false;
            }

            // A moment to look the ground over
            _nextAction = now + TimeSpan.FromSeconds(1 + Random.Shared.NextDouble() * 2);
            return true;
        }

        if (now < _nextAction)
            return true;

        if (_spots.Count == 0 || _placedThisVisit >= _wanted || _refusalsInRow >= 2)
        {
            FinishPlanting(now);
            return false;
        }

        var item = character.Inventory.Bag.Items.FirstOrDefault(bagItem => bagItem != null && bagItem.TemplateId == seed.ItemId && bagItem.Count > 0);
        var laborCost = _siteKind == FarmGroupKind.Invalid ? LaborCost(seed.UseSkillId) : 0;
        if (item == null || !HasLabor(character, laborCost) || (laborCost > 0 && !BotGatherer.EnsureLabor(character, seed.UseSkillId)))
        {
            FinishPlanting(now);
            return false;
        }

        var spot = _spots.Dequeue();
        var before = character.Inventory.GetItemsCount(seed.ItemId);
        var itemId = item.Id;
        var zRot = Random.Shared.NextSingle() * MathF.Tau - MathF.PI;

        Interlocked.Increment(ref s_plantAttempts);
        // Field order of CSCreateDoodadPacket
        bot.Send<CSCreateDoodadPacket>(stream =>
        {
            stream.Write(seed.DoodadId);
            stream.Write(Helpers.ConvertLongX(spot.X));
            stream.Write(Helpers.ConvertLongY(spot.Y));
            stream.Write(spot.Z);
            stream.Write(zRot);
            stream.Write(1f);
            stream.Write(itemId);
        });

        // The server does not answer a planting it turns down, the seed that is still there tells
        if (character.Inventory.GetItemsCount(seed.ItemId) < before)
        {
            _placedThisVisit++;
            _refusalsInRow = 0;
            Interlocked.Increment(ref s_planted);

            var placed = WorldManager.GetAround<Doodad>(character, Config.FarmSpacing * 4 + 10f)
                .FirstOrDefault(doodad => doodad != null && doodad.OwnerId == character.Id && IsPlayerOwned(doodad)
                                          && BotFarmerRules.Distance2D(doodad.Transform.World.Position, spot) < PlacedTolerance
                                          && !_plants.Contains(doodad));
            if (placed != null)
                _plants.Add(placed);
            else
                _nextRefresh = default;
        }
        else
        {
            _refusalsInRow++;
            if (Interlocked.Increment(ref s_plantRefused) <= 10)
            {
                var where = _ownLand ? "on its own land" : _siteKind == FarmGroupKind.Invalid ? "on open ground" : $"on a public {_siteKind}";
                Logger.Warn($"Bot {bot.Name} could not plant item {seed.ItemId} \"{seed.Name}\" as doodad {seed.DoodadId} {where} at {spot.X:F1} {spot.Y:F1} {spot.Z:F1}");
            }
        }

        // Planting takes a player a moment each
        _nextAction = now + TimeSpan.FromSeconds(2 + Random.Shared.NextDouble() * 2);
        return true;
    }

    private void FinishPlanting(DateTime now)
    {
        PlanNextPlanting(now);
        Reset();
    }

    private void PlanNextPlanting(DateTime now)
    {
        var minutes = Math.Max(1, Config.FarmIntervalMinutes);
        _nextPlantAt = now + TimeSpan.FromMinutes(minutes + Random.Shared.NextDouble() * minutes);
    }

    /// <summary>
    /// Free spots around the bot that the server will take a plant on, with the height of the ground there
    /// </summary>
    private List<JVector> FindSpots(Character character)
    {
        var position = character.Transform.World.Position;
        var spacing = Math.Max(0.5f, Config.FarmSpacing);
        var taken = WorldManager.GetAround<Doodad>(character, spacing * 4 + 10f)
            .Where(doodad => doodad != null)
            .Select(doodad => doodad.Transform.World.Position)
            .ToList();

        var spots = new List<JVector>();
        foreach (var spot in BotFarmerRules.LayoutSpots(position, _wanted * 2, spacing, taken, spacing * 0.9f))
        {
            if (spots.Count >= _wanted + 2)
                break;

            if (_ownLand)
            {
                // Not right at the fence and not on the scarecrow in the middle
                var plot = bot.Brain.Land.Plot;
                if (!plot.HasValue || !BotLandRules.InGarden(plot.Value.Center, plot.Value.Radius, spot, 0.5f, 1.5f))
                    continue;
            }
            else if (_siteKind == FarmGroupKind.Invalid)
            {
                if (!IsOpenGround(character, spot))
                    continue;
            }
            else if (PublicFarmManager.Instance.GetFarmType(character.ParentWorld, spot) != _siteKind)
            {
                continue;
            }

            // Without height data the ground is taken to be level
            var height = WorldManager.Instance.GetHeight(character.Transform.ZoneId, spot.X, spot.Y, position.Z);
            if (height == 0f)
                height = position.Z;
            if (MathF.Abs(height - position.Z) > MaxSpotSlope)
                continue;

            spots.Add(new JVector(spot.X, spot.Y, height));
        }

        return spots;
    }

    /// <summary>
    /// True where a bot may plant outside a farm: not on somebody's land and not on a farm for something else
    /// </summary>
    private static bool IsOpenGround(Character character, JVector point)
    {
        if (HousingManager.Instance.GetHouseAtLocation(point.X, point.Y) != null)
            return false;

        return !PublicFarmManager.Instance.InPublicFarm(character.ParentWorld.Template, point);
    }

    /// <summary>
    /// A point on a farm for this bot to plant at. Bots spread over the farm, and the point is checked against
    /// the farm's real outline, which need not be round.
    /// </summary>
    private static JVector PointInFarm(Character character, BotFarmSite farm, int farmIndex)
    {
        var corners = s_farmCorners != null && farmIndex < s_farmCorners.Count ? s_farmCorners[farmIndex] : null;
        if (corners == null || corners.Count == 0)
            return farm.Center;

        for (var attempt = 0; attempt < 8; attempt++)
        {
            var corner = corners[Random.Shared.Next(corners.Count)];
            var point = BotFarmerRules.PointTowards(farm.Center, corner, Random.Shared.NextSingle());
            if (PublicFarmManager.Instance.GetFarmType(character.ParentWorld, point) == farm.Kind)
                return point;
        }

        return farm.Center;
    }

    private void Walk(JVector destination, DateTime now)
    {
        // Asking again every tick would search a route every tick when there is none
        if (!bot.Mover.IsIdle || now < _nextGoto)
            return;

        _nextGoto = now + s_gotoInterval;
        bot.Mover.Goto(destination);
    }

    private void SetState(FarmState state, DateTime now)
    {
        _state = state;
        _stateSince = now;
        _nextGoto = default;

        // Whatever the bot was walking to before is off, or the farmer would wait for it to get there
        if (!bot.Mover.IsIdle)
            bot.Mover.Stop();
    }

    #endregion

    #region Seeds

    /// <summary>
    /// What the bot plants: a seed it carries already, else any that fits the place
    /// </summary>
    private static Seed ChooseSeed(Character character, List<Seed> seeds, FarmGroupKind kind)
    {
        // Open ground takes anything, crops are what grows fastest
        var wantedKind = kind == FarmGroupKind.Invalid ? FarmGroupKind.Farm : kind;
        var fitting = seeds.Where(seed => seed.Kind == wantedKind).ToList();
        if (fitting.Count == 0 && kind == FarmGroupKind.Invalid)
            fitting = seeds;
        if (fitting.Count == 0)
            return null;

        var carried = fitting.FirstOrDefault(seed => character.Inventory.GetItemsCount(seed.ItemId) > 0);
        return carried ?? fitting[Random.Shared.Next(fitting.Count)];
    }

    /// <summary>
    /// On its own land a bot grows crops, and saplings and livestock when the server is set up that way
    /// </summary>
    private static Seed ChooseOwnLandSeed(Character character, List<Seed> seeds)
    {
        var fitting = seeds.Where(seed => seed.Kind == FarmGroupKind.Farm
                                          || (Config.LandTrees && seed.Kind == FarmGroupKind.Nursery)
                                          || (Config.LandLivestock && seed.Kind is FarmGroupKind.Ranch or FarmGroupKind.Stable)).ToList();
        if (fitting.Count == 0)
            return null;

        var carried = fitting.FirstOrDefault(seed => character.Inventory.GetItemsCount(seed.ItemId) > 0);
        return carried ?? fitting[Random.Shared.Next(fitting.Count)];
    }

    /// <summary>
    /// Makes sure the bot carries seeds, buying what it lacks when the server is set up that way
    /// </summary>
    /// <returns>How many of the seed the bot has</returns>
    private int EnsureSeeds(Character character, Seed seed, int wanted)
    {
        var have = character.Inventory.GetItemsCount(seed.ItemId);
        if (have >= wanted || !Config.FarmGiveSeeds || character.Inventory.Bag.FreeSlotCount < 1)
            return have;

        var price = Config.FarmSeedPrice > 0 ? Config.FarmSeedPrice : seed.Price;
        var count = BotFarmerRules.SeedsAffordable(character.Money, price, wanted - have);
        if (count <= 0)
            return have;

        var item = ItemManager.Instance.Create(seed.ItemId, count, 0);
        if (item == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
            return have;

        if (price > 0)
            character.SubtractMoney(SlotType.Inventory, price * count);

        Interlocked.Add(ref s_seedsGiven, count);
        return character.Inventory.GetItemsCount(seed.ItemId);
    }

    /// <summary>
    /// Everything the game data lets a player plant on a public field or nursery, found once. The game data
    /// lists the doodads each kind of public farm takes, and which item puts such a doodad in the ground.
    /// </summary>
    /// <returns>Null while the game data is not loaded</returns>
    private static List<Seed> Seeds()
    {
        if (s_seeds != null)
            return s_seeds;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_seeds != null)
                return s_seeds;
#pragma warning restore CA1508

            var growthRate = Math.Max(0.01, AppConfiguration.Instance.World.GrowthRate);
            var all = new List<Seed>();
            foreach (var kind in new[] { FarmGroupKind.Farm, FarmGroupKind.Nursery, FarmGroupKind.Ranch, FarmGroupKind.Stable })
            {
                foreach (var doodadId in CommonFarmGameData.Instance.GetAllowedDoodads(kind).Distinct())
                {
                    var doodadTemplate = DoodadManager.Instance.GetTemplate(doodadId);
                    if (doodadTemplate == null)
                        continue;

                    var hours = doodadTemplate.TotalDoodadGrowthTime / growthRate / 3_600_000d;
                    foreach (var itemId in ItemManager.Instance.GetItemIdsFromDoodad(doodadId))
                    {
                        var itemTemplate = ItemManager.Instance.GetTemplate(itemId);
                        if (itemTemplate == null || all.Any(seed => seed.ItemId == itemId))
                            continue;

                        var name = LocalizationManager.Instance.Get("items", "name", itemId, itemTemplate.Name ?? "");
                        all.Add(new Seed(itemId, doodadId, kind, hours, Math.Max(0, itemTemplate.Price), itemTemplate.UseSkillId, name));
                    }
                }
            }

            // Only what is ripe while the bot is still around. With nothing that quick, the quickest few.
            var maxHours = Config.FarmMaxGrowthHours;
            var quick = maxHours <= 0 ? all : all.Where(seed => seed.GrowthHours <= maxHours).ToList();
            if (quick.Count == 0)
                quick = all.OrderBy(seed => seed.GrowthHours).Take(5).ToList();

            var examples = string.Join(", ", quick.OrderBy(seed => seed.GrowthHours).Take(6)
                .Select(seed => $"item {seed.ItemId} \"{seed.Name}\" -> doodad {seed.DoodadId} ({seed.GrowthHours:F1} h, {seed.Price} copper)"));
            Logger.Info($"Bot farming: {all.Count} seeds and saplings in the game data for public farms, {quick.Count} grow quickly enough" +
                        (quick.Count > 0 ? $", such as {examples}" : ". Bots will not plant."));
            s_seeds = quick;
            return quick;
        }
    }

    /// <summary>
    /// The public farms of the main world, found once from the sub zones the server treats as farms
    /// </summary>
    /// <returns>Null while the world is not loaded</returns>
    private static List<BotFarmSite> Farms()
    {
        if (s_farms != null)
            return s_farms;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_farms != null)
                return s_farms;
#pragma warning restore CA1508

            var subZones = WorldManager.Instance.GetWorld(WorldManager.DefaultInstanceId)?.Template?.SubZones;
            var farmZones = PublicFarmManager.Instance.FarmZones;
            if (subZones == null || farmZones == null)
                return null;

            var farms = new List<BotFarmSite>();
            var corners = new List<List<JVector>>();
            foreach (var area in subZones.Values.SelectMany(areas => areas).Distinct())
            {
                if (area?.Points == null || area.Points.Count < 3 || !farmZones.TryGetValue(area.Id, out var kind))
                    continue;
                var points = area.Points.ToList();
                var center = BotFarmerRules.Centroid(points);
                farms.Add(new BotFarmSite(area.Id, kind, center, BotFarmerRules.Radius(points, center)));
                corners.Add(points);
            }

            Logger.Info(farms.Count == 0
                ? $"Bot farming: none of the {farmZones.Count} public farm sub zones the server knows is on the map. Bots plant on open ground only."
                : $"Bot farming: {farms.Count} public farms: " + string.Join(", ", farms.Select(farm =>
                    $"sub zone {farm.SubZoneId} {farm.Kind} at {farm.Center.X:F0} {farm.Center.Y:F0} (radius {farm.Radius:F0} m)")));

            s_farmCorners = corners;
            s_farms = farms;
            return farms;
        }
    }

    #endregion
}
