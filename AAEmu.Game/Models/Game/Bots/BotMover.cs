using System.Runtime.CompilerServices;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

public enum BotMoveMode
{
    None,
    Goto,
    Follow
}

/// <summary>
/// Walks a bot. Movement is decided by the client in this game, so the mover plays the client:
/// it works out the next position each tick and sends it through the normal movement packet handler.
/// </summary>
public class BotMover(Bot bot)
{
    private static NLog.Logger Logger { get; } = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>How close to a goto point counts as arrived, in meters</summary>
    private const float GotoStopRange = 0.3f;

    /// <summary>A following bot starts walking again once its target is this much beyond the follow distance</summary>
    private const float FollowRestartMargin = 1.5f;

    /// <summary>A chasing bot starts running again once its target is this much beyond the chase range</summary>
    private const float ChaseRestartMargin = 0.5f;

    /// <summary>A standing bot turns to its chase target once it is off by more than this, in 1/128ths of a turn</summary>
    private const int FaceTolerance = 6;

    /// <summary>Longest time one tick may cover, so a server hitch does not turn into a jump</summary>
    private const float MaxTickSeconds = 0.5f;

    /// <summary>Longest time one step of a bot nobody is watching may cover, in seconds</summary>
    private const float MaxCoarseSeconds = 3f;

    /// <summary>A waypoint counts as passed once the bot is this close to it, in meters</summary>
    private const float WaypointReachedRange = 0.5f;

    /// <summary>A next waypoint further away than this cannot belong to where the bot is now, in meters</summary>
    private const float StaleWaypointRange = 250f;

    /// <summary>A route is searched again once the destination has moved this far from where the route ends, in meters</summary>
    private const float PathGoalDrift = 6f;

    /// <summary>Shortest time between two searches for the same moving destination</summary>
    private static readonly TimeSpan s_pathRefresh = TimeSpan.FromSeconds(1.5);

    /// <summary>A leg of a long walk has to bring the bot at least this much nearer to its destination, in meters</summary>
    private const float LegMinGain = 10f;

    /// <summary>After a search found nothing the bot walks straight for this long before it searches again</summary>
    private static readonly TimeSpan s_pathRetry = TimeSpan.FromSeconds(10);

    private readonly object _lock = new();
    private Queue<JVector> _path;
    // The way the bot was told to take, which is not searched again
    private Queue<JVector> _givenWay;
    private JVector _pathGoal;
    private DateTime _pathSearchedAt;
    private DateTime _pathRetryAt;
    private bool _pathIsLeg;
    private JVector _destination;
    private Character _followTarget;
    // Place in the formation around the followed character, in meters to its right and behind it
    private float _followRight;
    private float _followBack;
    private JVector _followSeenAt;
    private float _followDirX;
    private float _followDirY = 1f;

    /// <summary>How close to its place in a formation a bot stops, in meters</summary>
    private const float SlotStopRange = 1f;
    private Unit _chaseTarget;
    private float _chaseRange;
    private bool _moving;
    private Slave _wagon;
    private float _wagonHeading;

    /// <summary>A wagon turns this fast, in degrees per second</summary>
    private const float WagonTurn = 90f;

    private Units.Mate _mount;
    private DateTime _pausedUntil;

    /// <summary>A change of heading by more than this counts as turning around, in degrees</summary>
    private const float TurnAngle = 110f;

    /// <summary>This many turns in a short time on a small patch of ground are a bot that cannot make up its mind</summary>
    private const int TurnsForDither = 4;

    private const float DitherPatch = 20f;
    private static readonly TimeSpan s_ditherWindow = TimeSpan.FromSeconds(20);

    /// <summary>After turning back and forth a bot walks straight, without routes, for this long</summary>
    private static readonly TimeSpan s_ditherStraight = TimeSpan.FromSeconds(45);

    private static int s_dithers;
    private readonly (DateTime At, JVector To, string By)[] _orders = new (DateTime, JVector, string)[6];
    private int _orderCount;
    private bool _hasHeading;
    private float _lastHeading;
    private int _turns;
    private DateTime _turnsSince;
    private JVector _turnsAt;

    /// <summary>How often a bot was caught turning back and forth on one spot, for /bot info</summary>
    public static int Dithers => s_dithers;

    /// <summary>How far below the surface a swimming bot's feet are, in meters</summary>
    private const float SwimSubmerge = 1.1f;

    /// <summary>A goal under water is dived for once the bot is this close to it, in meters</summary>
    private const float DiveRange = 15f;

