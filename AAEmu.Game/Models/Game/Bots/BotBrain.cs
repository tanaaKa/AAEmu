using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Effects;
using AAEmu.Game.Models.Game.Skills.Plots.Tree;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Decides what a bot does. It picks a target, has the mover run to it, attacks, and revives the bot after a death.
/// A bot on its own also quests and gathers, see <see cref="BotQuester"/> and <see cref="BotGatherer"/>.
/// Walking itself stays in <see cref="BotMover"/>.
/// </summary>
public class BotBrain(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Skill id of the basic melee swing every character has</summary>
    private const uint MeleeAttackSkillId = 2;

    /// <summary>Reach of a melee swing when the weapon does not say, in meters</summary>
    private const float DefaultAttackRange = 3f;

    /// <summary>How far around itself a bot looks for NPCs that are attacking it, in meters</summary>
    private const float DefendRadius = 30f;

    /// <summary>A sprinting bot goes back to running this close to where it is going, in meters</summary>
    private const float SprintStopDistance = 12f;

    private static readonly TimeSpan s_sprintRetry = TimeSpan.FromSeconds(5);
    private static readonly object s_sprintLock = new();
    private static Skills.Templates.SkillTemplate s_sprintSkill;
    private static bool s_sprintLookedUp;
    private DateTime _nextSprintTry;

    /// <summary>How many times bots started to sprint since the server started</summary>
    public static int Sprints { get; private set; }

    /// <summary>The sprint skill bots use, for the bot list</summary>
    public static string SprintSkillInfo => !s_sprintLookedUp ? "not looked up yet"
        : s_sprintSkill == null ? "no sprint skill found" : $"skill {s_sprintSkill.Id}";

    private static readonly TimeSpan s_scanInterval = TimeSpan.FromSeconds(1);

    /// <summary>How often a bot looks between fights who lacks one of its long buffs</summary>
    private static readonly TimeSpan s_partyBuffInterval = TimeSpan.FromSeconds(3);

    /// <summary>Below this much mana in percent the long buffs have to wait</summary>
    private const int PartyBuffMana = 70;

    /// <summary>A bot that stands back and cast nothing for this long comes closer</summary>
    private static readonly TimeSpan s_closeInAfter = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan s_closeInFor = TimeSpan.FromSeconds(8);

    /// <summary>A cast that says it still runs after this long has broken</summary>
    private static readonly TimeSpan s_longestCast = TimeSpan.FromSeconds(15);

    /// <summary>A healer walks up to somebody hurt who is further away than this, in meters</summary>
    private const float HealReach = 23f;

    /// <summary>A heal is cast on an enemy after the real attacks</summary>
    private const int HealAsAttackPriority = 70;

    private DateTime _nextPartyBuffAt;
    private DateTime _lastCastAt;
    private DateTime _closeInUntil;
    private DateTime _nextPatientLook;
    private Character _patient;

    /// <summary>A skill the server refused is left alone for this long, so a skill the bot cannot use is not retried every tick</summary>
    private static readonly TimeSpan s_skillBackoff = TimeSpan.FromSeconds(4);

    /// <summary>A skill that needs a shield, a bow or an instrument the bot does not carry is left alone this long</summary>
    private static readonly TimeSpan s_gearBackoff = TimeSpan.FromSeconds(30);

    /// <summary>An enemy this close is hit by skills that strike around the bot, in meters</summary>
    private const float NearAttackReach = 4f;

    private static int s_coverageReported;

    /// <summary>How many lines of the rotation table matched a skill name in the game data, -1 before the first fight</summary>
    public static int RotationRulesMatched { get; private set; } = -1;

    /// <summary>Wait between a kill and picking up its loot, the loot is created just after the death</summary>
    private static readonly TimeSpan s_lootDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>Learnable skills per skill tree, lowest required tree level first. Built on first use.</summary>
    private static Dictionary<AbilityType, List<Skills.Templates.SkillTemplate>> s_learnableSkills;

    private readonly object _lock = new();
    private readonly Dictionary<uint, DateTime> _skillBackoffUntil = [];

    /// <summary>When each self buff may be cast again. Kept across fights, unlike the backoff of refused skills.</summary>
    private readonly Dictionary<uint, DateTime> _buffReadyAt = [];
    private readonly List<(Unit Corpse, DateTime At)> _lootQueue = [];
    private readonly BotQuester _quester = new(bot);
    private readonly BotGatherer _gatherer = new(bot);
    private readonly BotFarmer _farmer = new(bot);
    private readonly BotOutfitter _outfitter = new(bot);
    private readonly BotTrader _trader = new(bot);
    private readonly BotRider _rider = new(bot);
    private readonly BotFlee _flee = new(bot);
    private readonly BotErrands _errands = new(bot);
    private readonly BotCrafter _crafter = new(bot);
    private readonly BotLand _land = new(bot);
    private readonly BotPet _pet = new(bot);
    private readonly BotJustice _justice = new(bot);
    private readonly BotWarZone _warZone = new(bot);
    private readonly BotFisher _fisher = new(bot);
    private BotAngler _angler;
    private readonly BotGrowth _growth = new(bot);
    private readonly BotTraveller _packTraveller = new(bot);
    private readonly BotPointShopper _pointShopper = new(bot);
    private readonly BotPassenger _passenger = new(bot);

    static BotBrain()
    {
        // Long walks with a pack go along the world map of places, not in a straight line
        BotPackRunner.TravelTo = (walker, goal) => walker.Brain.TravelWithPack(goal);
        BotPackRunner.IsTravelling = walker => walker.Brain._packTraveller.IsTravelling;
    }

    private static void Step(string step) => BotManager.Instance.BrainStep(step);

    private void TravelWithPack(JVector goal)
    {
        if (!Config.Travel || !_packTraveller.TravelTo(goal))
            bot.Mover.Goto(goal);
    }
    private readonly BotPackRunner _packRunner = new(bot);
    private readonly BotOutingPart _outing = new(bot);

    /// <summary>The bot's part in going somewhere with others, see <see cref="BotOutingPart"/></summary>
    public BotOutingPart Outing => _outing;

    /// <summary>The bot's pack run, see <see cref="BotPackRunner"/></summary>
    public BotPackRunner PackRunner => _packRunner;

    private readonly BotCart _cart = new(bot);

    private readonly BotSailor _sailor = new(bot);

    /// <summary>Takes the bot over the sea, see <see cref="BotSailor"/></summary>
    public BotSailor Sailor => _sailor;

    /// <summary>The bot's wagon, see <see cref="BotCart"/></summary>
    public BotCart Cart => _cart;

    /// <summary>Goes after big fish. It borrows the rod of the fisher.</summary>
    public BotAngler Angler => _angler ??= new BotAngler(bot, _fisher);
    private readonly BotPvp _pvp = new(bot);
    private readonly BotGlider _glider = new(bot);
    private readonly BotDeaths _deaths = new(bot);
    private readonly BotStandstill _standstill = new(bot);
    private readonly BotStalemate _stalemate = new(bot);
    private long _kills;
    private readonly BotConsumables _consumables = new(bot);
    private readonly BotProvisions _provisions = new(bot);
    private readonly BotSavings _savings = new(bot);

    /// <summary>What the bot saves its money for</summary>
    public BotSavings Savings => _savings;
    private readonly BotGearShopper _gearShopper = new(bot);
    private readonly BotTraveller _levelTraveller = new(bot);
    // Level of the mobs the bot has been fighting where it is, which tells it when it has outgrown the place
    private float _areaLevel;
    private int _areaSamples;
    private JVector? _levelGoal;
    private DateTime _nextLevelMoveAt;
    private readonly List<Buff> _goodBuffs = [];
    private readonly List<Buff> _badBuffs = [];
    private readonly List<Buff> _hiddenBuffs = [];
    // What stands around the bot in a fight, looked at once a second
    private DateTime _crowdAt;
    private int _nearFighting;
    private int _nearIdle;
    private Npc _secondAttacker;
    private DateTime _nextCrowdControlAt;
    // Neighbours of the target the bot picked, which it tries not to wake
    private int _foundAdds;
    private int _targetAdds;
    private DateTime _pullUntil;
    private DateTime _lieLowUntil;
    private DateTime _dodgeUntil;
    private JVector? _safeHome;

    /// <summary>Gliding, see <see cref="BotGlider"/>. The mover asks it for the steps of a flight.</summary>
    public BotGlider Glider => _glider;
    private readonly List<BotKitSkill> _kit = [];

    /// <summary>A learned skill and how the bot uses it</summary>
    private readonly record struct BotKitSkill(Skills.Templates.SkillTemplate Template, BotSkillUse Use, int Priority, int RecastSeconds, BotHealKind Heal);

    // The game lets the next skill start at once while a script still runs, the client of a player does not
    private DateTime _busyUntil;
    private ScriptedCast _scriptedCast;

    private sealed record ScriptedCast(PlotState State, DateTime Since);
    private int _kitSkillCount = -1;
    private Unit _target;
    private DateTime _nextScan;
    private DateTime _diedAt;
    private volatile bool _reviveOffered;
    private bool _resting;
    private JVector? _home;
    private DateTime _nextRoamAt;
    private int _skillsLearnedAtLevel = -1;
    private bool _autonomous;
    private bool _questBusy;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// When set, the bot looks for hostile NPCs around it and kills them one after another
    /// </summary>
    public bool Grind { get; set; }

    /// <summary>
    /// What the bot is fighting right now, null when it is not fighting
    /// </summary>
    public Unit Target => _target;

    /// <summary>What looks after the bot's bag, for orders from a party leader</summary>
    public BotOutfitter Outfitter => _outfitter;

    /// <summary>What makes things at workbenches, the trader asks it what to buy and what to sell</summary>
    public BotCrafter Crafter => _crafter;

    /// <summary>What keeps the bot's own land, the farmer asks it where to plant</summary>
    public BotLand Land => _land;
    public BotPet Pet => _pet;

    /// <summary>Rides on carriages and airships, see <see cref="BotPassenger"/>. The mover asks it for the steps on a deck.</summary>
    public BotPassenger Passenger => _passenger;

    /// <summary>What spends the bot's honor and vocation badges, the gatherer asks it for a scroll before it starts</summary>
    public BotPointShopper PointShopper => _pointShopper;
    public BotJustice Justice => _justice;

    /// <summary>
    /// Casts the skill a party leader named, on the leader's target when there is one and on the bot itself otherwise
    /// </summary>
    /// <returns>What the bot answers</returns>
    public string CastNamed(string name, Unit target)
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character == null || string.IsNullOrWhiteSpace(name))
                return "Use what? Name one of my skills";

            RefreshKit(character);
            var index = BotOrderRules.FindByName(_kit.Select(entry => SkillName(entry.Template.Id)).ToList(), name);
            if (index < 0)
                return $"I do not know a skill called {name.Trim()}";
            var now = DateTime.UtcNow;
            if (IsCasting(character, now))
                return "I am in the middle of a cast";

            var template = _kit[index].Template;
            var aim = target is { IsDead: false } ? target : character;
            var result = Cast(character, new SkillCasterUnit(character.ObjId), template,
                new SkillCastUnitTarget(aim.ObjId), SkillObject.GetByType(SkillObjectType.None), now);
            return result == SkillResult.Success
                ? $"Used {SkillName(template.Id)}"
                : $"I could not use {SkillName(template.Id)} ({result})";
        }
    }

    /// <summary>Quests this bot handed in since the server started</summary>
    public int QuestsCompleted => _quester.OwnCompleted;

    /// <summary>The quest the bot is working on, 0 for none</summary>
    public uint CurrentQuestId => _quester.CurrentQuestId;

    /// <summary>
    /// What the bot is doing, in a few words, for the bot list
    /// </summary>
    public string Activity
    {
        get
        {
            if (_justice.IsBusy)
                return _justice.Status;
            if (_target != null)
                return "fighting";
            if (_flee.IsFleeing)
                return _flee.IsFallingBack ? "going to the healer" : "fleeing";
            if (_outing.IsBusy && Grind)
                return _outing.Status;
            if (_gatherer.IsBusy)
                return "gathering";
            if (_passenger.IsBusy)
                return _passenger.Status;
            if (_farmer.IsBusy)
                return _farmer.Status;
            if (_sailor.IsBusy)
                return _sailor.Activity;
            if (_packRunner.IsBusy)
                return _packRunner.Status;
            if (_errands.IsBusy)
                return _errands.Status;
            if (_pointShopper.IsBusy)
                return _pointShopper.Status;
            if (_crafter.IsBusy)
                return "crafting";
            if (_land.IsBusy)
                return _land.Status;
            if (_warZone.IsLeaving)
                return "leaving a zone at war";
            if (_fisher.IsBusy)
                return _fisher.Status;
            if (Angler.IsBusy)
                return Angler.Status;
            if (_resting)
                return "resting";
            if (!Grind)
                return bot.Mover.Mode == BotMoveMode.None ? "idle" : bot.Mover.Mode.ToString().ToLowerInvariant();

            var quest = _quester.Status;
            return string.IsNullOrEmpty(quest) ? "hunting" : quest;
        }
    }

    /// <summary>
    /// Orders the bot to fight a unit
    /// </summary>
    /// <returns>False if the bot is not able to attack that unit</returns>
    public bool Attack(Unit target)
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character == null || !IsValidTarget(character, target))
                return false;

            SetTarget(character, target);
            return true;
        }
    }

    /// <summary>
    /// Drops the current target and stops looking for new ones. The bot still defends itself.
    /// </summary>
    public void StopCombat()
    {
        lock (_lock)
        {
            Grind = false;
            var character = bot.Character;
            if (character != null)
                ClearTarget(character);
        }
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world. Takes no lock, see <see cref="BotMover.Reset"/>.
    /// </summary>
    public void Reset()
    {
        _target = null;
        _diedAt = default;
        _resting = false;
        _skillsLearnedAtLevel = -1;
        _kitSkillCount = -1;
        _patient = null;
        _buffReadyAt.Clear();
        _busyUntil = default;
        _scriptedCast = null;
        _home = null;
        _lieLowUntil = default;
        _safeHome = null;
        _deaths.Reset();
        _consumables.Reset();
        _provisions.Reset();
        _savings.Reset();
        bot.Arena.Reset();
        _outing.Reset();
        bot.Dungeon.Reset();
        _reviveOffered = false;
        _gearShopper.Reset();
        _levelTraveller.Reset();
        _levelGoal = null;
        _areaLevel = 0f;
        _areaSamples = 0;
        _nextLevelMoveAt = default;
        _standstill.Reset();
        _stalemate.Reset();
        _secondAttacker = null;
        _targetAdds = 0;
        _autonomous = false;
        _questBusy = false;
        _quester.Reset();
        _gatherer.Reset();
        _farmer.Reset();
        _trader.Reset();
        _rider.Reset();
        _cart.Reset();
        _flee.Reset();
        _errands.Reset();
        _pointShopper.Reset();
        _passenger.Reset();
        _sailor.Reset();
        _crafter.Reset();
        _land.Reset();
        _pet.Reset();
        _growth.Reset();
        _justice.Reset();
        _warZone.Reset();
        _fisher.Reset();
        Angler.Reset();
        _arrivalPendingSince = default;
        _packTraveller.Reset();
        _packRunner.Reset();
        _pvp.Reset();
        _glider.Reset();
        Grind = false;
    }

    /// <summary>
    /// Takes the bot off a mount that is no longer in the world
    /// </summary>
    internal void DismountLostMount(Character character)
    {
        _rider.Dismount(character);
    }

    /// <summary>
    /// Takes the bot off its mount where it has to swim on
    /// </summary>
    internal void LeaveMountAtShore(Character character)
    {
        if (_cart.Driven != null)
            _cart.LeaveAtShore(character);
        else
            _rider.LeaveAtShore(character);
    }

    /// <summary>
    /// Gets the bot ready to be sent to another world, without a mount, a pet or a fight
    /// </summary>
    internal void PackUp(Character character)
    {
        if (_target != null)
            ClearTarget(character);
        _passenger.LetGo(character);
        _pet.Dismiss(character);
        _rider.Dismount(character);
        _cart.PutAway(character);
        _gatherer.Reset();
        bot.Mover.Stop();
        bot.Mover.ClearPath();
    }

    /// <summary>
    /// True when the bot is on its own and in the middle of nothing, so that it can be asked to come along somewhere
    /// </summary>
    public bool IsFreeToGo(Character character)
    {
        return Grind && _target == null && !bot.IsLeaving && !character.IsDead && !character.IsInBattle && !character.IsInDuel
               && bot.Social.Leader == null && !_outing.IsBusy && bot.Arena.IsFree && !bot.Dungeon.IsInside
               && !_justice.IsBusy && !_packRunner.IsBusy && !_passenger.IsBusy && !_errands.IsBusy && !_pointShopper.IsBusy
               && !_farmer.IsBusy && !_land.IsBusy && !_crafter.IsBusy && !_warZone.IsLeaving && !_fisher.IsBusy && !Angler.IsBusy && !_glider.IsAirborne
               && DateTime.UtcNow >= _lieLowUntil && TeamManager.Instance.GetActiveTeamByUnit(character.Id) == null;
    }

    /// <summary>The game is given this long to be answered by whatever teleported the bot</summary>
    private static readonly TimeSpan s_arrivalWait = TimeSpan.FromSeconds(4);
    private DateTime _arrivalPendingSince;

    /// <summary>
    /// After a teleport the game holds a character still until its client says that it arrived. A bot that nothing
    /// answered for would stand frozen for good, so the brain answers in the end.
    /// </summary>
    private void ConfirmArrival(Character character, DateTime now)
    {
        if (!character.DisabledSetPosition)
        {
            _arrivalPendingSince = default;
            return;
        }

        if (_arrivalPendingSince == default)
        {
            _arrivalPendingSince = now;
            return;
        }

        if (now - _arrivalPendingSince < s_arrivalWait)
            return;

        _arrivalPendingSince = default;
        character.DisabledSetPosition = false;
        var position = character.Transform.World.Position;
        BotManager.Instance.Teleport(bot, position.X, position.Y, position.Z);
    }

    private const float SpreadRadius = 12f;
    private const float HunterLeash = 80f;
    private static readonly TimeSpan s_hunterCheckInterval = TimeSpan.FromSeconds(1);
    private DateTime _nextHunterCheck;

    /// <summary>
    /// Takes the bot off the list of mobs that are far away, such a mob would otherwise jump to the bot after a revive or a teleport
    /// </summary>
    private void DropFarHunters(Character character, DateTime now)
    {
        if (now < _nextHunterCheck || character.IsInAggroListOf.IsEmpty)
            return;
        _nextHunterCheck = now + s_hunterCheckInterval;

        var position = character.Transform.World.Position;
        foreach (var hunter in character.IsInAggroListOf.Values)
        {
            if (hunter is Unit unit && (unit.Transform.World.Position - position).Length() > HunterLeash)
                unit.ClearAggroOfUnit(character);
        }
    }

    private bool RescueFromOutside(Character character)
    {
        var position = character.Transform.World.Position;
        if (bot.Arena.InGame || BotMover.InsideWorld(character, position.X, position.Y))
            return false;

        if (BotDeaths.StartingPlace(character) is not { } start || !BotManager.Instance.TeleportNear(bot, start.X, start.Y, start.Z, SpreadRadius))
            return false;

        BotMover.CountRescue();
        Logger.Warn($"Bot {bot.Name} stood outside the map at {position.X:0}, {position.Y:0}, it was put back at its starting place");
        _glider.Reset();
        _passenger.LetGo(character);
        _pet.Dismiss(character);
        _rider.Dismount(character);
        ClearTarget(character);
        _home = start;
        return true;
    }

    /// <summary>
    /// Gets a bot going again that has been held up somewhere for a long time. It drops everything and travels to a place
    /// of its level. When it is still there the next time, no road leads away, and it is put there instead.
    /// </summary>
    private bool StartOver(Character character, DateTime now)
    {
        var mayWait = !Grind || bot.Social.Leader != null || bot.Arena.InGame || _justice.IsBusy || _errands.IsSitting
                      || now < _lieLowUntil || bot.IsLeaving;
        var times = _standstill.Update(character, character.Experience + _kills + _quester.OwnCompleted, mayWait, now);
        if (times == 0)
            return false;

        if (bot.Dungeon.IsInside)
        {
            bot.Dungeon.Leave(character);
            return true;
        }

        ClearTarget(character);
        _passenger.LetGo(character);
        _sailor.LetGo(character);
        _pet.Dismiss(character);
        _cart.PutAway(character);
        _rider.Dismount(character);
        _fisher.Stop(character, now);
        Angler.Stop(character, now);
        _errands.EndIdle(character);
        _errands.Reset();
        _gatherer.Reset();
        _farmer.Reset();
        _crafter.Reset();
        _land.Reset();
        _quester.Reset();
        _packTraveller.Cancel(false);
        _levelTraveller.Reset();
        _levelGoal = null;
        _areaLevel = 0f;
        _areaSamples = 0;
        bot.Mover.Stop();

        var goal = BotLeveler.FindPlaceNear(character, 0, out _, near => !_standstill.IsBadPlace(near)) ?? BotDeaths.StartingPlace(character);
        if (goal is not { } place)
            return true;

        if (times == 1 && _levelTraveller.TravelTo(character, place, now))
        {
            _levelGoal = place;
            return true;
        }

        if (BotManager.Instance.TeleportNear(bot, place.X, place.Y, place.Z, SpreadRadius))
        {
            BotStandstill.CountMovedAway();
            Logger.Info($"Bot {bot.Name} was moved to a place of its level at {place.X:0}, {place.Y:0}");
        }

        _home = place;
        return true;
    }

    /// <summary>
    /// Advances the bot's fight by one tick
    /// </summary>
    public void Update()
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character == null)
                return;

            var now = DateTime.UtcNow;
            if (character.IsDead)
            {
                Step("death");
                HandleDeath(character, now);
                return;
            }

            _diedAt = default;

            Step("safety");
            if (RescueFromOutside(character) || StartOver(character, now))
                return;

            ConfirmArrival(character, now);

            DropFarHunters(character, now);

            Step("social");
            bot.Social.Update(character);
            bot.Arena.Update(character, now);

            // On its way in or out of a dungeon the bot does nothing else
            Step("dungeon");
            if (bot.Dungeon.Update(character, now))
            {
                if (_target != null)
                    ClearTarget(character);
                return;
            }

            var isInside = bot.Dungeon.IsInside;

            Step("justice");
            if (_justice.Update(character, now))
            {
                // A bot in court or in jail does nothing else
                if (_target != null)
                    ClearTarget(character);
                return;
            }

            Step("ride");
            if (Ride(character, now))
                return;

            Step("sail");
            if (_sailor.IsAtSea)
            {
                // Out at sea nothing else matters
                if (_target != null)
                    ClearTarget(character);
                _packRunner.Update(character, now, false, _questBusy);
                return;
            }

            Step("chair");
            if (Sit(character, now))
                return;

            Step("sport fishing");
            if (Angler.Fight(character, now))
            {
                if (_target != null)
                    ClearTarget(character);
                Loot(now);
                return;
            }

            Step("target check");
            if (_target != null && (!IsValidTarget(character, _target) || BotDeaths.SendHomeIfStray(_target)
                                    || _stalemate.GivesUp(_target, now) || !_pvp.MayKeep(character, _target) || _outing.Side?.MayKeep(character, _target) == false
                                    || (!bot.Arena.InGame && !bot.Orders.MayFight(character))))
            {
                // A target that died was most likely killed by the bot, its loot is picked up a moment later
                if (_target.IsDead)
                    _kills++;
                if (_target.IsDead && Config.Loot && bot.Orders.Loot && _target is not Character)
                {
                    // In a player's party the players pick first
                    var inPlayerParty = bot.Social.Leader != null && !BotManager.IsBot(bot.Social.Leader);
                    if (!BotTactics.MayLoot(character))
                    {
                        // The party has a master looter and this bot is not it
                    }
                    else if (!inPlayerParty)
                        _lootQueue.Add((_target, now + s_lootDelay));
                    else if (Config.PartyLootDelaySeconds >= 0)
                        _lootQueue.Add((_target, now + TimeSpan.FromSeconds(Config.PartyLootDelaySeconds) + s_lootDelay));
                }
                _pvp.FightEnded(character, _target);
                ClearTarget(character);
            }

            Step("loot");
            Loot(now);

            // Running from a lost fight comes before everything else
            Step("flee");
            if (_flee.TryFlee(character, now, _target, _home, isInside))
            {
                if (_target != null)
                {
                    _pvp.FightEnded(character, _target);
                    ClearTarget(character);
                }

                _gatherer.Reset();
                if (_flee.IsFallingBack)
                {
                    _consumables.Update(character, now, true);
                    CareForParty(character, now);
                }

                UpdateSprint(character, now);
                return;
            }

            if (_target == null && now >= _nextScan)
            {
                _nextScan = now + s_scanInterval;
                Step("skills");
                LearnSkills(character);
                UpdateResting(character);
                Step("gear and bags");
                // A fishing bot keeps its rod in hand, the outfitter would swap it for a weapon
                if (!_fisher.IsBusy && !Angler.IsAtWater)
                    _outfitter.Update(character, now);
                Step("title, trees and upgrades");
                if (_growth.Update(character, now))
                    _skillsLearnedAtLevel = -1;
                _savings.Update(character, now);
                Step("auction house and mail");
                // With errands on, the auction house and the mailbox are used standing at one
                if (!Grind || _errands.MayTrade)
                    _trader.Update(character, now);

                // Between two fights is when a player picks the herb next to the corpse. A bot that found a node
                // holds off on the next fight, otherwise it would never get to gather where mobs are plenty.
                Step("gather search");
                if (Grind && !_resting && !_questBusy && !_gatherer.IsBusy && !_packRunner.IsBusy && !isInside)
                    _gatherer.Update(character, now, true);

                Step("target search");
                var found = FindTarget(character);
                if (found != null)
                {
                    SetTarget(character, found);
                    _targetAdds = _foundAdds;
                    _pullUntil = _foundAdds > 0 ? now + TimeSpan.FromSeconds(12) : default;
                    if (_foundAdds > 0)
                        BotCombatRules.CountPull();
                }
            }

            if (_target != null && bot.Party.TankTarget(character, _target, now) is { } loose && IsValidTarget(character, loose))
                SetTarget(character, loose);

            if (_target != null)
            {
                StopSprint(character);
                if (character.IsRiding)
                    _rider.Dismount(character);
                _fisher.Stop(character, now);
                Angler.Stop(character, now);
                _errands.EndIdle(character);
                Step("fight");
                _cart.GetOff(character);
                _consumables.Update(character, now, true);
                Fight(character, _target, now);
            }
            else
            {
                // Between fights a bot in a party heals and revives the others
                if (bot.Party.IsTogether(now))
                {
                    Step("party care");
                    CareForParty(character, now);
                }

                // A bot that is eating or walking up to a merchant does nothing else meanwhile
                Step("consumables");
                if (!_consumables.Update(character, now, false) && !_provisions.Update(character, now, isInside || _outing.IsUnderway)
                    && !_pet.IsReviving && (isInside || !_gearShopper.Update(character, now)))
                    Act(character, now);
                Step("mount and sprint");
                var mayRide = !isInside && !_resting && !_gatherer.IsBusy && !character.IsInDuel && !character.IsInBattle && !_glider.IsAirborne
                    && !bot.Mover.IsSwimming && !_fisher.IsBusy && !Angler.IsAtWater && !_passenger.IsBusy
                    && ((!_packRunner.IsCarrying && !Angler.IsCarrying) || Config.PackRideWhileCarrying);
                _rider.Update(character, now, bot.Mover.RemainingDistance(character), mayRide && !_cart.IsCalling && _cart.Driven == null);
                _cart.Update(character, now, _packTraveller.IsTravelling ? float.MaxValue : bot.Mover.RemainingDistance(character),
                    _packRunner.State == BotPackRunState.Carry && !isInside && !_resting && !character.IsInDuel && !character.IsInBattle
                    && !bot.Mover.IsSwimming && !_passenger.IsBusy);
                if (!_packRunner.IsCarrying)
                    UpdateSprint(character, now);
            }

            Step("pet");
            var mayCallPet = !isInside && Grind && !_resting && !_gatherer.IsBusy && !character.IsInDuel && !_glider.IsAirborne
                && !_packRunner.IsBusy && !_passenger.IsBusy && !_rider.IsCalling && bot.Mover.RemainingDistance(character) < Config.MountMinDistance;
            _pet.Update(character, now, _target, mayCallPet);

            // Also during a fight: a glider that is open has to be closed again
            Step("glider");
            _glider.Update(character, now, !isInside && _target == null && !_resting && !_gatherer.IsBusy && !character.IsInDuel && !character.IsInBattle && !character.IsRiding && !_packRunner.IsBusy && !_passenger.IsBusy);
        }
    }

    /// <summary>
    /// Uses the skills that help the party while there is nothing to fight
    /// </summary>
    private void CareForParty(Character character, DateTime now)
    {
        UseSkill(character, new SkillCasterUnit(character.ObjId), null, SkillObject.GetByType(SkillObjectType.None), float.MaxValue, 0f, now);
    }

    /// <summary>True while a hurt bot is with its healer or on the way there, its leader waits for it</summary>
    public bool IsFallingBack => _flee.IsFallingBack;

    /// <summary>
    /// A bot on a deck, a bench or up in the tower of a dock does nothing else until it is back on the ground
    /// </summary>
    /// <returns>False when it is not up there, or has to defend itself on the stairs</returns>
    private bool Ride(Character character, DateTime now)
    {
        if (!_passenger.IsAloft || (!_passenger.IsCarried && (_target != null || character.IsInBattle)))
            return false;

        // A player called it away
        if (!Grind && !_passenger.IsQuitting)
            _passenger.Quit();
        if (_target != null)
            ClearTarget(character);
        _passenger.Update(character, now);
        return true;
    }

    /// <summary>
    /// A bot on a chair does nothing else until its time there is up or something happens
    /// </summary>
    private bool Sit(Character character, DateTime now)
    {
        if (!_errands.IsSitting)
            return false;

        var isCalled = !Grind || !bot.Mover.IsIdle || character.IsInBattle || character.IsInDuel || bot.Arena.InGame;
        if (!isCalled && _errands.Update(character, now, _trader))
            return true;

        _errands.EndIdle(character);
        return false;
    }

    /// <summary>
    /// Sprints on long walks, the way a player holds the sprint key on the road, and stops near the goal or
    /// when mana runs low. The speed comes from the sprint buff, which the mover already takes into account.
    /// </summary>
    private void UpdateSprint(Character character, DateTime now)
    {
        if (!Config.Sprint)
            return;

        var remaining = bot.Mover.RemainingDistance(character);

        // A flight is short and the bot may be low on mana, neither stops a bot that runs for its life
        var fleeing = _flee.IsFleeing;
        if (character.Buffs.CheckBuff((uint)BuffConstants.Dash))
        {
            if (!fleeing && (remaining < SprintStopDistance || _gatherer.IsBusy || character.IsRiding || ManaPercent(character, 0) < Config.SprintStopManaPercent))
                StopSprint(character);
            return;
        }

        if (character.IsRiding || _gatherer.IsBusy || now < _nextSprintTry || character.SkillTask != null)
            return;

        // The mana comes last because it takes the most work
        if (!fleeing && (_resting || remaining < Config.SprintMinDistance || ManaPercent(character, 0) < Config.SprintStartManaPercent))
            return;

        var template = SprintSkill();
        if (template == null)
            return;

        _nextSprintTry = now + s_sprintRetry;
        var caster = new SkillCasterUnit(character.ObjId);
        if (!MeetsRequirements(character, caster, template, now))
            return;

        var skill = new Skill(template, character);
        var result = skill.Use(character, caster, new SkillCastUnitTarget(character.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result == SkillResult.Success)
            Sprints++;
    }

    private static void StopSprint(Character character)
    {
        if (character.Buffs.CheckBuff((uint)BuffConstants.Dash))
            character.Buffs.RemoveBuff((uint)BuffConstants.Dash);
    }

    /// <summary>
    /// Finds the skill that gives the sprint buff. Looked up once: by what the skill does, and if the game data
    /// applies the buff some other way, by its name.
    /// </summary>
    private static Skills.Templates.SkillTemplate SprintSkill()
    {
        if (s_sprintLookedUp)
            return s_sprintSkill;

        lock (s_sprintLock)
        {
            if (s_sprintLookedUp)
                return s_sprintSkill;

            Skills.Templates.SkillTemplate byEffect = null;
            Skills.Templates.SkillTemplate byName = null;
            foreach (var template in SkillManager.Instance.GetSkillTemplates())
            {
                var givesSprint = template.Effects.Any(effect => effect.Template is BuffEffect { Buff.Id: (uint)BuffConstants.Dash });
                if (givesSprint && (byEffect == null || template.Id < byEffect.Id))
                    byEffect = template;

                var name = SkillName(template.Id);
                var namedSprint = string.Equals(name, "Sprint", StringComparison.OrdinalIgnoreCase)
                                  || string.Equals(name, "Dash", StringComparison.OrdinalIgnoreCase);
                if (namedSprint && (byName == null || template.Id < byName.Id))
                    byName = template;
            }

            s_sprintSkill = byEffect ?? byName;
            s_sprintLookedUp = true;
            if (s_sprintSkill == null)
                Logger.Warn("Bot sprint: no skill gives the sprint buff and none is called Sprint or Dash, bots will not sprint");
            else
                Logger.Info($"Bot sprint: using skill {s_sprintSkill.Id} \"{SkillName(s_sprintSkill.Id)}\"");
            return s_sprintSkill;
        }
    }

    /// <summary>
    /// What a bot on its own does when it is not fighting: finish the node it is gathering, then its quest,
    /// and with neither wander around its hunting ground
    /// </summary>
    private void Act(Character character, DateTime now)
    {
        // In the arena the bot waits where it stands until an opponent is in sight
        if (bot.Arena.InGame)
        {
            _home = null;
            _questBusy = false;
            return;
        }

        if (!Grind)
        {
            _outing.WhileLed();
            if (_autonomous)
            {
                // Taken over by a player or stopped: quests wait in the journal until the bot is on its own again
                _autonomous = false;
                _questBusy = false;
                _quester.Reset();
                _gatherer.Reset();
                _farmer.Reset();
                _errands.Reset();
                _pointShopper.Reset();
                _crafter.Reset();
                _land.Reset();
                _passenger.Quit();
            }

            _home = null;
            return;
        }

        _autonomous = true;

        if (_gatherer.IsBusy && _gatherer.Update(character, now, false))
            return;

        // Going somewhere with others comes first, the ones who are there already wait for it
        Step("outing");
        if (_outing.Update(character, now) || bot.Dungeon.IsInside)
        {
            _questBusy = true;
            _home = null;
            return;
        }

        // A pack on the back goes to its trader before anything else the bot does on its own
        Step("pack run");
        var wasOnRun = _packRunner.IsBusy;
        if (_packRunner.Update(character, now, !_resting && !_land.IsBusy, _questBusy))
        {
            _packTraveller.Update(character, now);
            // Mobs are left alone on the way to the workbench
            if (!_packRunner.IsCarrying)
                _questBusy = true;
            return;
        }

        // The run is over: back to where it was hunting, the way it runs back after a death
        if (wasOnRun)
        {
            _packTraveller.Cancel(false);
            if (Config.Roam && _home.HasValue)
                bot.Mover.Goto(_home.Value);
        }

        // To the merchant, the auctioneer or the mailbox when it is time
        Step("errands");
        if (_errands.Update(character, now, _trader))
        {
            // On the way to town the bot leaves mobs alone, like on the way to a quest
            _questBusy = true;
            return;
        }

        // To the merchants that take honor and vocation badges, once there is enough for something
        Step("honor and badge shops");
        if (_pointShopper.Update(character, now))
        {
            _questBusy = true;
            return;
        }

        // Planting and harvesting come before quests and hunting, a ripe crop does not wait
        Step("farming");
        if (_farmer.Update(character, now, !_resting && !_gatherer.IsBusy))
            return;

        // To a workbench with what the bag holds, mobs are left alone on the way
        Step("crafting");
        if (_crafter.Update(character, now))
        {
            _questBusy = true;
            return;
        }

        Step("land");
        if (_land.Update(character, now, !_resting && !_gatherer.IsBusy))
        {
            _questBusy = true;
            return;
        }

        // After dying over and over the bot hunts around a safe place and leaves its quests alone
        if (now < _lieLowUntil && _safeHome.HasValue)
        {
            _questBusy = false;
            _home = _safeHome;
            Step("roaming");
            Roam(character, now);
            return;
        }

        Step("war zone");
        if (_warZone.Update(character, now))
        {
            _questBusy = true;
            return;
        }

        if (_warZone.ArrivedAt.HasValue)
        {
            _home = _warZone.ArrivedAt;
            _warZone.ClearArrival();
            _quester.Reset();
        }

        Step("sport fishing");
        if (Angler.Update(character, now, Grind && !_resting && !_gatherer.IsBusy && !_fisher.IsBusy))
        {
            _questBusy = true;
            return;
        }

        Step("fishing");
        if (_fisher.Update(character, now, Grind && !_resting && !_gatherer.IsBusy))
        {
            // At the water the bot leaves mobs alone unless one comes for it
            _questBusy = true;
            return;
        }

        Step("level move");
        if (MoveWithLevel(character, now))
        {
            // On the road the bot leaves mobs alone, like on the way to a quest
            _questBusy = true;
            return;
        }

        Step("quests");
        _questBusy = _quester.Update(character, now);
        if (_quester.HuntGround.HasValue)
            _home = _quester.HuntGround;
        Step("roaming");
        if (_questBusy)
            return;

        Roam(character, now);
    }

    /// <summary>
    /// A bot that is well above the mobs it has been fighting travels to the nearest place with quests for its level
    /// </summary>
    /// <returns>True while the bot is on its way</returns>
    private bool MoveWithLevel(Character character, DateTime now)
    {
        if (!Config.LevelMove)
            return false;

        if (_levelGoal.HasValue)
        {
            if (_levelTraveller.Update(character, now))
                return true;

            if (_levelTraveller.Arrived)
            {
                _home = _levelGoal;
                _quester.Reset();
                BotPopulationRules.CountLevelArrival();
                Logger.Info($"Bot {bot.Name} arrived at a place of its level");
            }

            // The new place is judged from scratch, and so is the old one after a trip that failed
            _levelGoal = null;
            _areaLevel = 0f;
            _areaSamples = 0;
            return false;
        }

        if (now < _nextLevelMoveAt)
            return false;
        _nextLevelMoveAt = now + TimeSpan.FromMinutes(2);

        if (!BotPopulationRules.Outleveled(character.Level, _areaLevel, _areaSamples, Config.LevelMoveKills, Config.LevelMoveGap))
            return false;

        // The whole world's quest givers are looked through, so a bot with nowhere to go does not ask again soon
        var goal = BotLeveler.FindPlaceNear(character, (int)MathF.Ceiling(_areaLevel), out var where);
        if (goal == null || !_levelTraveller.TravelTo(character, goal.Value, now))
        {
            _nextLevelMoveAt = now + TimeSpan.FromMinutes(30);
            BotPopulationRules.CountLevelNowhere();
            return false;
        }

        _levelGoal = goal;
        BotPopulationRules.CountLevelMove();
        Logger.Info($"Bot {bot.Name} at level {character.Level} has outgrown the level {_areaLevel:0.#} mobs around it and travels to {where}");
        return true;
    }

    /// <summary>
    /// A hunting bot with nothing to fight wanders around the place where it started hunting,
    /// so it finds the next camp instead of standing where the last mob died
    /// </summary>
    private void Roam(Character character, DateTime now)
    {
        if (!Grind)
        {
            _home = null;
            return;
        }

        var position = character.Transform.World.Position;
        _home ??= position;

        if (!Config.Roam || _resting || !bot.Mover.IsIdle || now < _nextRoamAt)
            return;

        var home = _home.Value;
        var angle = Random.Shared.NextSingle() * MathF.Tau;
        var distance = MathF.Sqrt(Random.Shared.NextSingle()) * Config.RoamRadius;
        bot.Mover.Goto(new JVector(home.X + MathF.Cos(angle) * distance, home.Y + MathF.Sin(angle) * distance, position.Z));

        // Players do not move the instant a fight ends, the pause also spreads the route searches out
        _nextRoamAt = now + TimeSpan.FromSeconds(4 + Random.Shared.NextDouble() * 10);
    }

    /// <summary>Somebody cast a revive on the bot, a player would see a window with a button now</summary>
    public void OfferRevive() => _reviveOffered = true;

    /// <summary>True when the bot knows a skill that revives others</summary>
    public bool CanRevive { get; private set; }

    private void HandleDeath(Character character, DateTime now)
    {
        var isInside = bot.Dungeon.IsInside;
        if (_diedAt == default)
        {
            _diedAt = now;
            _outing.Task?.Died();
            _flee.Reset();
            _pvp.Died(character);
            _sailor.LetGo(character);
            _packRunner.OnDeath(character, now);
            _cart.PutAway(character);
            _gatherer.Reset();
            _farmer.Reset();
            _crafter.Reset();
            _land.Reset();
            _pet.Dismiss(character);
            _rider.Dismount(character);
            _passenger.LetGo(character);
            ClearTarget(character);
            Logger.Info($"Bot {bot.Name} died, {(isInside ? "in a dungeon" : _deaths.Died(character, now))}");
            return;
        }

        if (_reviveOffered)
        {
            _reviveOffered = false;

            // Low levels are offered a free revive by the game itself. That leaves one percent of health where the bot just died,
            // and it died there again within seconds. Only a revive cast by somebody is worth taking, and not over and over.
            if (character.ResurrectHpPercent > 1 && !_deaths.IsLooping(now))
            {
                _diedAt = default;
                if (bot.Send<CSResurrectCharacterPacket>(stream => stream.Write(true)))
                    BotParty.CountRevived();
                return;
            }
        }

        if (now - _diedAt < TimeSpan.FromSeconds(Config.ReviveDelaySeconds))
            return;
        if (now - _diedAt < TimeSpan.FromSeconds(Config.PartyReviveWaitSeconds) && bot.Party.HasReviver(character, ReviverRange))
            return;
        if (_outing.StaysDown(_diedAt, now))
            return;

        _diedAt = default;
        if (isInside)
        {
            ReviveInside(character);
            return;
        }

        // A client revives at the nearest return point and then moves itself there. The bot has to do both halves.
        var portal = PortalManager.Instance.GetClosestReturnPortal(character);
        if (!bot.Send<CSResurrectCharacterPacket>(stream => stream.Write(false)))
            return;

        BotManager.Instance.Teleport(bot, portal.X, portal.Y, portal.Z);
        Logger.Info($"Bot {bot.Name} revived");

        Recover(character);
        _outing.Released(character, now);

        var revivePoint = new JVector(portal.X, portal.Y, portal.Z);
        var verdict = _deaths.Revived(now, revivePoint);
        if (verdict != BotDeathVerdict.GoBack)
        {
            // It keeps dying there, so for a while it neither runs back nor follows a quest that sends it back
            var safe = revivePoint;
            if (verdict == BotDeathVerdict.Relocate && !bot.Arena.InGame && BotDeaths.StartingPlace(character) is { } start)
            {
                safe = start;
                BotManager.Instance.TeleportNear(bot, start.X, start.Y, start.Z, SpreadRadius);
            }

            _safeHome = safe;
            _home = safe;
            _lieLowUntil = now + TimeSpan.FromMinutes(Math.Max(1, Config.DeathLoopRestMinutes));
            _quester.Reset();
            Logger.Info($"Bot {bot.Name} keeps dying at one place, it stays " +
                        (verdict == BotDeathVerdict.Relocate ? "at its starting place" : "around its revive point") +
                        $" for {Math.Max(1, Config.DeathLoopRestMinutes)} minutes");
            return;
        }

        // Back to where it was hunting, the way a player runs back after a death
        if (Grind && Config.Roam && _home.HasValue)
            bot.Mover.Goto(_home.Value);
    }

    /// <summary>A healer this close to a dead bot will get to it, in meters</summary>
    private const float ReviverRange = 40f;

    /// <summary>
    /// In a dungeon the dead come back at its entrance and run after the others from there
    /// </summary>
    private void ReviveInside(Character character)
    {
        var place = BotDungeon.RevivePlace(character);
        if (!bot.Send<CSResurrectCharacterPacket>(stream => stream.Write(false)))
            return;

        BotManager.Instance.TeleportNear(bot, place.X, place.Y, place.Z, 2f);
        Recover(character);
        Logger.Info($"Bot {bot.Name} revived in a dungeon");
    }

    /// <summary>
    /// What the game gives a revived character is too little to survive the first mob on the way back
    /// </summary>
    private static void Recover(Character character)
    {
        if (!Config.ReviveFullHealth || character.IsDead)
            return;

        character.Hp = character.MaxHp;
        character.Mp = character.MaxMp;
        character.BroadcastPacket(new SCUnitPointsPacket(character.ObjId, character.Hp, character.Mp), true);
    }

    /// <summary>
    /// Takes everything from the corpses that are due, the same way a client does with "loot all"
    /// </summary>
    private void Loot(DateTime now)
    {
        for (var i = _lootQueue.Count - 1; i >= 0; i--)
        {
            var (corpse, at) = _lootQueue[i];
            if (at > now)
                continue;

            _lootQueue.RemoveAt(i);
            if (corpse.ObjId == 0)
                continue;

            bot.Send<CSLootOpenBagPacket>(stream =>
            {
                stream.WriteBc(corpse.ObjId);
                stream.WriteBc(0);
                stream.Write(true); // loot all
            });

            // Called directly, the close packet handler logs a warning for every use
            corpse.LootingContainer?.CloseBag(bot.Character, 0, Items.Loots.LootOwnerType.Npc, corpse.ObjId, 0);
        }
    }

    /// <summary>
    /// Has the bot loot something it did not fight as a target
    /// </summary>
    internal void LootLater(Unit corpse, DateTime now) => _lootQueue.Add((corpse, now + s_lootDelay));

    /// <summary>
    /// A grinding bot that is badly hurt stops picking fights until it has recovered
    /// </summary>
    private void UpdateResting(Character character)
    {
        if (_resting)
            _resting = character.Hpp < Config.RestUntilPercent || ManaPercent(character) < Config.RestUntilPercent;
        else
            _resting = character.Hpp < Config.RestBelowPercent;
    }

    /// <summary>
    /// The mana of a character in percent. Every read of the maximum runs a formula over all its gear and buffs.
    /// </summary>
    /// <param name="character">The character to look at</param>
    /// <param name="whenNone">The answer for a character without any mana</param>
    internal static int ManaPercent(Character character, int whenNone = 100)
    {
        var maxMp = character.MaxMp;
        return maxMp > 0 ? (int)(character.Mp * 100L / maxMp) : whenNone;
    }

    /// <summary>
    /// Spends skill points after a level up, the skills of the bot's role first, see <see cref="BotBuildRules.Plan"/>.
    /// Points that went into something else before are taken back.
    /// </summary>
    private void LearnSkills(Character character)
    {
        if (!Config.LearnSkills)
            return;

        // Not in the middle of an outing, the others count on what the bot is
        if (BotBuilds.IsDue(character) && !bot.Party.IsTogether(DateTime.UtcNow) && !_outing.IsBusy && BotBuilds.Align(character, character.Level) > 0)
            _skillsLearnedAtLevel = -1;

        AbilityType[] trees = [character.Ability1, character.Ability2, character.Ability3];

        // Skill points come with character levels and skills unlock with tree levels, so either one changing is worth a look
        var progress = (int)character.Level;
        foreach (var tree in trees)
        {
            if (tree != AbilityType.None)
                progress += character.GetAbLevel(tree);
        }

        if (_skillsLearnedAtLevel == progress)
            return;
        _skillsLearnedAtLevel = progress;

        s_learnableSkills ??= SkillManager.Instance.GetSkillTemplates()
            .Where(t => t.NeedLearn && t.Show && t.AbilityId != AbilityType.General && t.AbilityId != AbilityType.None)
            .GroupBy(t => t.AbilityId)
            .ToDictionary(g => g.Key, g => g.OrderBy(t => t.AbilityLevel).ThenBy(t => t.Id).ToList());

        var known = BotBuilds.TreesOf(character);
        var role = bot.Party.Role(character);
        var lessons = new List<BotLesson>(BotBuilds.Passives.Where(passive => known.Contains(passive.Tree)));
        foreach (var tree in known)
        {
            if (s_learnableSkills.TryGetValue(tree, out var skills))
                lessons.AddRange(skills.Select(template => new BotLesson(template.Id, tree, false, template.AbilityLevel, IsWorthLearning(template, role))));
        }

        var learned = character.Skills;
        var others = learned.Skills.Values.Where(skill => skill.Template != null && !known.Contains(skill.Template.AbilityId)).Sum(skill => skill.Template.SkillPoints);
        var points = ExperienceManager.Instance.GetSkillPointsForLevel(character.Level) - others;
        var plan = BotBuildRules.Plan(role, known, lessons, known.ToDictionary(tree => tree, tree => (int)character.GetAbLevel(tree)), points);
        var missing = plan.Where(lesson => !(lesson.Passive ? learned.PassiveBuffs.ContainsKey(lesson.Id) : learned.Skills.ContainsKey(lesson.Id))).ToList();
        if (missing.Count == 0)
            return;

        var spent = learned.Skills.Values.Where(skill => skill.Template != null && known.Contains(skill.Template.AbilityId)).Sum(skill => skill.Template.SkillPoints)
            + learned.PassiveBuffs.Count;
        if (missing.Count > points - spent)
        {
            // The points are in other things. A player would pay a trainer to get them back.
            foreach (var tree in known)
                learned.Reset(tree);
            missing = plan;
            BotBuilds.CountRelearned();
        }

        // The handlers check the skill points themselves and do nothing when there are not enough left
        foreach (var lesson in missing)
        {
            if (lesson.Passive)
                bot.Send<CSLearnBuffPacket>(stream => stream.Write(lesson.Id));
            else
                bot.Send<CSLearnSkillPacket>(stream => stream.Write(lesson.Id));
        }

        _kitSkillCount = -1;
        _flee.ForgetKit();
        Logger.Info($"Bot {bot.Name} learned {missing.Count(lesson => !lesson.Passive)} skills and {missing.Count(lesson => lesson.Passive)} passives as a {BotBuildRules.NameOf(role)}");
    }

    /// <summary>Whether the bot would ever cast a skill</summary>
    private static bool IsWorthLearning(Skills.Templates.SkillTemplate template, BotRole role)
    {
        // Only a tank taunts, but a taunt that does damage is an attack for a bot on its own
        return KitSkills(template).Exists(skill => skill.Use != BotSkillUse.Taunt || role == BotRole.Tank || CanAim(template, BotSkillUse.Attack));
    }

    private void Fight(Character character, Unit target, DateTime now)
    {
        var attackRange = GetAttackRange(character);
        ScanCrowd(character, target, now);
        var dodging = Dodge(character, target, now);
        var holding = !dodging && Pull(character, target, attackRange, now);
        if (!dodging && !holding && !_flee.TryKite(character, target, now) && !GoToPatient(character, now))
            bot.Mover.Chase(target, _flee.FightRange(character, attackRange, now, NeedsToCloseIn(character, target, now)));

        var distance = character.GetDistanceTo(target);
        var caster = new SkillCasterUnit(character.ObjId);
        var castTarget = new SkillCastUnitTarget(target.ObjId);
        var skillObject = SkillObject.GetByType(SkillObjectType.None);

        if (distance > attackRange || dodging)
        {
            // Not in reach for a swing yet, but a ranged skill or a charge may already be
            UseSkill(character, caster, castTarget, skillObject, distance, attackRange, now);
            return;
        }

        if (!character.IsAutoAttack && character.AutoAttackTask == null)
        {
            // Same steps as CSStartSkillPacket takes for a basic attack. The handler is not used here because it
            // sleeps 100 ms on every call, which would stall the tick for all bots.
            var swing = new Skill(SkillManager.Instance.GetSkillTemplate(MeleeAttackSkillId));
            if (swing.Use(character, caster, castTarget, skillObject, false, out _) == SkillResult.Success)
            {
                character.IsAutoAttack = true;
                character.StartAutoSkill(swing);
            }
        }

        UseSkill(character, caster, castTarget, skillObject, distance, attackRange, now);
    }

    /// <summary>
    /// Whether a bot that fights from a distance has to come closer, because none of its skills could be cast from there for a while
    /// </summary>
    private bool NeedsToCloseIn(Character character, Unit target, DateTime now)
    {
        if (IsCasting(character, now) || character.GetDistanceTo(target) > BotFlee.MaxKiteRange)
            _lastCastAt = now;
        else if (now - _lastCastAt > s_closeInAfter)
        {
            _closeInUntil = now + s_closeInFor;
            _lastCastAt = now;
        }

        return now < _closeInUntil;
    }

    /// <summary>
    /// Has a healer walk after somebody in its party who is hurt and out of its reach
    /// </summary>
    /// <returns>True while it is on its way</returns>
    private bool GoToPatient(Character character, DateTime now)
    {
        if (!bot.Party.IsTogether(now) || bot.Party.Role(character) != BotRole.Healer)
            return false;

        if (now >= _nextPatientLook)
        {
            _nextPatientLook = now + s_scanInterval;
            _patient = null;
            var patients = bot.Party.Patients(character, true);
            var pick = BotBuildRules.PickHeal(BotHealKind.Direct, patients.ConvertAll(patient => patient.State), 0, Config.PartyHealBelowPercent, 60f);
            if (pick > 0 && patients[pick].State.Distance > HealReach)
                _patient = patients[pick].Character;
        }

        if (_patient == null || _patient.IsDead || _patient.ObjId == 0)
            return false;

        bot.Mover.Chase(_patient, HealReach - 5f);
        return true;
    }

    /// <summary>
    /// Counts what stands around the bot in a fight. The result decides about area attacks and about the second enemy.
    /// </summary>
    private void ScanCrowd(Character character, Unit target, DateTime now)
    {
        if (now < _crowdAt)
            return;
        _crowdAt = now + TimeSpan.FromSeconds(1);

        _nearFighting = 0;
        _nearIdle = 0;
        _secondAttacker = null;
        var secondDistance = float.MaxValue;

        foreach (var npc in WorldManager.GetAround<Npc>(character, 12f))
        {
            if (npc == null || npc.IsDead || npc.ObjId == 0 || !character.CanAttack(npc))
                continue;

            var distance = character.GetDistanceTo(npc);
            if (npc.IsInBattle || ReferenceEquals(npc, target))
            {
                if (distance <= NearAttackReach + 1f)
                    _nearFighting++;
                if (!ReferenceEquals(npc, target) && npc.CurrentTarget?.ObjId == character.ObjId && distance < secondDistance)
                {
                    _secondAttacker = npc;
                    secondDistance = distance;
                }
            }
            else if (distance <= NearAttackReach + 3f)
            {
                _nearIdle++;
            }
        }
    }

    /// <summary>
    /// Takes a target that has neighbours without waking them. The bot opens from as far as it can reach
    /// and then stands still until the target has come to it.
    /// </summary>
    /// <returns>True while the bot keeps its distance on purpose</returns>
    private bool Pull(Character character, Unit target, float attackRange, DateTime now)
    {
        if (!Config.CarefulPulls || _targetAdds <= 0 || now >= _pullUntil)
            return false;

        RefreshKit(character);
        var pullRange = 0f;
        foreach (var (template, use, _, _, _) in _kit)
        {
            if (use == BotSkillUse.Attack && template.MaxRange > pullRange)
                pullRange = template.MaxRange;
        }

        var engaged = target.IsInBattle || target.CurrentTarget != null;
        switch (BotCombatRules.PullStep(_targetAdds, engaged, character.GetDistanceTo(target), attackRange, pullRange))
        {
            case BotPullStep.Approach:
                bot.Mover.Chase(target, pullRange - 2f);
                return true;
            case BotPullStep.Hold:
                bot.Mover.StopChase();
                return true;
            default:
                _pullUntil = default;
                return false;
        }
    }

    /// <summary>
    /// Gets out of the way while the enemy casts a skill that hits around itself, or one a boss rule names.
    /// The tank stays, and a bot on its own only moves for a boss rule.
    /// </summary>
    /// <returns>True while the bot is keeping its distance</returns>
    private bool Dodge(Character character, Unit target, DateTime now)
    {
        if (now < _dodgeUntil)
            return true;

        var cast = BotTactics.EnemyCast(target, out var castMs);
        if (cast == null)
            return false;

        var rule = BotTactics.FindRule(target);
        var inParty = bot.Party.IsTogether(now);
        if (!inParty && rule == null)
            return false;

        var aroundCaster = cast.TargetSelection == SkillTargetSelection.Source && cast.TargetAreaRadius > 0;
        if (!BotTacticsRules.ShouldDodge(Config.DodgeCasts, bot.Party.Role(character), aroundCaster, castMs, Config.TacticMinCastMs,
                cast.Id, rule?.RunFromSkillIds))
            return false;

        var distance = rule is { RunDistance: > 0 } ? rule.RunDistance : MathF.Max(Config.DodgeDistance, cast.TargetAreaRadius + 3f);
        if (character.GetDistanceTo(target) >= distance)
            return false;

        // Better hit once than chased by another camp. What a boss rule names is too much to take.
        var self = character.Transform.World.Position;
        var enemy = target.Transform.World.Position;
        var place = BotTacticsRules.SafeDodgePoint(self, enemy, distance, BotFlee.IdleMobs(character, distance + BotFlee.DangerRadius), BotFlee.DangerRadius);
        if (place == null && rule == null)
            return false;

        _dodgeUntil = now + TimeSpan.FromMilliseconds(Math.Min(castMs + 500, 6000));
        bot.Mover.StopChase();
        bot.Mover.Goto(place ?? BotTacticsRules.DodgePoint(self, enemy, distance));
        BotTactics.CountDodge();
        return true;
    }

    /// <summary>
    /// Uses a stun, trip or silence that is ready on an enemy in the middle of a long cast
    /// </summary>
    private bool Interrupt(Character character, SkillCaster caster, SkillCastTarget castTarget, SkillObject skillObject,
        float distance, float attackRange, DateTime now)
    {
        var cast = BotTactics.EnemyCast(_target, out var castMs);
        if (cast == null || !BotTacticsRules.ShouldInterrupt(Config.InterruptCasts, castMs, Config.TacticMinCastMs, cast.Id,
                BotTactics.FindRule(_target)?.InterruptSkillIds))
            return false;

        if (!UseControl(character, caster, castTarget, skillObject, distance, attackRange, now, true))
            return false;

        BotTactics.CountInterrupt();
        return true;
    }

    /// <summary>
    /// Stuns, trips or silences the second enemy that is on the bot, so it has one fight at a time
    /// </summary>
    private bool ControlSecond(Character character, SkillCaster caster, SkillObject skillObject, float attackRange, DateTime now)
    {
        var second = _secondAttacker;
        if (!Config.CrowdControl || second == null || second.IsDead || second.ObjId == 0 || now < _nextCrowdControlAt)
            return false;

        // Only skills that are aimed at one enemy, an area skill would land on the first one as well
        if (!UseControl(character, caster, new SkillCastUnitTarget(second.ObjId), skillObject, character.GetDistanceTo(second),
                attackRange, now, false))
            return false;

        _nextCrowdControlAt = now + TimeSpan.FromSeconds(Math.Max(1, Config.CrowdControlSeconds));
        BotCombatRules.CountCrowdControl();
        return true;
    }

    /// <summary>
    /// Casts the first stun, trip or silence that is ready and in reach
    /// </summary>
    private bool UseControl(Character character, SkillCaster caster, SkillCastTarget castTarget, SkillObject skillObject,
        float distance, float attackRange, DateTime now, bool areaAllowed)
    {
        foreach (var (template, use, _, _, _) in _kit)
        {
            if (use is not (BotSkillUse.Attack or BotSkillUse.AttackNear) || !BotRotations.IsInterrupt(SkillName(template.Id)))
                continue;
            if (use == BotSkillUse.Attack && !BotSteering.InSkillRange(distance, template.MinRange, template.MaxRange, attackRange))
                continue;
            if (use == BotSkillUse.AttackNear && (!areaAllowed || distance > NearAttackReach))
                continue;
            if (template.CooldownTime > 0 && character.Cooldowns.CheckCooldown(template.Id))
                continue;
            if (_skillBackoffUntil.TryGetValue(template.Id, out var until) && until > now)
                continue;
            if (!MeetsRequirements(character, caster, template, now))
                continue;

            var aim = use == BotSkillUse.Attack ? castTarget : new SkillCastUnitTarget(character.ObjId);
            if (Cast(character, caster, template, aim, skillObject, now) == SkillResult.Success)
                return true;

            _skillBackoffUntil[template.Id] = now + s_skillBackoff;
        }

        return false;
    }

    /// <summary>True when something keeps the bot from moving, acting or casting</summary>
    private bool IsHeld(Character character)
    {
        _goodBuffs.Clear();
        _badBuffs.Clear();
        _hiddenBuffs.Clear();
        character.Buffs.GetAllBuffs(_goodBuffs, _badBuffs, _hiddenBuffs, false);
        foreach (var buff in _badBuffs)
        {
            if (buff?.Template is { Root: true } or { Stun: true } or { Sleep: true } or { Silence: true })
                return true;
        }

        return false;
    }

    /// <summary>
    /// Uses the best skill that is ready: a heal when hurt, buffs as they come up, then attacks in the order
    /// <see cref="BotRotations"/> gives for the bot's skill trees
    /// </summary>
    private void UseSkill(Character character, SkillCaster caster, SkillCastTarget castTarget, SkillObject skillObject,
        float distance, float attackRange, DateTime now)
    {
        if (now < _busyUntil || character.GlobalCooldown >= now || IsCasting(character, now))
            return;

        RefreshKit(character);
        SkillCastTarget self = null;
        var manaPercent = ManaPercent(character, 0);

        // Without an enemy only the skills that help the party are looked at
        var fighting = castTarget != null;
        var inParty = bot.Party.IsTogether(now);
        var role = bot.Party.Role(character);
        var savesMana = fighting && inParty && BotPartyRules.SavesMana(role, manaPercent, Config.PartyHealerManaReserve);
        var healBelow = inParty ? bot.Party.SelfHealThreshold(character, fighting) : Config.HealBelowPercent;
        var othersBelow = BotPartyRules.HealThreshold(role, Config.PartyHealBelowPercent, fighting);

        // Stopping a long cast comes before the usual order of skills
        if (fighting && _target != null && Interrupt(character, caster, castTarget, skillObject, distance, attackRange, now))
            return;
        if (fighting && ControlSecond(character, caster, skillObject, attackRange, now))
            return;

        // With several enemies in reach the area attacks go first, everything before the attacks keeps its place
        IEnumerable<BotKitSkill> order = _kit;
        var preferArea = fighting && BotCombatRules.PreferArea(_nearFighting, Config.AreaMinEnemies);
        var holdArea = fighting && BotCombatRules.HoldArea(Config.AreaSpareBystanders, _nearIdle);
        if (preferArea && !holdArea)
            order = _kit.OrderBy(entry => entry.Use == BotSkillUse.AttackNear ? 1 : entry.Use == BotSkillUse.Attack ? 2 : 0);
        bool? held = null;
        bool? holdsBack = null;
        List<(Character Character, BotHealState State)> patients = null;

        // Between fights the long buffs are looked at now and then, with enough mana left for heals
        var buffsParty = !fighting && manaPercent >= PartyBuffMana && now >= _nextPartyBuffAt;
        if (buffsParty)
            _nextPartyBuffAt = now + s_partyBuffInterval;

        foreach (var (template, use, _, recastSeconds, heal) in order)
        {
            if (!fighting && use is not (BotSkillUse.SelfHeal or BotSkillUse.Revive) && (use != BotSkillUse.PartyBuff || !buffsParty))
                continue;

            // Somebody else in the party this skill goes to, in place of the bot itself or its enemy
            Character ally = null;
            switch (use)
            {
                case BotSkillUse.SelfHeal:
                    patients ??= bot.Party.Patients(character, inParty);
                    if (heal == BotHealKind.OverTime)
                        patients = patients.ConvertAll(patient => (patient.Character, patient.State with { HasBuff = BotBuilds.HasBuffOf(patient.Character, template) }));
                    var pick = BotBuildRules.PickHeal(heal, patients.ConvertAll(patient => patient.State), healBelow, othersBelow,
                        heal == BotHealKind.Area ? MathF.Max(template.TargetAreaRadius, 15f) : AllyRange(template));
                    if (pick < 0)
                        continue;
                    ally = pick > 0 ? patients[pick].Character : null;
                    break;
                case BotSkillUse.PartyBuff:
                    if (!BotBuilds.HasBuffOf(character, template))
                        break;
                    ally = fighting ? null : bot.Party.Members(character).Find(member => !member.IsDead
                        && character.GetDistanceTo(member) <= AllyRange(template) && !BotBuilds.HasBuffOf(member, template));
                    if (ally == null)
                        continue;
                    break;
                case BotSkillUse.Defend when !BotCombatRules.NeedsDefence(role, character.Hpp, _nearFighting):
                    continue;
                case BotSkillUse.SelfBuff or BotSkillUse.Defend when BotBuilds.HasBuffOf(character, template):
                    continue;
                case BotSkillUse.Revive:
                    ally = !fighting && inParty ? bot.Party.ReviveTarget(character, AllyRange(template)) : null;
                    if (ally == null)
                        continue;
                    break;
                case BotSkillUse.BreakFree:
                    held ??= Config.BreakFree && IsHeld(character);
                    if (held != true)
                        continue;
                    break;
                case BotSkillUse.Attack or BotSkillUse.AttackNear when savesMana || (holdsBack ??= inParty && bot.Party.HoldsBack(character, _target)) == true:
                    continue;
                case BotSkillUse.AttackNear when holdArea:
                    BotCombatRules.CountAreaHeld();
                    continue;
                case BotSkillUse.Taunt when !inParty && CanAim(template, BotSkillUse.Attack):
                    // Nobody to protect, but it does damage as well
                    if (distance > template.MaxRange)
                        continue;
                    break;
                case BotSkillUse.Taunt:
                    if (!inParty || _target == null || distance > MathF.Max(template.MaxRange, template.TargetAreaRadius)
                        || !bot.Party.NeedsTaunt(character, _target))
                        continue;
                    break;
            }

            if (use == BotSkillUse.Toggle)
            {
                var isOn = character.Buffs.CheckBuff(template.ToggleBuffId);
                var wanted = BotRotations.WantsToggleOn(true, manaPercent, isOn, Config.ToggleStartManaPercent, Config.ToggleStopManaPercent);
                if (isOn && !wanted)
                    character.Buffs.RemoveBuff(template.ToggleBuffId);
                if (isOn || !wanted)
                    continue;
            }

            switch (use)
            {
                case BotSkillUse.Attack when !BotSteering.InSkillRange(distance, template.MinRange, template.MaxRange, attackRange):
                case BotSkillUse.AttackNear when distance > NearAttackReach:
                    continue;
            }

            if (template.CooldownTime > 0 && character.Cooldowns.CheckCooldown(template.Id))
                continue;
            if (_skillBackoffUntil.TryGetValue(template.Id, out var until) && until > now)
                continue;
            if (use == BotSkillUse.SelfBuff && _buffReadyAt.TryGetValue(template.Id, out var readyAt) && readyAt > now)
                continue;
            if (!MeetsRequirements(character, caster, template, now))
                continue;

            var onEnemy = use == BotSkillUse.Attack || (use == BotSkillUse.Taunt && CanAim(template, BotSkillUse.Attack));
            self ??= new SkillCastUnitTarget(character.ObjId);
            var aim = ally != null ? new SkillCastUnitTarget(ally.ObjId) : onEnemy ? castTarget : self;
            var result = Cast(character, caster, template, aim, skillObject, now);
            if (result == SkillResult.Success)
            {
                if (ally != null && use == BotSkillUse.SelfHeal)
                    BotParty.CountHeal();
                else if (use == BotSkillUse.Revive)
                    BotParty.CountRevive();
                else if (use == BotSkillUse.Taunt && inParty)
                    BotParty.CountTaunt();
                else if (use == BotSkillUse.BreakFree)
                    BotCombatRules.CountBreakFree();
                else if (use == BotSkillUse.AttackNear && preferArea)
                    BotCombatRules.CountAreaFirst();

                // A buff without a cooldown of its own would otherwise be cast again and again
                if (use == BotSkillUse.SelfBuff)
                    _buffReadyAt[template.Id] = now + TimeSpan.FromSeconds(recastSeconds);
                if (onEnemy)
                    _lastCastAt = now;
                return;
            }

            // A buff somebody cannot get would be tried on them for ever
            _skillBackoffUntil[template.Id] = now + (use == BotSkillUse.PartyBuff ? s_gearBackoff : s_skillBackoff);
        }
    }

    /// <summary>
    /// Casts a skill and has the bot wait for its next one as long as a player would
    /// </summary>
    private SkillResult Cast(Character character, SkillCaster caster, Skills.Templates.SkillTemplate template, SkillCastTarget aim, SkillObject skillObject, DateTime now)
    {
        var result = new Skill(template, character).Use(character, caster, aim, skillObject, false, out _);
        if (result == SkillResult.Success && !template.IgnoreGlobalCooldown)
        {
            _busyUntil = now + TimeSpan.FromMilliseconds(BotCombatRules.PauseAfter(template.DefaultGcd ? 1000 : template.CustomGcd,
                template.CastingTime * character.CastTimeMul, character.GlobalCooldownMul));
        }

        return result;
    }

    /// <summary>
    /// Whether the bot stands still for a cast. A skill that runs as a script says so itself.
    /// </summary>
    internal bool IsCasting(Character character, DateTime now)
    {
        if (character.SkillTask != null)
            return true;
        if (character.ActivePlotState is not { IsCasting: true } state)
            return false;

        var cast = _scriptedCast;
        if (!ReferenceEquals(cast?.State, state))
            _scriptedCast = cast = new ScriptedCast(state, now);
        return now - cast.Since < s_longestCast;
    }

    /// <summary>
    /// Asks what the game would ask first when the skill is used, so that the bot goes on to its next skill at once
    /// </summary>
    private bool MeetsRequirements(Character character, SkillCaster caster, Skills.Templates.SkillTemplate template, DateTime now)
    {
        var result = UnitRequirementsGameData.Instance.CanUseSkill(template, character, caster).ResultKey;
        if (result == SkillResultKeys.ok)
            return true;

        var isGear = result is SkillResultKeys.skill_urk_equip_slot or SkillResultKeys.skill_urk_equip_shield or SkillResultKeys.skill_urk_equip_ranged;
        _skillBackoffUntil[template.Id] = now + (isGear ? s_gearBackoff : s_skillBackoff);
        return false;
    }

    /// <summary>
    /// Works out which of the learned skills the bot uses and in what order. Done again whenever it learns a skill.
    /// </summary>
    private void RefreshKit(Character character)
    {
        var learned = character.Skills.Skills;
        if (learned.Count == _kitSkillCount)
            return;

        _kitSkillCount = learned.Count;
        _kit.Clear();
        if (Config.UseRotations)
            ReportRotationCoverage();

        foreach (var skill in learned.Values.ToList())
        {
            if (skill.Template != null)
                _kit.AddRange(KitSkills(skill.Template));
        }

        CanRevive = _kit.Exists(entry => entry.Use == BotSkillUse.Revive);

        // Heals and buffs are looked at before attacks, each group in its own order
        _kit.Sort((a, b) =>
        {
            var byUse = UseOrder(a.Use).CompareTo(UseOrder(b.Use));
            if (byUse != 0)
                return byUse;
            var byPriority = a.Priority.CompareTo(b.Priority);
            return byPriority != 0 ? byPriority : a.Template.Id.CompareTo(b.Template.Id);
        });
    }

    /// <summary>
    /// How bots use a skill, nothing for one they leave alone
    /// </summary>
    private static List<BotKitSkill> KitSkills(Skills.Templates.SkillTemplate template)
    {
        if (template.Id <= 4)
            return [];

        // A toggle has to be switched off again and a channel means standing still for its whole length.
        // Both are only used when the table lists the skill, so the bot knows what it is for.
        var isToggle = template.ToggleBuffId != 0;
        if ((isToggle && !Config.UseToggles) || (template.ChannelingTime != 0 && !Config.UseChannels))
            return [];

        if (!Config.UseRotations || !BotRotations.TryFind(SkillName(template.Id), out var rule))
            return IsSimpleAttackSkill(template) ? [new BotKitSkill(template, BotSkillUse.Attack, BotRotations.UnlistedPriority, 0, BotHealKind.Direct)] : [];

        var use = BotRotations.EffectiveUse(rule.Use, isToggle);
        switch (use)
        {
            case BotSkillUse.Avoid:
                return [];
            case BotSkillUse.Toggle:
                return CanAim(template, BotSkillUse.SelfBuff) ? [new BotKitSkill(template, use, rule.Priority, 0, rule.Heal)] : [];
            // Taunts and revives are aimed when they are cast, at whoever needs them then
            case BotSkillUse.Taunt or BotSkillUse.Revive or BotSkillUse.BreakFree:
                return [new BotKitSkill(template, use, rule.Priority, rule.RecastSeconds, rule.Heal)];
        }

        // The table says what a skill is for, the game data says how it is aimed. When the two disagree
        // about an attack the data wins, and a skill that cannot be aimed either way is left out.
        if (!CanAim(template, use))
        {
            use = use switch
            {
                BotSkillUse.Attack => BotSkillUse.AttackNear,
                BotSkillUse.AttackNear => BotSkillUse.Attack,
                _ => BotSkillUse.Avoid
            };
            if (use == BotSkillUse.Avoid || !CanAim(template, use))
                return [];
        }

        var heal = use == BotSkillUse.SelfHeal && rule.Heal != BotHealKind.Area && !CanAimAtOthers(template) ? BotHealKind.Own : rule.Heal;
        var skills = new List<BotKitSkill> { new(template, use, rule.Priority, rule.RecastSeconds, heal) };

        // A heal that hurts an enemy it is cast on is what a healer fights with
        if (use == BotSkillUse.SelfHeal && CanAim(template, BotSkillUse.Attack) && template.Effects.Any(effect => effect.Template is DamageEffect))
            skills.Add(new BotKitSkill(template, BotSkillUse.Attack, HealAsAttackPriority, 0, heal));
        return skills;
    }

    /// <summary>Whether the game data lets a heal be cast on somebody other than the caster</summary>
    private static bool CanAimAtOthers(Skills.Templates.SkillTemplate template)
    {
        return template.TargetSelection == SkillTargetSelection.Target
               && template.TargetType is SkillTargetType.Friendly or SkillTargetType.Party or SkillTargetType.Raid
                   or SkillTargetType.AnyUnit or SkillTargetType.Others;
    }

    /// <summary>How far away a party member may stand for a skill to reach it, in meters</summary>
    private static float AllyRange(Skills.Templates.SkillTemplate template)
    {
        return template.MaxRange > 0 ? template.MaxRange : 20f;
    }

    private static int UseOrder(BotSkillUse use)
    {
        return use switch
        {
            BotSkillUse.BreakFree => -1,
            BotSkillUse.Revive => 0,
            BotSkillUse.SelfHeal => 0,
            BotSkillUse.Taunt => 1,
            BotSkillUse.Defend => 1,
            BotSkillUse.SelfBuff => 1,
            BotSkillUse.PartyBuff => 1,
            BotSkillUse.Toggle => 2,
            _ => 3
        };
    }

    private static string SkillName(uint skillId)
    {
        return LocalizationManager.Instance.Get("skills", "name", skillId);
    }

    /// <summary>
    /// Whether the game data lets a skill be cast the way a rule wants it used
    /// </summary>
    private static bool CanAim(Skills.Templates.SkillTemplate template, BotSkillUse use)
    {
        return use switch
        {
            BotSkillUse.Attack => template.TargetSelection == SkillTargetSelection.Target
                                  && template.TargetType is SkillTargetType.Hostile or SkillTargetType.AnyUnit or SkillTargetType.Others,
            BotSkillUse.AttackNear => template.TargetSelection == SkillTargetSelection.Source || template.TargetType == SkillTargetType.Self,
            BotSkillUse.SelfBuff or BotSkillUse.PartyBuff or BotSkillUse.Defend or BotSkillUse.SelfHeal => template.TargetType is SkillTargetType.Self or SkillTargetType.Friendly
                or SkillTargetType.Party or SkillTargetType.Raid or SkillTargetType.AnyUnit,
            _ => false
        };
    }

    /// <summary>
    /// Logs once how much of the rotation table this server's skill data knows by name
    /// </summary>
    private static void ReportRotationCoverage()
    {
        if (Interlocked.Exchange(ref s_coverageReported, 1) != 0)
            return;

        var matched = new HashSet<string>(StringComparer.Ordinal);
        var allNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in SkillManager.Instance.GetSkillTemplates())
        {
            var name = SkillName(template.Id);
            if (!string.IsNullOrWhiteSpace(name))
                allNames.Add(name);
            if (BotRotations.TryFind(name, out var rule))
                matched.Add(rule.Name);
        }

        RotationRulesMatched = matched.Count;
        var missing = BotRotations.Rules.Where(rule => !matched.Contains(rule.Name)).Select(rule => rule.Name).ToList();
        Logger.Info($"Bot rotations: {matched.Count} of {BotRotations.Rules.Count} skill names found in the game data"
                    + (missing.Count > 0 ? $", not found: {string.Join(", ", missing)}" : ""));

        // A skill this game version spells differently usually still shares a word with the name in the table
        foreach (var name in missing)
        {
            var word = name.Split(' ', '\'').Where(part => part.Length >= 5).OrderByDescending(part => part.Length).FirstOrDefault();
            if (word == null)
                continue;

            var stem = word[..Math.Min(word.Length, 7)];
            var similar = allNames.Where(candidate => candidate.Contains(stem, StringComparison.OrdinalIgnoreCase)).Take(5).ToList();
            if (similar.Count > 0)
                Logger.Info($"Bot rotations: nothing is called \"{name}\", similar names in the game data: {string.Join(", ", similar)}");
        }
    }

    /// <summary>
    /// Only skills aimed at one enemy are used without a rule. Ground targets, toggles and channels need more than a target id.
    /// </summary>
    private static bool IsSimpleAttackSkill(Skills.Templates.SkillTemplate template)
    {
        return template.TargetType == SkillTargetType.Hostile
               && template.TargetSelection == SkillTargetSelection.Target
               && template.ToggleBuffId == 0
               && template.ChannelingTime == 0
               && template.Id > 4;
    }

    private static float GetAttackRange(Character character)
    {
        var weapon = character.Equipment?.GetItemBySlot((int)EquipmentItemSlot.Mainhand);
        if (weapon?.Template is WeaponTemplate { HoldableTemplate.MaxRange: > 0 } weaponTemplate)
            return weaponTemplate.HoldableTemplate.MaxRange;

        return DefaultAttackRange;
    }

    /// <summary>
    /// The party leader's target comes first, then NPCs that are already attacking the bot,
    /// then, when grinding, the nearest hostile NPC
    /// </summary>
    private Unit FindTarget(Character character)
    {
        // In the arena there is nothing but the other side
        if (bot.Arena.InGame)
            return bot.Arena.FindEnemy(character);

        // A leader can tell a bot not to fight, or not to fight far from the leader
        if (!bot.Orders.MayFight(character))
            return null;

        // In a battle between two raids the others come before anything else
        if (_outing.Side?.FindFoe(character, bot.Social.Leader) is { } foe && IsValidTarget(character, foe))
            return foe;

        // In a party the leader's fight comes first
        var assist = bot.Social.GetAssistTarget();
        if (assist != null && IsValidTarget(character, assist))
            return assist;

        // A player who is hitting the bot comes before any mob
        var playerAttacker = _pvp.FindAttacker(character);
        if (playerAttacker != null)
            return playerAttacker;

        // Then a player who is hitting someone of the bot's side nearby
        var allyAttacker = _pvp.FindAllyAttacker(character, Grind || bot.Social.Leader != null);
        if (allyAttacker != null)
            return allyAttacker;

        if (_outing.Task is { } task)
            return FindPartyTarget(character, task);

        var radius = Grind ? MathF.Max(DefendRadius, Config.GrindRadius) : DefendRadius;
        var nearby = WorldManager.GetAround<Npc>(character, radius);

        Npc attacker = null;
        Npc prey = null;
        Npc questPrey = null;
        var preyAdds = 0;
        var inParty = bot.Party.IsTogether(DateTime.UtcNow);
        var attackerDistance = float.MaxValue;
        var preyDistance = float.MaxValue;
        var questPreyDistance = float.MaxValue;

        // A bot that is gathering only defends itself
        var hunting = Grind && !_resting && !_gatherer.IsBusy && !_packRunner.IsCarrying && !_outing.IsBusy;

        foreach (var npc in nearby)
        {
            if (!IsValidTarget(character, npc))
                continue;

            var distance = character.GetDistanceTo(npc);
            if (npc.CurrentTarget?.ObjId == character.ObjId || (inParty && bot.Party.IsMember(character, npc.CurrentTarget)))
            {
                if (distance < attackerDistance)
                {
                    attacker = npc;
                    attackerDistance = distance;
                }
            }
            else if (hunting && distance <= Config.GrindRadius
                     && npc.Level <= character.Level + Config.GrindMaxLevelAbove)
            {
                if (_quester.IsPrey(npc))
                {
                    if (distance < questPreyDistance)
                    {
                        questPrey = npc;
                        questPreyDistance = distance;
                    }
                }
                else if (!_questBusy)
                {
                    // On the way somewhere for a quest the bot leaves other mobs alone.
                    // A mob standing alone is taken before a nearer one in a group.
                    var adds = Config.CarefulPulls ? CountAdds(character, npc, nearby) : 0;
                    if (BotCombatRules.TooManyAdds(adds, Config.PullMaxAdds, inParty))
                    {
                        BotCombatRules.CountPullSkipped();
                        continue;
                    }

                    var score = BotCombatRules.PullScore(distance, adds, Config.PullAddPenalty);
                    if (score < preyDistance)
                    {
                        prey = npc;
                        preyDistance = score;
                        preyAdds = adds;
                    }
                }
            }
        }

        // What the quest asks for comes before whatever happens to be closest
        var picked = (Unit)attacker ?? (Unit)_pvp.FindPrey(character, hunting) ?? questPrey ?? prey;
        _foundAdds = ReferenceEquals(picked, prey) ? preyAdds : 0;
        return picked;
    }

    /// <summary>
    /// What a bot attacks that takes its party somewhere, first whatever is on the party and then what its task asks for
    /// </summary>
    private Unit FindPartyTarget(Character character, BotOutingTask task)
    {
        _foundAdds = 0;
        var nearby = new List<Npc>();
        Npc attacker = null;
        var attackerDistance = float.MaxValue;
        foreach (var npc in WorldManager.GetAround<Npc>(character, DefendRadius))
        {
            if (!IsValidTarget(character, npc))
                continue;

            nearby.Add(npc);
            var distance = character.GetDistanceTo(npc);
            if (distance < attackerDistance && (npc.CurrentTarget?.ObjId == character.ObjId || bot.Party.IsMember(character, npc.CurrentTarget)))
            {
                attacker = npc;
                attackerDistance = distance;
            }
        }

        return attacker ?? (_resting ? null : task.FindPrey(character, nearby));
    }

    /// <summary>How many mobs would come along when the bot attacks this one</summary>
    private static int CountAdds(Character character, Npc target, IEnumerable<Npc> nearby)
    {
        var count = 0;
        foreach (var other in nearby)
        {
            if (other == null || ReferenceEquals(other, target) || other.IsDead || other.IsInBattle)
                continue;
            if (other.GetDistanceTo(target) <= Config.PullAddRadius && character.CanAttack(other))
                count++;
        }

        return count;
    }

    private bool IsValidTarget(Character character, Unit target)
    {
        if (target == null || target.IsDead || target.Hp <= 0 || target.ObjId == 0)
            return false;
        if (target.Transform.InstanceId != character.Transform.InstanceId || !BotStalemate.IsThere(character, target))
            return false;
        if (character.GetDistanceTo(target) > Config.LeashDistance || _stalemate.Avoids(target, DateTime.UtcNow))
            return false;

        if (BotPvp.IsProtected(character, target) || (target is Npc npc && BotAngler.IsSportFish(npc)))
            return false;

        return character.CanAttack(target);
    }

    private void SetTarget(Character character, Unit target)
    {
        _target = target;
        if (target is Npc { IsDead: false } mob)
        {
            _areaLevel = BotPopulationRules.AreaLevel(_areaLevel, _areaSamples, mob.Level);
            _areaSamples++;
        }

        _targetAdds = 0;
        _lastCastAt = DateTime.UtcNow;
        _closeInUntil = default;
        _skillBackoffUntil.Clear();
        bot.Send<CSChangeTargetPacket>(stream => stream.WriteBc(target.ObjId));
    }

    private void ClearTarget(Character character)
    {
        bot.Mover.StopChase();
        if (_target == null && character.CurrentTarget == null)
            return;

        _target = null;
        character.StopAutoSkill(character);
        bot.Send<CSChangeTargetPacket>(stream => stream.WriteBc(0));
        EndFightSkills(character);
    }

    /// <summary>
    /// The fight is over: a channel that is still running is let go, the way a player moves on, and songs and
    /// other toggles are switched off so they do not drain mana on the road
    /// </summary>
    private void EndFightSkills(Character character)
    {
        if (character.SkillTask is Tasks.Skills.EndChannelingTask channel)
        {
            var tlId = channel.Skill.TlId;
            var objId = character.ObjId;
            // Field order of CSStopCastingPacket
            bot.Send<CSStopCastingPacket>(stream =>
            {
                stream.Write(tlId);
                stream.Write((ushort)0); // plot
                stream.WriteBc(objId);
            });
        }

        // The same goes for an attack that runs as a script
        if (character.ActivePlotState is { IsCasting: true, ActiveSkill: { TlId: > 0 } attack }
            && _kit.Exists(entry => entry.Use is BotSkillUse.Attack or BotSkillUse.AttackNear && entry.Template.Id == attack.Template.Id))
        {
            var plotTlId = attack.TlId;
            var objId = character.ObjId;
            bot.Send<CSStopCastingPacket>(stream =>
            {
                stream.Write((ushort)0);
                stream.Write(plotTlId);
                stream.WriteBc(objId);
            });
        }

        foreach (var (template, use, _, _, _) in _kit)
        {
            if (use == BotSkillUse.Toggle && character.Buffs.CheckBuff(template.ToggleBuffId))
                character.Buffs.RemoveBuff(template.ToggleBuffId);
        }
    }
}
