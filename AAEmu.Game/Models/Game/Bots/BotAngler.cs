using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj;
using AAEmu.Game.Models.Game.DoodadObj.Funcs;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Plots.Tree;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The rules of sport fishing that need no game objects
/// </summary>
public static class BotAnglerRules
{
    /// <summary>
    /// What a fish on the line does is a tag of one of its buffs. For each there is one skill that answers it, any other one strains the line.
    /// </summary>
    private static readonly (uint Tag, uint Skill)[] s_answers =
    [
        (1020, 21135), // Moving to the right, Stand Firm Right
        (1021, 21194), // Moving to the left, Stand Firm Left
        (1022, 21196), // Going down, Reel In
        (1023, 21195), // Fleeing, Give Slack
        (1030, 21290)  // Leaping, Big Reel In
    ];

    /// <summary>
    /// The skill that answers what the fish does
    /// </summary>
    /// <param name="hasTag">Tells whether the fish has a buff with a tag</param>
    /// <returns>0 while it does nothing</returns>
    public static uint Answer(Func<uint, bool> hasTag)
    {
        foreach (var (tag, skill) in s_answers)
        {
            if (hasTag(tag))
                return skill;
        }

        return 0;
    }

    /// <summary>
    /// Whether a bot is one of those that go after big fish. Always the same answer for one bot.
    /// </summary>
    public static bool IsAngler(bool enabled, int level, int minLevel, string botName, int percent)
    {
        return enabled && level >= minLevel && BotGrowthRules.Lot(botName, 13) < percent;
    }

    /// <summary>The bait that wakes a school, by the skill the school waits for</summary>
    public static uint BaitFor(uint skillId) => skillId switch
    {
        21693 => 27313, // Chum
        21744 => 27314, // Chopped Squid
        _ => 0
    };
}

/// <summary>
/// Has a bot go to a lake with a school of big fish now and then. It wakes the school with bait, casts a line with a lure,
/// fights what bites with the skills for it, carries the fish to a stand that buys it and comes back for the next one.
/// </summary>
public class BotAngler(Bot bot, BotFisher fisher)
{
    private enum Stage
    {
        Idle,
        ToLake,
        Baiting,
        Casting,
        Hooked,
        Landing,
        ToStand
    }

    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The stand in towns near the water that buys big fish</summary>
    internal const uint FishStandId = 6507;

    private const uint SellSkillId = 21904;
    private const uint CastSkillId = 21578;
    private const uint LureItemId = 27319;

    /// <summary>The effect of a school that has been woken</summary>
    private const uint SchoolBuffId = 5767;

    /// <summary>The spawners of the game data that bring up the fish of all schools</summary>
    private static readonly uint[] s_fishSpawners = [14385, 14473, 14474, 14475, 14476, 14477, 14594];

    /// <summary>The line breaks when the fish is further away than this, in meters</summary>
    private const float LineLength = 75f;

    private const float StandRange = 3f;

    /// <summary>A cast ends by itself after 220 seconds when nothing bites</summary>
    private static readonly TimeSpan s_biteLimit = TimeSpan.FromSeconds(230);

    private static readonly TimeSpan s_fightLimit = TimeSpan.FromMinutes(8);

    /// <summary>A fish that does nothing new for this long does not come in any more</summary>
    private static readonly TimeSpan s_idleLimit = TimeSpan.FromSeconds(60);

    /// <summary>An answer holds this long before it has to be given again</summary>
    private static readonly TimeSpan s_answerTime = TimeSpan.FromSeconds(5.2);

    private static readonly TimeSpan s_travelRetry = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_idleCheck = TimeSpan.FromSeconds(45);

    private static HashSet<uint> s_fish;
    private static int s_trips;
    private static int s_casts;
    private static int s_bites;
    private static int s_landed;
    private static int s_lost;
    private static int s_sold;
    private static long s_earned;
    private static int s_refused;