    /// <summary>A bot that came up for air stays up this long</summary>
    private static readonly TimeSpan s_airTime = TimeSpan.FromSeconds(15);

    /// <summary>How often a standing bot looks whether it stands in deep water</summary>
    private static readonly TimeSpan s_floatCheck = TimeSpan.FromSeconds(1);

    private static int s_swims;
    private static int s_airTrips;
    private bool _swimming;
    private DateTime _airUntil;
    private DateTime _nextFloatCheck;

    /// <summary>True while the bot is in water too deep to stand in</summary>
    public bool IsSwimming => _swimming;

    /// <summary>For /bot info</summary>
    public static string WaterDiagnostics => $"{s_swims} swims, {s_airTrips} trips up for air";

    public BotMoveMode Mode { get; private set; }

    /// <summary>
    /// True when the bot has nowhere to go: no goto, no follow and no chase
    /// </summary>
    public bool IsIdle => Mode == BotMoveMode.None && _chaseTarget == null;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// Walk to a world position and stop there
    /// </summary>
    public void Goto(JVector destination, [CallerFilePath] string file = "", [CallerMemberName] string member = "")
    {
        lock (_lock)
        {
            // Kept for the report on a bot that turns back and forth
            if (Mode != BotMoveMode.Goto || MathUtil.CalculateDistance(_destination, destination) > 3f)
            {
                _orders[_orderCount++ % _orders.Length] =
                    (DateTime.UtcNow, destination, $"{Path.GetFileNameWithoutExtension(file)}.{member}");
            }

            _destination = destination;
            _followTarget = null;
            _path = null;
            Mode = BotMoveMode.Goto;
        }
    }

    /// <summary>
    /// Walk along a given way and stop at its end. The bot takes the heights of its points,
    /// for places where the ground below says nothing: the stairs of a tower.
    /// </summary>
    /// <param name="way">Points in walking order, at least one</param>
    public void GotoAlong(IReadOnlyList<JVector> way, [CallerFilePath] string file = "", [CallerMemberName] string member = "")
    {
        lock (_lock)
        {
            Goto(way[^1], file, member);
            _path = _givenWay = new Queue<JVector>(way);
        }
    }

    /// <summary>
    /// True while the bot walks the way it was given with <see cref="GotoAlong"/>
    /// </summary>
    public bool IsOnGivenWay => _path is { } path && ReferenceEquals(path, _givenWay);

    /// <summary>
    /// Keep walking after a character until told otherwise
    /// </summary>
    public void Follow(Character target)
    {
        lock (_lock)
        {
            _path = null;
            _followTarget = target;
            Mode = BotMoveMode.Follow;
        }
    }

    /// <summary>
    /// Sets where the bot walks while it follows, a place beside and behind the one it follows in place of its heels.
    /// The direction the followed character last walked in counts as its front.
    /// </summary>
    /// <param name="right">Meters to the right</param>
    /// <param name="back">Meters behind</param>
    public void SetFollowSlot(float right, float back)
    {
        lock (_lock)
        {
            _followRight = right;
            _followBack = back;
        }
    }

