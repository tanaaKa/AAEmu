using System.Collections.Concurrent;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.StaticValues;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Takes a bot on a trip that was planned on the travel map, leg by leg. Walking is left to the mover and riding
/// to <see cref="BotRider"/>, which calls the mount on its own when the mover has far to go.
/// Rides on carriages and airships are left to <see cref="BotPassenger"/>. With those switched off the bot walks the
/// carriage's road, or with Bots.TravelTransferTeleport it waits at the stop for the time of the ride and is then
/// moved to the other stop.
/// Recall and portals are cast for real. The game then waits for a client to say it arrived, which the bot
/// does by taking its place at the other end.
/// </summary>
public class BotTraveller(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Time a route search counts for calling a mount and getting on, in seconds</summary>
    public const float MountOverheadSeconds = 6f;

    /// <summary>How close to a point where the bot stops counts as there, in meters</summary>
    private const float ArriveRange = 3f;

    /// <summary>How close to a point the bot only passes counts as there, in meters. More than the distance at
    /// which <see cref="BotRider"/> gets off, so a riding bot stays on its mount from place to place.</summary>
    private const float PassRange = 28f;

    /// <summary>The bot counts as getting closer when it gained this much, in meters</summary>
    private const float ProgressStep = 3f;

    /// <summary>A bot this much further from its next point than it ever was has been moved by something else, in meters</summary>
    private const float OffRouteMargin = 300f;

    /// <summary>A break in the updates longer than this is a fight or a rest and does not count as time on the road</summary>
    private static readonly TimeSpan s_pauseGap = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan s_rideRetry = TimeSpan.FromSeconds(5);

    /// <summary>How long the effect of a finished cast may take to show</summary>
    private static readonly TimeSpan s_spellGrace = TimeSpan.FromSeconds(6);

    /// <summary>A rider hands over to its passenger this far from the stop of an airship, whose tower may stand anywhere around it, in meters</summary>
    private const float AirshipRange = 60f;

    /// <summary>A second aboard counts for this much of one on the road when the bot is in the mood for a ride</summary>
    private const float RideMood = 0.5f;

    /// <summary>After a ride that did not work out the bot travels without them for this long</summary>
    private static readonly TimeSpan s_noRides = TimeSpan.FromMinutes(5);

    /// <summary>After a spell the game refused the bot travels without it for this long</summary>
    private static readonly TimeSpan s_spellRetry = TimeSpan.FromMinutes(10);

    /// <summary>How far in front of itself a bot opens a portal, in meters. The game allows 3.</summary>
    private const float PortalDistance = 2f;

    /// <summary>A trip to another continent burns this many stones</summary>
    private const int PortalStones = 3;

    private static readonly ConcurrentDictionary<FactionsEnum, (List<Portal> Portals, List<JVector> Points)> s_portalPoints = new();

    private static int s_trips;
    private static int s_arrived;
    private static int s_stuck;
    private static int s_late;
    private static int s_noRoute;
    private static int s_replans;
    private static int s_transferWalks;
    private static int s_transferRides;
    private static int s_recalls;
    private static int s_portals;
    private static int s_spellsRefused;
    private static long s_nextErrorLog;

    private List<BotTravelLeg> _legs;
    private int _leg;
    private int _via;
    private JVector _goal;
    private DateTime _deadline;
    private DateTime _progressAt;
    private DateTime _lastUpdate;
    private DateTime _rideUntil;
    private DateTime _recallReadyAt;
    private DateTime _portalReadyAt;
    private DateTime _ridesReadyAt;
    private bool _wantsRide;
    private bool _riding;
    private DateTime _spellUntil;
    private int _spellTries;
    private float _bestDistance;
    private bool _replanned;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: how the trips of all bots went since the server started, and what the map holds</summary>
    public static string Diagnostics =>
        $"{s_trips} trips, {s_arrived} arrived, {s_stuck} stuck, {s_late} too slow, {s_noRoute} without a route, {s_replans} planned again, "
        + $"{s_transferWalks} carriage roads walked, {s_transferRides} rides, {s_recalls} recalls, {s_portals} portals, "
        + $"{s_spellsRefused} teleports refused; map: {BotTravelGraph.Diagnostics}";

    /// <summary>Others wait for the bot, so it takes the quickest way and never a ride for the fun of it</summary>
    public bool IsInHurry { get; init; }

    /// <summary>True from <see cref="TravelTo(JVector)"/> until the bot arrived or gave up</summary>
    public bool IsTravelling => _legs != null;

    /// <summary>True once the last trip ended where it was meant to</summary>
    public bool Arrived { get; private set; }

    /// <summary>Where the current or the last trip goes</summary>
    public JVector Goal => _goal;

    /// <summary>How the bot is travelling right now, null when it is not</summary>
    public BotTravelLegKind? CurrentLeg => _legs is { } legs && _leg < legs.Count ? legs[_leg].Kind : null;

    /// <summary>How long the rest of the trip was planned to take, in seconds</summary>
    public float PlannedSeconds => _legs?.Skip(_leg).Sum(leg => leg.Seconds) ?? 0f;

    /// <summary>The legs of the current trip, for the bot list and for tests in game</summary>
    public string Route => _legs == null ? "" : string.Join(" > ", _legs.Skip(_leg).Select(leg => $"{leg.Kind} {leg.Seconds:F0}s"));

    /// <summary>
    /// Plans a trip from where the bot stands and starts it
    /// </summary>
    /// <returns>False when the bot is not in the world or there is no way to the goal</returns>
    public bool TravelTo(JVector goal)
    {
        var character = bot.Character;
        return character != null && TravelTo(character, goal, DateTime.UtcNow);
    }

    /// <summary>
    /// Plans a trip from where the character stands and starts it
    /// </summary>
    /// <returns>False when there is no way to the goal</returns>
    public bool TravelTo(Character character, JVector goal, DateTime now)
    {
        try
        {
            _replanned = false;
            _wantsRide = !IsInHurry && Random.Shared.Next(100) < Config.TravelRidePercent;
            if (!Plan(character, goal, now))
                return false;

            Interlocked.Increment(ref s_trips);
            return true;
        }
        catch (Exception e)
        {
            Report(e, "plan a trip");
            _legs = null;
            return false;
        }
    }

    /// <summary>
    /// Gives the trip up
    /// </summary>
    /// <param name="stop">Whether the bot also stops walking</param>
    public void Cancel(bool stop = true)
    {
        if (_legs == null)
            return;

        _legs = null;
        _rideUntil = default;
        _spellUntil = default;
        QuitRide();
        if (stop)
            bot.Mover.Stop();
    }

    private void QuitRide()
    {
        if (_riding)
            bot.Brain.Passenger.Quit();
        _riding = false;
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world. Does not touch the mover.
    /// </summary>
    public void Reset()
    {
        _legs = null;
        _rideUntil = default;
        _spellUntil = default;
        _recallReadyAt = default;
        _portalReadyAt = default;
        _ridesReadyAt = default;
        _riding = false;
        _lastUpdate = default;
        Arrived = false;
    }

    /// <summary>
    /// Keeps the bot going. Called on every decision tick on which the bot is free to travel.
    /// </summary>
    /// <returns>True while the trip goes on. False when there is none, see <see cref="Arrived"/> for how the last one ended.</returns>
    public bool Update(Character character, DateTime now)
    {
        if (_legs == null)
            return false;

        try
        {
            // Time spent on a fight or a rest is not time on the road
            if (_lastUpdate != default && now - _lastUpdate > s_pauseGap)
            {
                var gap = now - _lastUpdate;
                _deadline += gap;
                _progressAt += gap;
                if (_rideUntil != default)
                    _rideUntil += gap;
                if (_spellUntil != default)
                    _spellUntil += gap;
            }

            _lastUpdate = now;

            if (_leg >= _legs.Count)
                return Finish(true);

            if (now > _deadline)
            {
                Interlocked.Increment(ref s_late);
                return Finish(false);
            }

            var leg = _legs[_leg];
            if (leg.Ride != null)
                return TakeRide(character, now, leg);
            if (leg.Kind == BotTravelLegKind.Portal)
                return Teleport(character, now, leg, true);
            if (leg.Kind == BotTravelLegKind.Recall)
            {
                return Config.TravelRecallCast
                    ? Teleport(character, now, leg, false)
                    : Ride(character, now, leg, Config.TravelRecallCastSeconds, true);
            }
            if (leg.Kind == BotTravelLegKind.Transfer && Config.TravelTransferTeleport)
                return Ride(character, now, leg, leg.Seconds, false);

            return Walk(character, now, leg);
        }
        catch (Exception e)
        {
            Report(e, "travel");
            _legs = null;
            Arrived = false;
            return false;
        }
    }

    private bool Plan(Character character, JVector goal, DateTime now)
    {
        var position = character.Transform.World.Position;
        // Nobody teleports with a trade pack on the back
        var hasLoad = bot.Brain.PackRunner.HasLoad;
        var carriesPack = hasLoad || BotPackRunner.TradePackOf(character) != null;
        var options = new BotTravelOptions
        {
            WalkSpeed = Config.RunSpeed,
            MountSpeed = Config.MountSpeed,
            CanMount = Config.Mounts && character.Level >= Config.MountMinLevel && (!carriesPack || Config.PackRideWhileCarrying),
            MountMinDistance = Config.MountMinDistance,
            MountOverheadSeconds = MountOverheadSeconds
        };

        List<BotTravelLeg> legs = null;
        if (Config.Travel)
        {
            var map = BotTravelGraph.Get(character.ParentWorld);
            if (map != null)
            {
                // A wagon does not fit on a carriage
                var rides = Config.TravelRides && now >= _ridesReadyAt && !hasLoad;
                if (rides)
                {
                    options = options with
                    {
                        RideDeparture = (ride, seconds) => BotTransfers.Departure(ride, seconds, Config.RunSpeed, Config.TravelRideMaxWaitSeconds),
                        RideWeight = _wantsRide ? RideMood : 1f
                    };
                }

                // Whoever wants to ride does not take the short way
                var maySpell = !carriesPack && !(rides && _wantsRide);
                if (Config.TravelRecall && maySpell && now >= _recallReadyAt)
                    options = options with { RecallPoint = RecallPoint(character), RecallSeconds = Config.TravelRecallCastSeconds };

                if (maySpell && MayOpenPortal(character, now))
                {
                    options = options with
                    {
                        PortalPoints = PortalPoints(character).Points,
                        PortalSeconds = CastSeconds(Config.TravelPortalSkillId) + Math.Max(0, Config.TravelPortalMinSavedSeconds)
                    };
                }

                legs = map.FindRoute(position, goal, options);
            }
        }

        if (legs == null)
        {
            // The map knows no way. A goal that is not too far is walked straight at, as bots did before.
            var distance = BotTravelRules.Distance(position, goal);
            if (distance > Config.TravelMaxDirectDistance)
            {
                Interlocked.Increment(ref s_noRoute);
                return false;
            }

            var seconds = BotTravelRules.MoveSeconds(distance, options, out var kind);
            legs = [new BotTravelLeg(kind, position, goal, seconds, -1, [])];
        }

        _legs = legs;
        _leg = 0;
        _via = 0;
        _goal = goal;
        _rideUntil = default;
        _spellUntil = default;
        _spellTries = 0;
        _bestDistance = float.MaxValue;
        _progressAt = now;
        _lastUpdate = now;
        _deadline = now + TimeSpan.FromSeconds(legs.Sum(leg => leg.Seconds) * 3 + 120);
        Arrived = false;
        return true;
    }

    /// <summary>
    /// Where recall would take a character: the return point of the district it is bound to, as the Return effect looks it up
    /// </summary>
    private static JVector? RecallPoint(Character character)
    {
        if (character.Faction == null)
            return null;

        var returnPointId = PortalManager.Instance.GetDistrictReturnPoint(character.ReturnDistrictId, character.Faction.Id);
        var portal = returnPointId == 0 ? null : PortalManager.Instance.GetRecallById(returnPointId);
        return portal == null ? null : new JVector(portal.X, portal.Y, portal.Z);
    }

    private bool Walk(Character character, DateTime now, BotTravelLeg leg)
    {
        var onLastPoint = _via >= leg.Via.Count;
        var target = onLastPoint ? leg.To : leg.Via[_via];
        var position = character.Transform.World.Position;
        var distance = BotTravelRules.Distance(position, target);

        // The bot stops at the end of the trip and where it is teleported, everything else it passes
        var next = onLastPoint && _leg < _legs.Count - 1 ? _legs[_leg + 1] : null;
        var stopsHere = onLastPoint && (next == null || IsRide(next));
        var atDock = next?.Ride is { } ride && BotTransfers.Get(ride.Line) is { IsAirship: true } && distance <= AirshipRange;
        if (atDock || BotTravelRules.Reached(distance, stopsHere, ArriveRange, PassRange))
        {
            if (onLastPoint)
            {
                if (leg.Kind == BotTravelLegKind.Transfer)
                    Interlocked.Increment(ref s_transferWalks);
                _leg++;
                _via = 0;
            }
            else
            {
                _via++;
            }

            _bestDistance = float.MaxValue;
            _progressAt = now;
            return _leg < _legs.Count || Finish(true);
        }

        if (distance < _bestDistance - ProgressStep)
        {
            _bestDistance = distance;
            _progressAt = now;
        }
        else if (distance > _bestDistance + OffRouteMargin)
        {
            // Died and revived somewhere else, or was summoned: the rest of the route no longer fits
            if (_replanned || !Plan(character, _goal, now))
                return Finish(false);

            _replanned = true;
            Interlocked.Increment(ref s_replans);
            return true;
        }
        else if (now - _progressAt > TimeSpan.FromSeconds(Math.Max(10, Config.TravelStuckSeconds)))
        {
            Interlocked.Increment(ref s_stuck);
            bot.Mover.Stop();
            return Finish(false);
        }

        // Something else may have sent the mover elsewhere in the meantime: a gathered node, the way back from a fight
        if (bot.Mover.IsIdle || MathF.Abs(bot.Mover.RemainingDistance(character) - distance) > 2f)
            bot.Mover.Goto(target);

        return true;
    }

    /// <summary>
    /// Leaves the bot to its passenger until the ride is over
    /// </summary>
    private bool TakeRide(Character character, DateTime now, BotTravelLeg leg)
    {
        var passenger = bot.Brain.Passenger;
        if (!_riding)
        {
            passenger.Start(character, leg.Ride, now);
            _riding = true;
        }

        _progressAt = now;
        switch (passenger.Update(character, now))
        {
            case BotPassage.Busy:
                return true;

            case BotPassage.Arrived:
                _riding = false;
                passenger.Reset();
                _leg++;
                _via = 0;
                _bestDistance = float.MaxValue;
                return _leg < _legs.Count || Finish(true);

            default:
                _riding = false;
                passenger.Reset();
                _ridesReadyAt = now + s_noRides;
                return Plan(character, _goal, now) || Finish(false);
        }
    }

    private static bool IsRide(BotTravelLeg leg)
    {
        return leg.Kind is BotTravelLegKind.Recall or BotTravelLegKind.Portal
            || (leg.Kind == BotTravelLegKind.Transfer && Config.TravelTransferTeleport);
    }

    private bool MayOpenPortal(Character character, DateTime now)
    {
        return Config.TravelPortals && now >= _portalReadyAt && character.Faction != null
            && character.Level >= Config.TravelPortalMinLevel
            && character.Transform.InstanceId == WorldManager.DefaultInstanceId
            && (Config.TravelPortalGiveStones || CountStones(character) >= PortalStones);
    }

    /// <summary>
    /// The return points of a bot's faction, which are the places it can open a portal to
    /// </summary>
    private static (List<Portal> Portals, List<JVector> Points) PortalPoints(Character character)
    {
        return s_portalPoints.GetOrAdd(character.Faction.Id, faction =>
        {
            var portals = PortalManager.Instance.GetReturnPointsOfFaction(faction)
                .Where(portal => ZoneManager.Instance.GetZoneByKey(portal.ZoneId) is { Closed: false }
                    && BotMover.InsideWorld(character, portal.X, portal.Y))
                .ToList();
            return (portals, portals.Select(portal => new JVector(portal.X, portal.Y, portal.Z)).ToList());
        });
    }

    private static float CastSeconds(uint skillId)
    {
        return (SkillManager.Instance.GetSkillTemplate(skillId)?.CastingTime ?? 10000) / 1000f;
    }

    private static int CountStones(Character character)
    {
        var total = 0;
        foreach (var item in character.Inventory.Bag.Items)
        {
            if (item.TemplateId == Config.TravelPortalStoneItemId)
                total += item.Count;
        }

        return total;
    }

    /// <summary>
    /// Takes the bot to the end of a leg with the recall spell or through a portal it opens
    /// </summary>
    private bool Teleport(Character character, DateTime now, BotTravelLeg leg, bool portal)
    {
        _progressAt = now;
        if (_spellUntil == default)
        {
            bot.Mover.Stop();

            // Not from the saddle and not while something else is being cast
            if (character.IsRiding)
            {
                bot.Brain.DismountLostMount(character);
                return true;
            }

            if (character.IsInBattle || character.SkillTask != null || !bot.Mover.IsIdle)
                return true;

            var skillId = portal ? Config.TravelPortalSkillId : Config.TravelRecallSkillId;
            var result = portal ? OpenPortal(character, leg, skillId) : CastOnSelf(character, skillId);
            if (result != SkillResult.Success)
                return WithoutSpell(character, now, portal, $"the game answered {result}");

            _spellUntil = now + TimeSpan.FromSeconds(CastSeconds(skillId)) + s_spellGrace;
            return true;
        }

        // The portal a bot opened stands right in front of it, stepping in is one packet
        if (portal && !character.DisabledSetPosition && character.SkillTask == null)
        {
            var door = WorldManager.GetAround<Units.Portal>(character, PortalDistance + 6f).FirstOrDefault(npc => npc.OwnerId == character.Id);
            if (door != null)
            {
                var doorId = door.ObjId;
                bot.Send<CSUsePortalPacket>(stream =>
                {
                    stream.WriteBc(doorId);
                    stream.Write(true);
                });

                if (!character.DisabledSetPosition)
                    return WithoutSpell(character, now, true, "the portal did not let it in");
            }
        }

        // The game has sent the character off and waits for its client to say that it arrived
        if (character.DisabledSetPosition)
        {
            character.DisabledSetPosition = false;
            _spellUntil = default;
            if (!BotManager.Instance.Teleport(bot, leg.To.X, leg.To.Y, leg.To.Z))
                return Finish(false);

            if (portal)
            {
                _portalReadyAt = now + TimeSpan.FromMinutes(Math.Max(0, Config.TravelPortalCooldownMinutes));
                Interlocked.Increment(ref s_portals);
            }
            else
            {
                _recallReadyAt = now + TimeSpan.FromMinutes(Math.Max(0, Config.TravelRecallCooldownMinutes));
                Interlocked.Increment(ref s_recalls);
            }

            _leg++;
            _via = 0;
            _bestDistance = float.MaxValue;
            return _leg < _legs.Count || Finish(true);
        }

        if (now < _spellUntil)
            return true;

        // The cast was broken off, by a hit or by something else the bot did. One more try, then on foot.
        _spellUntil = default;
        return ++_spellTries < 2 || WithoutSpell(character, now, portal, "the cast did not finish");
    }

    private static SkillResult CastOnSelf(Character character, uint skillId)
    {
        var template = SkillManager.Instance.GetSkillTemplate(skillId);
        if (template == null)
            return SkillResult.Failure;

        return new Skill(template, character).Use(character, new SkillCasterUnit(character.ObjId),
            new SkillCastUnitTarget(character.ObjId), SkillObject.GetByType(SkillObjectType.None), true, out _);
    }

    /// <summary>
    /// Casts the portal spell the way a client does that picked a place from its teleport book
    /// </summary>
    private static SkillResult OpenPortal(Character character, BotTravelLeg leg, uint skillId)
    {
        var template = SkillManager.Instance.GetSkillTemplate(skillId);
        var known = PortalPoints(character);
        var index = known.Points.FindIndex(point => BotTravelRules.Distance(point, leg.To) < 1f);
        if (template == null || index < 0)
            return SkillResult.Failure;

        var missing = PortalStones - CountStones(character);
        if (missing > 0)
        {
            if (!Config.TravelPortalGiveStones)
                return SkillResult.Failure;

            var stones = ItemManager.Instance.Create(Config.TravelPortalStoneItemId, missing, 0);
            if (stones == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, stones))
                return SkillResult.Failure;
        }

        // A bot knows the return points of its faction without having walked to each of them
        var destination = known.Portals[index];
        character.Portals.DistrictPortals.TryAdd(destination.Id, destination);

        var position = character.Transform.World.Position;
        var facing = character.Transform.World.Rotation.Z + MathF.PI / 2f;
        var info = (SkillObjectPortalInfo)SkillObject.GetByType(SkillObjectType.PortalInfo);
        info.Type = 1;
        info.Id = (int)destination.Id;
        info.X = position.X + MathF.Cos(facing) * PortalDistance;
        info.Y = position.Y + MathF.Sin(facing) * PortalDistance;
        info.Z = position.Z;

        return new Skill(template, character).Use(character, new SkillCasterUnit(character.ObjId),
            new SkillCastUnitTarget(character.ObjId), info, true, out _);
    }

    /// <summary>
    /// Plans the rest of the trip again without the spell that did not work
    /// </summary>
    private bool WithoutSpell(Character character, DateTime now, bool portal, string why)
    {
        if (Interlocked.Increment(ref s_spellsRefused) <= 10)
            Logger.Warn($"Bot {bot.Name} could not {(portal ? "open a portal" : "recall")}, {why}");

        if (portal)
            _portalReadyAt = now + s_spellRetry;
        else
            _recallReadyAt = now + s_spellRetry;

        _spellUntil = default;
        return Plan(character, _goal, now) || Finish(false);
    }

    /// <summary>
    /// STAND-IN for a ride the bot cannot really take: it stands still for as long as the ride or the cast would
    /// take and is then moved to where it ends
    /// </summary>
    private bool Ride(Character character, DateTime now, BotTravelLeg leg, float seconds, bool recall)
    {
        if (_rideUntil == default)
        {
            bot.Mover.Stop();
            _rideUntil = now + TimeSpan.FromSeconds(Math.Max(1f, seconds));
            return true;
        }

        _progressAt = now;
        if (now < _rideUntil)
            return true;

        // Not out of a fight and not from the saddle, the rider gets off on its own once the mover stands
        if (character.IsInBattle || character.IsRiding)
        {
            _rideUntil = now + s_rideRetry;
            return true;
        }

        _rideUntil = default;
        if (!BotManager.Instance.Teleport(bot, leg.To.X, leg.To.Y, leg.To.Z))
            return Finish(false);

        if (recall)
        {
            _recallReadyAt = now + TimeSpan.FromMinutes(Math.Max(0, Config.TravelRecallCooldownMinutes));
            Interlocked.Increment(ref s_recalls);
        }
        else
        {
            Interlocked.Increment(ref s_transferRides);
        }

        _leg++;
        _via = 0;
        _bestDistance = float.MaxValue;
        return _leg < _legs.Count || Finish(true);
    }

    /// <summary>
    /// Ends the trip
    /// </summary>
    /// <returns>Always false, which is what <see cref="Update"/> returns when the trip is over</returns>
    private bool Finish(bool arrived)
    {
        _legs = null;
        _rideUntil = default;
        _spellUntil = default;
        QuitRide();
        Arrived = arrived;
        if (arrived)
            Interlocked.Increment(ref s_arrived);
        return false;
    }

    /// <summary>
    /// Logs a failure, at most one a minute for all bots together
    /// </summary>
    private void Report(Exception e, string what)
    {
        var now = DateTime.UtcNow.Ticks;
        var next = Interlocked.Read(ref s_nextErrorLog);
        if (now < next || Interlocked.CompareExchange(ref s_nextErrorLog, now + TimeSpan.TicksPerMinute, next) != next)
            return;

        Logger.Warn(e, $"Bot {bot.Name} could not {what}");
    }
}