    private readonly BotTraveller _traveller = new(bot);
    private Stage _stage;
    private DateTime _stageAt;
    private DateTime _nextTry;
    private DateTime _nextAct;
    private DateTime _nextTrip;
    private BotLake _lake;
    private Npc _fishOnLine;
    private uint _answer;
    private uint _seen;
    private DateTime _seenAt;
    private DateTime _answeredAt;
    private TimeSpan _reaction;
    private PlotState _answerState;
    private int _refusedInARow;
    private int _travels;
    private int _left;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_trips} trips to lakes, {s_casts} casts, {s_bites} big fish on the line, {s_landed} landed, {s_lost} lost, "
        + $"{s_sold} sold for {s_earned / 10000} gold, {s_refused} casts refused";

    public bool IsBusy => _stage != Stage.Idle;

    /// <summary>True while the bot stands at the lake with its rod</summary>
    public bool IsAtWater => _stage is Stage.Baiting or Stage.Casting or Stage.Hooked or Stage.Landing;

    /// <summary>True while the bot carries a fish to the stand</summary>
    public bool IsCarrying => _stage == Stage.ToStand;

    /// <summary>What the bot is doing, for the bot list</summary>
    public string Status => _stage switch
    {
        Stage.ToLake => "going to a lake to fish",
        Stage.Hooked => "fighting a big fish",
        Stage.ToStand => "carrying a big fish to a stand",
        _ => "fishing for big fish"
    };

    /// <summary>
    /// True for a fish that belongs on somebody's line. Weapons are not meant for it.
    /// </summary>
    public static bool IsSportFish(Npc npc)
    {
        s_fish ??= s_fishSpawners.SelectMany(id => NpcGameData.Instance.GetNpcSpawnerTemplate(id)?.Npcs ?? [])
            .Where(member => member.MemberType == "Npc").Select(member => member.MemberId).ToHashSet();
        return s_fish.Contains(npc.TemplateId);
    }

    /// <summary>
    /// Forgets the trip, for when the bot leaves the world or dies
    /// </summary>
    public void Reset()
    {
        _traveller.Reset();
        _stage = Stage.Idle;
        _nextTry = default;
        _fishOnLine = null;
        _answerState = null;
    }

    /// <summary>
    /// Ends the trip at once, for when a fight starts
    /// </summary>
    public void Stop(Character character, DateTime now)
    {
        if (_stage != Stage.Idle)
            End(character, now);
    }

    /// <summary>
    /// Fights the fish on the line. Called before the bot looks for anything else to fight.
    /// </summary>
    /// <returns>True while a fish is on the line</returns>
    public bool Fight(Character character, DateTime now)
    {
        if (_stage != Stage.Hooked)
            return false;

        try
        {
            return Reel(character, now);
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} had trouble with a big fish");
            End(character, now);
            return false;
        }
    }

    /// <summary>
    /// Called between fights
    /// </summary>
    /// <param name="isFree">Whether the bot has nothing more pressing to do</param>
    /// <returns>True while the bot is busy with big fish</returns>
    public bool Update(Character character, DateTime now, bool isFree)
    {
        if (_stage == Stage.Idle && (!isFree || now < _nextTry))
            return false;

        try
        {
            switch (_stage)
            {
                case Stage.Idle:
                    return Begin(character, now);
                case Stage.ToLake:
                    return GoToLake(character, now);
                case Stage.Baiting:
                    return Bait(character, now);
                case Stage.Casting:
                    return Wait(character, now);
                case Stage.Landing:
                    return Land(character, now);
                case Stage.ToStand:
                    return GoToStand(character, now);
                default:
                    return true;
            }
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} could not go on fishing for big fish");
            End(character, now);
            return false;
        }
    }

    private void Go(Stage stage, DateTime now)
    {
        _stage = stage;
        _stageAt = now;
        _nextTrip = default;
        _travels = 0;
    }

    private bool Begin(Character character, DateTime now)
    {
        _nextTry = now + s_idleCheck;
        if (!BotAnglerRules.IsAngler(Config.SportFishing, character.Level, Config.SportFishingMinLevel, bot.Name, Config.SportFishingPercent))
        {
            _nextTry = now + TimeSpan.FromMinutes(10);
            return false;
        }

        if (character.IsInBattle || character.ParentWorld != WorldManager.Instance.MainWorld || character.Inventory.GetEquippedBySlot(EquipmentItemSlot.Backpack) != null)
            return false;

        var place = character.Transform.World.Position;
        foreach (var lake in BotLake.All(character.ParentWorld).Where(lake => !lake.IsOutOfReach && BotDungeonRules.Flat(lake.School, place) <= Config.SportFishingRadius)
                     .OrderBy(lake => BotDungeonRules.Flat(lake.School, place)))
        {
            // The first look at a lake only starts the search for a place to stand
            lake.FindWay(character.ParentWorld);
            if (lake.Stand == null || !BotOutings.IsWelcome(character, lake.Stand.Value))
                continue;

            _lake = lake;
            _left = Random.Shared.Next(1, Math.Max(1, Config.SportFishingMaxFish) + 1);
            Interlocked.Increment(ref s_trips);
            Go(Stage.ToLake, now);
            return true;
        }

        return false;
    }

    /// <returns>True once the bot is there, null when it cannot get there</returns>
    private bool? Travel(Character character, Jitter2.LinearMath.JVector goal, DateTime now)
    {
        if (_traveller.IsTravelling && _traveller.Update(character, now))
            return false;
        if (BotDungeonRules.Flat(character.Transform.World.Position, goal) <= StandRange)
        {
            bot.Mover.Stop();
            return true;
        }

        if (now < _nextTrip)
            return false;
        if (++_travels > 6)
            return null;

        _nextTrip = now + s_travelRetry;
        if (BotDungeonRules.Flat(character.Transform.World.Position, goal) < 40f || !_traveller.TravelTo(character, goal, now))
            bot.Mover.Goto(goal);
        return false;
    }

    private bool GoToLake(Character character, DateTime now)
    {
        if (_lake?.Stand is not { } stand)
            return Leave(character, now);

        var isThere = Travel(character, stand, now);
        if (isThere == null)
            return Leave(character, now);
        if (isThere == false)
            return true;

        if (character.IsRiding)
        {
            bot.Brain.DismountLostMount(character);
            return true;
        }

        if (!fisher.TakeRod(character))
            return Leave(character, now);

        _nextAct = now + TimeSpan.FromSeconds(2);
        _refusedInARow = 0;
        Go(Stage.Baiting, now);
        return true;
    }

    /// <summary>
    /// Wakes the school when nobody has done it yet and casts the line
    /// </summary>
    private bool Bait(Character character, DateTime now)
    {
        if (now < _nextAct || character.SkillTask != null)
            return true;
        if (_refusedInARow >= 4 || now - _stageAt > TimeSpan.FromMinutes(3))
            return Leave(character, now);

        _nextAct = now + TimeSpan.FromSeconds(3);
        bot.Mover.Look(_lake.Throw);
        if (!character.Buffs.CheckBuff(SchoolBuffId))
        {
            var school = WorldManager.GetAround<Doodad>(character, 60f).FirstOrDefault(doodad => doodad.TemplateId == DoodadConstants.FreshwaterFishSchool);
            var skillId = school == null ? 0 : WakingSkill(school);
            if (skillId == 0)
            {
                // Awake, the effect takes a moment to reach the bot. Otherwise the fish are gone for now.
                if (school == null || !IsAwake(school))
                    _refusedInARow++;
                return true;
            }

            if (Own(character, BotAnglerRules.BaitFor(skillId), 5) is not { } bait || !Throw(character, skillId, new SkillItem { ObjId = character.ObjId, ItemId = bait.Id }))
                _refusedInARow++;
            return true;
        }

        if (Own(character, LureItemId, 5) == null || !BotGatherer.EnsureLabor(character, CastSkillId))
            return Leave(character, now);
        if (!Throw(character, CastSkillId, new SkillCasterUnit(character.ObjId)))
        {
            _refusedInARow++;
            return true;
        }

        Interlocked.Increment(ref s_casts);
        _nextAct = now + TimeSpan.FromSeconds(3);
        Go(Stage.Casting, now);
        return true;
    }

    private bool Throw(Character character, uint skillId, SkillCaster caster)
    {
        if (SkillManager.Instance.GetSkillTemplate(skillId) is not { } template)
            return false;

        var target = new SkillCastPositionTarget { PosX = _lake.Throw.X, PosY = _lake.Throw.Y, PosZ = _lake.Throw.Z };
        var result = new Skill(template, character).Use(character, caster, target, SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result == SkillResult.Success)
            return true;

        if (Interlocked.Increment(ref s_refused) <= 10)
            Logger.Warn($"Bot {bot.Name} could not use skill {skillId} at a lake: {result}");
        return false;
    }

    /// <summary>The skill a sleeping school waits for, 0 when it is awake or between two rounds</summary>
    private static uint WakingSkill(Doodad school)
    {
        return school.CurrentFuncs.Where(func => func.FuncType == nameof(DoodadFuncSkillHit))
            .Select(func => (DoodadManager.Instance.GetFuncTemplate(func.FuncId, func.FuncType) as DoodadFuncSkillHit)?.SkillId ?? 0).FirstOrDefault();
    }

    private static bool IsAwake(Doodad school)
    {
        return school.CurrentPhaseFuncs.Any(func => func.FuncType == nameof(DoodadFuncFishSchool));
    }

    private bool Wait(Character character, DateTime now)
    {
        if (now < _nextAct)
            return true;

        // The game puts the fish up in front of whoever hooked it and has it look at them
        if (character.CurrentTarget is Npc { IsDead: false } npc && IsSportFish(npc) && npc.CurrentTarget?.ObjId == character.ObjId)
        {
            Interlocked.Increment(ref s_bites);
            _fishOnLine = npc;
            _answer = 0;
            _seen = 0;
            _seenAt = now;
            _answerState = null;
            Go(Stage.Hooked, now);
            return true;
        }

        if (character.ActivePlotState == null || now - _stageAt > s_biteLimit)
        {
            _refusedInARow = 0;
            _nextAct = now + TimeSpan.FromSeconds(2);
            Go(Stage.Baiting, now);
        }

        return true;
    }

    private bool Reel(Character character, DateTime now)
    {
        var fish = _fishOnLine;
        if (fish == null || fish.ObjId == 0 || fish.IsDead)
        {
            StopAnswer();
            var isLanded = fish is { IsDead: true, ObjId: not 0 };
            Interlocked.Increment(ref isLanded ? ref s_landed : ref s_lost);
            if (isLanded)
                bot.Brain.LootLater(fish, now);
            _nextAct = now + TimeSpan.FromSeconds(4);
            _fishOnLine = null;
            Go(isLanded ? Stage.Landing : Stage.Baiting, now);
            return true;
        }

        if (character.Hpp < 30 || now - _stageAt > s_fightLimit || now - _seenAt > s_idleLimit || character.GetDistanceTo(fish, true) > LineLength)
        {
            StopAnswer();
            Interlocked.Increment(ref s_lost);
            End(character, now);
            return false;
        }

        // Whoever fishes needs a moment to see what the fish is up to
        var answer = BotAnglerRules.Answer(fish.Buffs.CheckBuffTag);
        if (answer != _seen)
        {
            _seen = answer;
            _seenAt = now;
            _reaction = TimeSpan.FromSeconds(0.25 + Random.Shared.NextDouble() * 0.5);
        }

        if (now - _seenAt < _reaction)
            return true;

        // The wrong answer strains the line for as long as it goes on
        if (_answerState != null && answer != _answer)
            StopAnswer();
        if (answer == 0 || character.SkillTask != null || (answer == _answer && _answerState != null && now - _answeredAt < s_answerTime))
            return true;

        StopAnswer();
        if (SkillManager.Instance.GetSkillTemplate(answer) is not { } template)
            return true;

        character.CurrentTarget = fish;
        var result = new Skill(template, character).Use(character, new SkillCasterUnit(character.ObjId), new SkillCastUnitTarget(fish.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result == SkillResult.Success)
        {
            _answer = answer;
            _answeredAt = now;
            _answerState = character.ActivePlotState;
        }
        else if (Interlocked.Increment(ref s_refused) <= 10)
        {
            Logger.Warn($"Bot {bot.Name} could not answer a big fish with skill {answer}: {result}");
        }

        return true;
    }

    private void StopAnswer()
    {
        _answerState?.RequestCancellation();
        _answerState = null;
        _answer = 0;
    }

    /// <summary>
    /// The fish comes out of the water as a pack on the back
    /// </summary>
    private bool Land(Character character, DateTime now)
    {
        if (now < _nextAct)
            return true;

        _left--;
        if (character.Inventory.GetEquippedBySlot(EquipmentItemSlot.Backpack) != null)
        {
            fisher.PutRodAway(character);
            Go(Stage.ToStand, now);
            return true;
        }

        if (_left <= 0)
            return Leave(character, now);
        Go(Stage.Baiting, now);
        return true;
    }

    private bool GoToStand(Character character, DateTime now)
    {
        if (character.Inventory.GetEquippedBySlot(EquipmentItemSlot.Backpack) == null || BotLake.NearestFishStand(character.ParentWorld, _lake.School) is not { } stand)
            return Leave(character, now);

        var isThere = Travel(character, stand, now);
        if (isThere == null)
            return Leave(character, now);
        if (isThere == false || character.SkillTask != null || now < _nextAct)
            return true;

        if (character.IsRiding)
        {
            bot.Brain.DismountLostMount(character);
            return true;
        }

        _nextAct = now + TimeSpan.FromSeconds(3);
        var money = character.Money;
        var doodad = WorldManager.GetAround<Doodad>(character, 8f).FirstOrDefault(doodad => doodad.TemplateId == FishStandId);
        var result = doodad == null ? SkillResult.Failure : BotGatherer.UseDoodad(character, doodad, SellSkillId);
        if (result != SkillResult.Success && ++_travels > 6)
        {
            Logger.Warn($"Bot {bot.Name} could not sell its fish: {result}");
            return Leave(character, now);
        }

        if (character.Inventory.GetEquippedBySlot(EquipmentItemSlot.Backpack) != null)
            return true;

        Interlocked.Increment(ref s_sold);
        Interlocked.Add(ref s_earned, character.Money - money);
        if (_left <= 0)
            return Leave(character, now);
        Go(Stage.ToLake, now);
        return true;
    }

    /// <summary>
    /// What the bot needs for fishing, bought at what it costs in the game when it has none left
    /// </summary>
    private static Item Own(Character character, uint itemId, int count)
    {
        var item = character.Inventory.Bag.Items.FirstOrDefault(item => item.TemplateId == itemId && item.Count > 0);
        if (item != null || itemId == 0 || !Config.FishingGiveGear || ItemManager.Instance.GetTemplate(itemId) is not { } template)
            return item;

        var price = template.Price * count;
        if (character.Money < price || character.Inventory.Bag.FreeSlotCount < 1)
            return null;

        item = ItemManager.Instance.Create(itemId, count, 0);
        if (item == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
            return null;

        character.SubtractMoney(SlotType.Inventory, price, ItemTaskType.StoreBuy);
        return character.Inventory.Bag.Items.FirstOrDefault(entry => entry.TemplateId == itemId);
    }

    private bool Leave(Character character, DateTime now)
    {
        End(character, now);
        return false;
    }

    private void End(Character character, DateTime now)
    {
        if (_stage is Stage.Casting or Stage.Hooked)
            character.ActivePlotState?.RequestCancellation();
        StopAnswer();
        _traveller.Cancel();
        _fishOnLine = null;
        _stage = Stage.Idle;
        fisher.PutRodAway(character);
        _nextTry = now + TimeSpan.FromMinutes(Random.Shared.Next(Math.Max(1, Config.FishingBreakMinutesMin),
            Math.Max(Config.FishingBreakMinutesMin, Config.FishingBreakMinutesMax) + 1));
    }
}