    /// <summary>
    /// Stand still. The stop is shown to nearby players on the next tick.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            _followTarget = null;
            Mode = BotMoveMode.None;
        }
    }

    /// <summary>
    /// Run to a unit and stay within a range of it, for combat.
    /// Takes priority over goto and follow until <see cref="StopChase"/>.
    /// </summary>
    /// <param name="target">Unit to stay close to</param>
    /// <param name="range">Distance between the two centers to stop at, in meters</param>
    public void Chase(Unit target, float range)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(_chaseTarget, target))
                _path = null;
            _chaseTarget = target;
            _chaseRange = range;
        }
    }

    /// <summary>
    /// Has the bot stand still until a moment, for things that need it to: calling a mount. A past time ends the pause.
    /// </summary>
    public void PauseUntil(DateTime until)
    {
        _pausedUntil = until;
    }

    /// <summary>
    /// Turns a standing bot towards a point
    /// </summary>
    public void Look(JVector point)
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character != null && !_moving)
                Face(character, point);
        }
    }

    /// <summary>
    /// How far the bot still has to go to the place or the character it is walking to, in meters.
    /// Zero when it stands still or is chasing a target in a fight.
    /// </summary>
    public float RemainingDistance(Character character)
    {
        lock (_lock)
        {
            if (_chaseTarget != null)
                return 0f;

            var position = character.Transform.World.Position;
            switch (Mode)
            {
                case BotMoveMode.Goto:
                    return MathF.Sqrt(MathF.Pow(_destination.X - position.X, 2) + MathF.Pow(_destination.Y - position.Y, 2));
                case BotMoveMode.Follow when _followTarget != null:
                    var target = _followTarget.Transform.World.Position;
                    return MathF.Sqrt(MathF.Pow(target.X - position.X, 2) + MathF.Pow(target.Y - position.Y, 2));
                default:
                    return 0f;
            }
        }
    }

    /// <summary>
    /// Ends a chase, the bot goes back to its goto or follow order
    /// </summary>
    public void StopChase()
    {
        lock (_lock)
        {
            if (_chaseTarget != null)
                _path = null;
            _chaseTarget = null;
        }
    }

    /// <summary>
    /// Drops the current route, for when something else moved the bot. Takes no lock, the worst case is one stale step.
    /// </summary>
    public void ClearPath()
    {
        _path = null;
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world.
    /// Takes no lock: it is called while the manager holds its own lock, and a tick that is mid-move may need that one.
    /// </summary>
    public void Reset()
    {
        _followTarget = null;
        _followRight = 0f;
        _followBack = 0f;
        _path = null;
        _chaseTarget = null;
        Mode = BotMoveMode.None;
        _moving = false;
        _swimming = false;
        _hasHeading = false;
        _turns = 0;
        _airUntil = default;
        _nextFloatCheck = default;
    }

    /// <summary>
    /// Advances the bot by one tick
    /// </summary>
    /// <param name="deltaSeconds">Time since the previous tick</param>
    /// <param name="coarse">Nobody is watching: one long step is allowed in place of many short ones</param>
    public void Update(float deltaSeconds, bool coarse = false)
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character == null)
                return;

            var chase = _chaseTarget;
            if (chase != null && chase.Transform.InstanceId != character.Transform.InstanceId)
                chase = _chaseTarget = null;

            // A bot on a deck or a lift goes where that goes
            if (bot.Brain.Passenger.TryStep(character, deltaSeconds, out var carried))
            {
                _mount = null;
                _swimming = false;
                _moving = false;
                _path = null;
                if (carried != null)
                    Send(character, carried);
                return;
            }

            // A riding bot moves its mount, which carries it along
            _mount = BotRider.MountOf(character);
            if (_mount != null && !IsInWorld(character, _mount))
            {
                // A mount the world no longer knows cannot be moved, the game refuses every step for it
                bot.Brain.DismountLostMount(character);
                _mount = null;
                return;
            }

            _wagon = _mount == null ? bot.Brain.Cart.Driven : null;
            if (_wagon != null && !IsInWorld(character, _wagon))
            {
                // The same goes for a wagon, a bot sat on one for hours
                Interlocked.Increment(ref s_lost);
                bot.Brain.Cart.PutAway(character);
                _wagon = null;
                return;
            }

            if (!character.DisabledSetPosition && character.IsVisible && !IsInWorld(character, character))
            {
                // Every step of a bot the world has lost is refused, so it is entered again
                Interlocked.Increment(ref s_lost);
                Logger.Warn($"Bot {bot.Name} ({character.ObjId}) was missing in the world and is entered again");
                character.ParentWorld?.AddObject(character);
            }

            // A bot in the air is flown by its glider, whatever the mover was told meanwhile. Asked on every tick,
            // also on the ground: that is how the glider learns which way the bot is heading.
            var glideGoal = chase?.Transform.World.Position
                ?? (Mode == BotMoveMode.Follow && _followTarget != null ? _followTarget.Transform.World.Position : _destination);
            if (_mount == null && _wagon == null && bot.Brain.Glider.TryStep(character, deltaSeconds, glideGoal, out var glide))
            {
                _swimming = false;
                Send(character, BotGlider.ToMoveType(glide));
                _moving = !glide.Landed;
                _path = null;
                return;
            }

            if ((chase == null && Mode == BotMoveMode.None) || !CanMove(character, _mount, _wagon) || DateTime.UtcNow < _pausedUntil)
            {
                Halt(character);
                if (_wagon == null && CanMove(character, _mount, null))
                    Float(character, deltaSeconds, chase);
                return;
            }

            var position = character.Transform.World.Position;
            var stopRange = GotoStopRange;

            if (chase != null)
            {
                _destination = chase.Transform.World.Position;
                stopRange = _chaseRange;
                if (!_moving && MathUtil.CalculateDistance(position, _destination) <= stopRange + ChaseRestartMargin)
                {
                    if (!Float(character, deltaSeconds, chase))
                        Face(character, _destination);
                    return;
                }
            }
            else if (Mode == BotMoveMode.Follow)
            {
                var target = _followTarget;
                if (target?.Connection == null || target.ObjId == 0 || target.Transform.InstanceId != character.Transform.InstanceId)
                {
                    // Target logged out or went into another world instance
                    _followTarget = null;
                    Mode = BotMoveMode.None;
                    Halt(character);
                    return;
                }

                _destination = target.Transform.World.Position;
                var targetDistance = MathUtil.CalculateDistance(position, _destination);
                if (targetDistance > Config.FollowTeleportDistance)
                {
                    // Too far to catch up on foot, the target most likely teleported
                    _moving = false;
                    _path = null;
                    BotManager.Instance.Summon(bot, target, out _);
                    return;
                }

                stopRange = Config.FollowDistance;
                if (_followRight != 0f || _followBack != 0f)
                {
                    // Which way the leader faces is taken from the way it last walked
                    var moved = _destination - _followSeenAt;
                    var movedLength = MathF.Sqrt(moved.X * moved.X + moved.Y * moved.Y);
                    if (movedLength > 50f)
                    {
                        _followSeenAt = _destination;
                    }
                    else if (movedLength > 0.5f)
                    {
                        _followDirX = moved.X / movedLength;
                        _followDirY = moved.Y / movedLength;
                        _followSeenAt = _destination;
                    }

                    _destination = new JVector(
                        _destination.X - _followDirX * _followBack + _followDirY * _followRight,
                        _destination.Y - _followDirY * _followBack - _followDirX * _followRight,
                        _destination.Z);
                    stopRange = SlotStopRange;
                    targetDistance = MathUtil.CalculateDistance(position, _destination);
                }

                if (!_moving && targetDistance <= stopRange + FollowRestartMargin)
                {
                    Float(character, deltaSeconds, null);
                    return;
                }
            }

            var distance = MathUtil.CalculateDistance(position, _destination);
            var speed = _wagon != null ? Config.PackCartSpeed
                : _mount != null ? Config.MountSpeed * _mount.MoveSpeedMul
                : (_swimming ? Config.SwimSpeed : Config.RunSpeed) * character.MoveSpeedMul;
            var maxStep = speed * MathF.Min(deltaSeconds, coarse ? MaxCoarseSeconds : MaxTickSeconds);

            // Far goals are walked along a route, waypoint by waypoint. Reaching a waypoint is not arriving.
            var onGivenWay = IsOnGivenWay;
            var waypoint = onGivenWay ? NextOnGivenWay(position) : NextWaypoint(character, position, distance);
            var viaWaypoint = waypoint.HasValue;
            var stepGoal = waypoint ?? _destination;
            var stepDistance = viaWaypoint ? MathUtil.CalculateDistance(position, stepGoal) : distance;
            var step = BotSteering.Step(position, stepGoal, maxStep, viaWaypoint ? 0f : stopRange);

            if (step.Travelled > 0f && !InsideWorld(character, step.X, step.Y))
            {
                // Past the edge of the map there is no ground to stand on, whatever sent the bot there
                Interlocked.Increment(ref s_edgeStops);
                _path = null;
                _chaseTarget = null;
                _followTarget = null;
                Mode = BotMoveMode.None;
                Halt(character);
                return;
            }

            if (step.Travelled > 0f)
            {
                var floor = WorldManager.Instance.GetHeight(character.Transform.ZoneId, step.X, step.Y, position.Z);
                var swimZ = onGivenWay ? null : SwimHeightAt(character, step.X, step.Y, floor, position.Z);
                if (swimZ.HasValue && _wagon != null && BotSteering.Fords(swimZ.Value, floor, SwimSubmerge, bot.Brain.PackRunner.HasLoad, Config.PackCartFordDepth))
                    swimZ = null;
                if (swimZ.HasValue && (_mount != null || _wagon != null))
                {
                    // A mount is left at the shore, the bot goes on swimming on the next tick
                    Halt(character);
                    bot.Brain.LeaveMountAtShore(character);
                    _mount = null;
                    _wagon = null;
                    return;
                }

                if (swimZ.HasValue && !_swimming)
                    Interlocked.Increment(ref s_swims);
                _swimming = swimZ.HasValue;

                float z;
                if (swimZ.HasValue)
                {
                    // Only the last stretch to a goal under water is dived, the way there is swum at the top
                    float? diveFor = chase != null ? _destination.Z
                        : !viaWaypoint && distance <= DiveRange && _destination.Z > 0f ? _destination.Z : null;
                    var wanted = BotSteering.SwimDepth(swimZ.Value, floor, diveFor, NeedsAir(character));
                    z = BotSteering.Approach(position.Z, wanted, maxStep);
                }
                else
                {
                    z = BotSteering.ResolveHeight(position.Z, stepGoal.Z, onGivenWay ? 0f : floor, step.Travelled, stepDistance);
                }

                if (_wagon != null)
                    Drive(step.X, step.Y, z, _moving ? BotCartRules.TurnTowards(_wagonHeading, step.HeadingDeg, WagonTurn * deltaSeconds) : step.HeadingDeg, speed);
                else
                    SendMove(character, step.X, step.Y, z, step.HeadingDeg, speed);
                _moving = true;
                if (chase == null && !character.IsInBattle && !onGivenWay)
                    WatchTurns(character, position, step.HeadingDeg, viaWaypoint);
            }

            if (viaWaypoint || !step.Arrived)
                return;

            if (chase == null && Mode == BotMoveMode.Goto)
                Mode = BotMoveMode.None;
            Halt(character);
            if (chase != null)
                Face(character, _destination);
        }
    }

    /// <summary>
    /// Notices a bot that keeps turning around on one patch of ground, reports who sent it where and has it walk straight
    /// </summary>
    private void WatchTurns(Character character, JVector position, float heading, bool viaWaypoint)
    {
        var turned = _hasHeading && BotSteering.HeadingDifference(heading, _lastHeading) > TurnAngle;
        _hasHeading = true;
        _lastHeading = heading;
        if (!turned)
            return;

        var now = DateTime.UtcNow;
        if (now - _turnsSince > s_ditherWindow || MathUtil.CalculateDistance(position, _turnsAt) > DitherPatch)
        {
            _turns = 0;
            _turnsSince = now;
            _turnsAt = position;
        }

        if (++_turns < TurnsForDither)
            return;

        _turns = 0;
        _turnsSince = now;

        // The first few are worth a line in the log, after that the count in the bot list is enough
        if (Interlocked.Increment(ref s_dithers) <= 40)
        {
            var orders = string.Join("; ", _orders
                .Where(order => order.By != null && now - order.At < TimeSpan.FromSeconds(60))
                .OrderBy(order => order.At)
                .Select(order => $"{(now - order.At).TotalSeconds:0}s ago {order.By} to {order.To.X:0},{order.To.Y:0}"));
            Logger.Warn($"Bot {bot.Name} turns back and forth at {position.X:0},{position.Y:0},{position.Z:0} in zone {character.Transform.ZoneId} "
                + $"while {bot.Brain.Activity}, mode {Mode}, going to {_destination.X:0},{_destination.Y:0}, "
                + $"{(viaWaypoint ? $"on a route with {_path?.Count ?? 0} points left" : "walking straight")}, "
                + $"swimming {_swimming}, sent by: {(orders.Length > 0 ? orders : "nothing in the last minute")}");
        }

        _path = null;
        _pathRetryAt = now + s_ditherStraight;
    }

    private JVector? NextOnGivenWay(JVector position)
    {
        while (_path.TryPeek(out var next))
        {
            if (MathUtil.CalculateDistance(position, next) >= WaypointReachedRange)
                return next;
            _path.Dequeue();
        }

        return null;
    }

    /// <summary>
    /// The next point of the route to the current destination, searching a new route when the old one no longer fits
    /// </summary>
    /// <returns>Null when the bot should walk straight at the destination</returns>
    private JVector? NextWaypoint(Character character, JVector position, float distance)
    {
        if (!Config.UsePathfinding || distance <= Config.PathMinDistance)
        {
            _path = null;
            return null;
        }

        while (_path is { Count: > 0 } && MathUtil.CalculateDistance(position, _path.Peek()) < WaypointReachedRange)
            _path.Dequeue();

        var now = DateTime.UtcNow;
        var goalMoved = _path != null && MathUtil.CalculateDistance(_pathGoal, _destination) > PathGoalDrift;
        var legDone = _path is { Count: 0 } && _pathIsLeg;

        // Never more than one search per refresh time for the same walk. A leg whose route is used up at once
        // (the bot already stands on the nearest walkable spot) would otherwise be searched again every tick.
        var wantSearch = _path == null
            ? now >= _pathRetryAt
            : (legDone || goalMoved) && now - _pathSearchedAt > s_pathRefresh;

        if (wantSearch && BotPathfinder.TryTakeBudget(Config.PathSearchesPerTick))
        {
            // A search gets slow fast with distance, so a long way is searched one leg at a time.
            // The end of a leg is only a point in the right direction, the route ends on the walkable spot nearest to it.
            var leg = MathF.Max(Config.PathLegLength, Config.PathMinDistance);
            _pathIsLeg = distance > leg * 1.25f;
            var searchGoal = _destination;
            if (_pathIsLeg)
            {
                var part = leg / distance;
                searchGoal = new JVector(
                    position.X + (_destination.X - position.X) * part,
                    position.Y + (_destination.Y - position.Y) * part,
                    position.Z + (_destination.Z - position.Z) * part);
            }

            _path = BotPathfinder.Find(character, searchGoal, !_pathIsLeg);

            // Where the navigation data ends, the walkable spot nearest to the end of a leg lies behind the bot.
            // Following such a leg and then walking on would take the bot back and forth over the same few meters.
            if (_pathIsLeg && _path != null && !BotSteering.LegMakesProgress(position, _destination, _path, LegMinGain))
            {
                BotPathfinder.Backtracks++;
                _path = null;
            }

            _pathGoal = _destination;
            _pathSearchedAt = now;
            if (_path == null)
                _pathRetryAt = now + s_pathRetry;
        }

        if (_path == null)
            return null;

        while (_path.Count > 0 && MathUtil.CalculateDistance(position, _path.Peek()) < WaypointReachedRange)
            _path.Dequeue();

        // A waypoint this far off means the bot was moved by something else, the route no longer applies
        if (_path.Count > 0 && MathUtil.CalculateDistance(position, _path.Peek()) > StaleWaypointRange)
        {
            _path = null;
            return null;
        }

        return _path.Count > 0 ? _path.Peek() : null;
    }

    /// <summary>
    /// The height of the water surface over a place, null where there is no water
    /// </summary>
    /// <param name="floorZ">Height of the ground there, 0 when unknown</param>
    /// <param name="fallbackZ">Height to look at where the ground is unknown</param>
    internal static float? WaterSurface(Character character, float x, float y, float floorZ, float fallbackZ)
    {
        return character.ParentWorld is { } world ? WaterSurface(world, x, y, floorZ, fallbackZ) : null;
    }

    internal static float? WaterSurface(WorldInstance world, float x, float y, float floorZ, float fallbackZ)
    {
        var probe = new JVector(x, y, floorZ != 0f ? floorZ + 0.3f : fallbackZ);
        if (!world.IsWater(probe))
            return null;

        return world.Water?.GetWaterSurface(probe, out _) ?? world.Template.OceanLevel;
    }

    private static float? SwimHeightAt(Character character, float x, float y, float floorZ, float currentZ)
    {
        if (!Config.Swim)
            return null;

        return BotSteering.SwimHeight(floorZ, WaterSurface(character, x, y, floorZ, currentZ), Config.SwimMinDepth, SwimSubmerge);
    }

    /// <summary>
    /// Whether the bot has to stay at the top of the water for now
    /// </summary>
    private bool NeedsAir(Character character)
    {
        var now = DateTime.UtcNow;
        if (now < _airUntil)
            return true;
        if (!BotSteering.NeedsAir(character.IsUnderWater, character.Breath, character.LungCapacity, Config.SwimSurfaceBreathPercent))
            return false;

        _airUntil = now + s_airTime;
        Interlocked.Increment(ref s_airTrips);
        return true;
    }

    /// <summary>
    /// Brings a bot that stands still in deep water up to where it can breathe, or down to what it fights
    /// </summary>
    /// <returns>True when the bot was moved</returns>
    private bool Float(Character character, float deltaSeconds, Unit chase)
    {
        if (!Config.Swim || _mount != null || character.IsDead || character.DisabledSetPosition || character.Transform.Parent != null)
            return false;

        var now = DateTime.UtcNow;
        if (!_swimming && now < _nextFloatCheck)
            return false;
        _nextFloatCheck = now + s_floatCheck;

        var position = character.Transform.World.Position;
        var floor = WorldManager.Instance.GetHeight(character.Transform.ZoneId, position.X, position.Y, position.Z);
        var swimZ = SwimHeightAt(character, position.X, position.Y, floor, position.Z);
        if (swimZ.HasValue && !_swimming)
            Interlocked.Increment(ref s_swims);
        _swimming = swimZ.HasValue;
        if (!swimZ.HasValue)
            return false;

        var wanted = BotSteering.SwimDepth(swimZ.Value, floor, chase?.Transform.World.Position.Z, NeedsAir(character));
        if (MathF.Abs(wanted - position.Z) < 0.3f)
            return false;

        var z = BotSteering.Approach(position.Z, wanted, Config.SwimSpeed * MathF.Min(deltaSeconds, MaxTickSeconds));
        var moveType = CreateMoveType(character, position.X, position.Y, z);
        moveType.RotationZ = character.Transform.Local.ToRollPitchYawSBytesMovement().Item3;
        moveType.Flags = (z == wanted ? MoveTypeFlags.Stopping : MoveTypeFlags.Moving) | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);
        Send(character, moveType);
        return true;
    }

    private static int s_edgeStops;

    /// <summary>
    /// How often a bot was stopped at the edge of the map, for /bot info
    /// </summary>
    public static int EdgeStops => s_edgeStops;

    private static int s_rescues;
    private static int s_lost;

    /// <summary>
    /// How often a bot found outside the map was put back on it, for /bot info
    /// </summary>
    public static int Rescues => s_rescues;

    /// <summary>Bots and wagons the world had lost, for the status line</summary>
    public static int Lost => s_lost;

    /// <summary>
    /// Counts a bot that was put back on the map
    /// </summary>
    internal static void CountRescue()
    {
        Interlocked.Increment(ref s_rescues);
    }

    /// <summary>
    /// Counts a move that was refused because it led off the map
    /// </summary>
    internal static void CountEdgeStop()
    {
        Interlocked.Increment(ref s_edgeStops);
    }

    /// <summary>
    /// Whether a place lies on the map of the world the character is in
    /// </summary>
    internal static bool InsideWorld(Character character, float x, float y)
    {
        var template = character.ParentWorld?.Template;
        if (template == null)
            return true;

        return x >= 0f && y >= 0f
            && template.ValidRegion((int)(x / WorldManager.REGION_SIZE), (int)(y / WorldManager.REGION_SIZE));
    }

    /// <summary>
    /// Whether the world still knows a unit, only then the game accepts steps for it
    /// </summary>
    private static bool IsInWorld(Character character, BaseUnit unit)
    {
        return character.ParentWorld == null || character.ParentWorld.GetBaseUnit(unit.ObjId) == unit;
    }

    /// <summary>
    /// Mirrors the conditions that stop an NPC from walking, see Npc.MoveTowards
    /// </summary>
    private bool CanMove(Character character, Units.Mate mount, Slave wagon)
    {
        if (character.IsDead || character.DisabledSetPosition)
            return false;
        if (character.IsRiding && mount == null)
            return false;

        // Walking would interrupt a cast for a real player, so the bot waits for it
        if (bot.Brain.IsCasting(character, DateTime.UtcNow))
            return false;

        // Standing on a ship, an elevator or someone else's mount: positions are relative there, left for a later phase
        if (character.Transform.Parent != null && mount == null && wagon == null)
            return false;

        if (character.DisplacedUntil.HasValue && character.DisplacedUntil.Value > DateTime.UtcNow)
            return false;

        if (character.Buffs.HasEffectsMatchingCondition(e =>
                e.Template.Stun
                || e.Template.Sleep
                || e.Template.Root
                || e.Template.Knockdown
                || e.Template.Fastened))
            return false;

        // Roots and snares, but not plain slows. Same test as Npc.MoveTowards.
        return !character.Buffs.CheckBuffsExcludingTags(
                   SkillManager.Instance.GetBuffsByTagId((uint)SkillConstants.Shackle),
                   [(uint)SkillConstants.DecreaseMoveSpeed])
               && !character.Buffs.CheckBuffs(SkillManager.Instance.GetBuffsByTagId((uint)SkillConstants.Snare));
    }

    /// <summary>
    /// Tells nearby players the bot stopped, once
    /// </summary>
    private void Halt(Character character)
    {
        if (!_moving)
            return;

        _moving = false;
        if (_wagon != null)
        {
            var at = _wagon.Transform.World.Position;
            Drive(at.X, at.Y, at.Z, _wagonHeading, 0f);
            return;
        }

        if (character.DisabledSetPosition || (character.Transform.Parent != null && _mount == null))
            return;

        var position = character.Transform.World.Position;
        var moveType = CreateMoveType(character, position.X, position.Y, position.Z);
        moveType.RotationZ = character.Transform.Local.ToRollPitchYawSBytesMovement().Item3;
        moveType.Flags = MoveTypeFlags.Stopping | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);
        Send(character, moveType);
    }

    /// <summary>
    /// Turns a standing bot towards a point, when it is not already looking that way
    /// </summary>
    private void Face(Character character, JVector point)
    {
        if (character.DisabledSetPosition || (character.Transform.Parent != null && _mount == null))
            return;

        var position = character.Transform.World.Position;
        if (MathUtil.CalculateDistance(position, point) < 0.05f)
            return;

        var heading = (float)MathUtil.CalculateAngleFrom(position, point);
        var wanted = MathUtil.ConvertDegreeToSByteDirection(BotSteering.HeadingToYawDeg(heading));
        var current = character.Transform.Local.ToRollPitchYawSBytesMovement().Item3;
        if (BotSteering.DirectionDifference(wanted, current) <= FaceTolerance)
            return;

        var moveType = CreateMoveType(character, position.X, position.Y, position.Z);
        moveType.RotationZ = wanted;
        moveType.Flags = MoveTypeFlags.Stopping | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);
        Send(character, moveType);
    }

    private void SendMove(Character character, float x, float y, float z, float headingDeg, float speed)
    {
        var headingRad = headingDeg * MathF.PI / 180f;
        var moveType = CreateMoveType(character, x, y, z);

        // Velocity is in millimeters per second, which matches the 4000 the NPCs send for their run
        var velocity = MathF.Min(speed * 1000f, short.MaxValue);
        moveType.VelX = (short)(MathF.Cos(headingRad) * velocity);
        moveType.VelY = (short)(MathF.Sin(headingRad) * velocity);
        moveType.RotationZ = MathUtil.ConvertDegreeToSByteDirection(BotSteering.HeadingToYawDeg(headingDeg));
        moveType.DeltaMovement[1] = 127; // full forward input
        moveType.Flags = MoveTypeFlags.Moving | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);
        Send(character, moveType);
    }

    /// <summary>
    /// Moves the wagon the bot drives, which carries it along
    /// </summary>
    private void Drive(float x, float y, float z, float headingDeg, float speed)
    {
        _wagonHeading = headingDeg;
        var objId = _wagon.ObjId;
        var moveType = BotCart.CreateMoveType(x, y, z, headingDeg, speed);
        bot.Send<CSMoveUnitPacket>(stream =>
        {
            stream.WriteBc(objId);
            stream.Write((byte)MoveTypeEnum.Vehicle);
            stream.Write(moveType);
        });
    }

    /// <summary>
    /// Runs something while the bot takes no step
    /// </summary>
    internal void Exclusively(Action action)
    {
        lock (_lock)
            action();
    }

    internal static UnitMoveType CreateMoveType(Character character, float x, float y, float z)
    {
        var moveType = (UnitMoveType)MoveType.GetType(MoveTypeEnum.Unit);
        moveType.X = x;
        moveType.Y = y;
        moveType.Z = z;
        moveType.DeltaMovement = new sbyte[3];
        moveType.ActorFlags = (byte)MoveTypeActorFlags.StandingOnSolid;
        moveType.Stance = character.IsInBattle ? GameStanceType.Combat : GameStanceType.Relaxed;
        moveType.Alertness = character.IsInBattle ? MoveTypeAlertness.Combat : MoveTypeAlertness.Idle;
        moveType.Time = (uint)(DateTime.UtcNow - DateTime.UtcNow.Date).TotalMilliseconds;
        return moveType;
    }

    private void Send(Character character, UnitMoveType moveType)
    {
        if (_swimming && _mount == null)
        {
            moveType.Stance = GameStanceType.Swim;
            moveType.ActorFlags = (byte)MoveTypeActorFlags.None;
        }

        // Same body a client writes: who moves, which movement layout, then the movement itself
        var movedObjId = _mount?.ObjId ?? character.ObjId;
        bot.Send<CSMoveUnitPacket>(stream =>
        {
            stream.WriteBc(movedObjId);
            stream.Write((byte)MoveTypeEnum.Unit);
            stream.Write(moveType);
        });
    }
}
