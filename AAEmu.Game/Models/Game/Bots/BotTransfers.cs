using System.Collections.Concurrent;

using AAEmu.Game.Models.Game.Gimmicks;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>A ride between two stops of one transport</summary>
/// <param name="Line">Template id of the transport</param>
/// <param name="From">Index of the stop where the passenger gets on</param>
/// <param name="To">Index of the stop where the passenger gets off</param>
public sealed record BotTravelRide(uint Line, int From, int To);

/// <summary>
/// The place where passengers wait for an airship, and the way up to it
/// </summary>
/// <param name="Platform">Where the gangway ends</param>
/// <param name="Side">1 when it is to the right of the airship, -1 when it is to the left</param>
/// <param name="Up">The way from the ground in front of the tower to the platform, or to the lift where there is one</param>
/// <param name="Lift">Null where stairs lead all the way up</param>
/// <param name="FromLift">The way from the lift to the platform, null without one</param>
public sealed record BotDock(JVector Platform, int Side, IReadOnlyList<JVector> Up, Gimmick Lift, IReadOnlyList<JVector> FromLift)
{
    /// <summary>The ground in front of the tower</summary>
    public JVector Ground => Up[0];

    /// <summary>How long it takes to get up there on foot, in seconds</summary>
    public float ClimbSeconds(float walkSpeed)
    {
        var walk = (BotTransferRules.WayLength(Up) + (FromLift == null ? 0f : BotTransferRules.WayLength(FromLift))) / MathF.Max(0.1f, walkSpeed);

        // On average half a round of the lift is waited for
        return Lift == null ? walk : walk + 2f * ((Lift.Spawner.TopZ - Lift.Spawner.BottomZ) / BotTransfers.LiftSpeed + Lift.Spawner.WaitTime);
    }
}

/// <summary>
/// A carriage or an airship that takes passengers
/// </summary>
public sealed class BotTransferLine(Transfer transport, BotTransferSchedule schedule, bool isAirship)
{
    private readonly ConcurrentDictionary<int, Lazy<Task<BotDock>>> _docks = new();

    public uint Id => transport.TemplateId;

    /// <summary>The airship, or the motor of the carriage</summary>
    public Transfer Transport => transport;

    public BotTransferSchedule Schedule => schedule;

    public bool IsAirship => isAirship;

    /// <summary>Where in its round the transport is</summary>
    public float Moment => schedule.MomentOf(transport.Steering, transport.MoveStepIndex,
        (transport.vTarget - transport.Transform.World.Position).Length(), transport.TimeLeft / 1000f);

    /// <summary>
    /// Where the transport is and how far it is turned
    /// </summary>
    public (JVector Origin, float Yaw) Frame => (transport.Transform.World.Position, BotTransferRules.YawOf((float)transport.Angle));

    /// <summary>
    /// Whether the transport stands at a stop
    /// </summary>
    public bool IsAt(int stop)
    {
        return transport.TimeLeft > 0 && (transport.Transform.World.Position - schedule.Stops[stop].Position).Length() < BotTransferRules.StopRange;
    }

    /// <summary>
    /// The dock of a stop. Looking for it loads navigation data, which is done on a thread of its own.
    /// </summary>
    /// <returns>The result is null for a stop where nobody can get on</returns>
    public Task<BotDock> FindDock(WorldInstance world, int stop)
    {
        return _docks.GetOrAdd(stop, index => new Lazy<Task<BotDock>>(() => Task.Run(() => BotTransfers.FindDock(world, this, index)))).Value;
    }

    /// <summary>
    /// Whether passengers can get on and off at a stop, as far as is known
    /// </summary>
    public bool IsUsable(int stop)
    {
        return !isAirship || KnownDock(stop, out var dock) == false || dock != null;
    }

    /// <summary>
    /// How long it takes to get from the ground to the transport, in seconds
    /// </summary>
    public float BoardSeconds(int stop, float walkSpeed)
    {
        if (!isAirship)
            return 10f;

        return KnownDock(stop, out var dock) && dock != null ? dock.ClimbSeconds(walkSpeed) + 15f : 90f;
    }

    private bool KnownDock(int stop, out BotDock dock)
    {
        dock = null;
        if (!_docks.TryGetValue(stop, out var search) || !search.IsValueCreated || !search.Value.IsCompletedSuccessfully)
            return false;

        dock = search.Value.Result;
        return true;
    }
}

/// <summary>
/// The carriages and airships of the main world as bots use them: when they leave, and where passengers get on
/// </summary>
public static class BotTransfers
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The model all airships with a deck for passengers share</summary>
    private const uint AirshipModelId = 657;

    /// <summary>How fast a lift goes, in meters per second</summary>
    public const float LiftSpeed = 4.5f;

    /// <summary>A lift this far from the platform may belong to its tower, in meters</summary>
    private const float LiftRange = 60f;

    /// <summary>Whoever waits for a lift stands at least this far from the middle of its shaft, in meters</summary>
    private const float LiftDoorMin = 2.5f;

    private const float LiftDoorMax = 9f;

    /// <summary>How far around a tower the ground is tried for a way up, in meters</summary>
    private static readonly float[] s_groundRings = [35f, 60f, 90f, 120f];

    private const int GroundDirections = 12;

    private static IReadOnlyDictionary<uint, BotTransferLine> s_lines = new Dictionary<uint, BotTransferLine>();
    private static int s_docks;
    private static int s_docksMissing;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_lines.Values.Count(line => line.IsAirship)} airships and {s_lines.Values.Count(line => !line.IsAirship)} carriages to ride on, "
        + $"{s_docks} docks looked up, {s_docksMissing} of them out of reach";

    /// <summary>
    /// A transport by the id of its template, null when it takes no passengers
    /// </summary>
    public static BotTransferLine Get(uint id)
    {
        return Volatile.Read(ref s_lines).GetValueOrDefault(id);
    }

    /// <summary>
    /// Reads the timetables of all transports of a world
    /// </summary>
    public static IReadOnlyCollection<BotTransferLine> Load(WorldInstance world)
    {
        var lines = new Dictionary<uint, BotTransferLine>();
        foreach (var transport in world.TransferManager?.GetTransfers() ?? [])
        {
            var template = transport.Template;
            var isAirship = transport.ModelId == AirshipModelId;
            if (template is not { Cyclic: true } || lines.ContainsKey(template.Id) || transport.Routes is not { Count: > 0 }
                || template.TransferAllPaths.Count < transport.Routes.Count || (!isAirship && transport.Bounded is not { AttachedDoodads.Count: > 0 }))
                continue;

            var parts = new List<IReadOnlyList<JVector>>();
            var waits = new List<float>();
            for (var part = 0; part < transport.Routes.Count && transport.Routes.TryGetValue(part, out var points); part++)
            {
                parts.Add(points.Select(point => new JVector(point.X, point.Y, point.Z)).ToList());

                // The order in which Transfer.NextPoint asks for the waits
                double[] order = part == 0
                    ? [transport.WaitTimeAtTheEnd, template.TransferAllPaths[0].WaitTimeStart, template.WaitTime]
                    : [template.TransferAllPaths[part - 1].WaitTimeEnd, template.TransferAllPaths[part].WaitTimeStart];
                waits.Add((float)order.FirstOrDefault(wait => wait > 0));
            }

            if (parts.Count != transport.Routes.Count || parts[0].Count == 0)
                continue;

            var schedule = new BotTransferSchedule(parts, waits, BotTransferRules.Speed, BotTransferRules.PointSeconds, transport.WaitTimeAtTheEnd > 0);
            if (schedule.Stops.Count >= 2)
                lines.Add(template.Id, new BotTransferLine(transport, schedule, isAirship));
        }

        Volatile.Write(ref s_lines, lines);
        return lines.Values;
    }

    /// <summary>
    /// When a transport leaves for a ride
    /// </summary>
    /// <param name="ride">The ride</param>
    /// <param name="seconds">When the passenger comes to the stop, in seconds from now</param>
    /// <param name="walkSpeed">How fast the passenger walks, in meters per second</param>
    /// <param name="maxWait">Longer than this it does not wait, in seconds</param>
    /// <returns>Seconds from now, infinite when the ride cannot be taken</returns>
    public static float Departure(BotTravelRide ride, float seconds, float walkSpeed, float maxWait)
    {
        if (Get(ride.Line) is not { } line || !line.IsUsable(ride.From) || !line.IsUsable(ride.To))
            return float.PositiveInfinity;

        var ready = seconds + line.BoardSeconds(ride.From, walkSpeed);
        var leaves = line.Schedule.SecondsToDeparture(line.Moment, ride.From, ready);
        return leaves - ready > maxWait ? float.PositiveInfinity : leaves;
    }

    /// <summary>
    /// Looks for the platform an airship stops at and for a way up to it, over stairs or with a lift
    /// </summary>
    /// <returns>Null when there is none</returns>
    internal static BotDock FindDock(WorldInstance world, BotTransferLine line, int index)
    {
        var stop = line.Schedule.Stops[index];
        BotDock dock = null;
        try
        {
            dock = FindDock(world, stop);
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot travel could not look up the dock of airship {line.Id} at {stop.Position.X:0}, {stop.Position.Y:0}");
        }

        Interlocked.Increment(ref s_docks);
        if (dock == null)
        {
            Interlocked.Increment(ref s_docksMissing);
            Logger.Info($"Bot travel found no way up to airship {line.Id} \"{line.Transport.Name}\" at {stop.Position.X:0}, {stop.Position.Y:0}, bots do not use that stop");
        }

        return dock;
    }

    private static BotDock FindDock(WorldInstance world, BotTransferStop stop)
    {
        var template = world.Template;
        var yaw = BotTransferRules.YawOf(stop.Angle);
        var places = WalkablePlaces(template, stop.Position, 62f);

        JVector? platform = null;
        var side = 0;
        var best = float.MaxValue;
        foreach (var place in places)
        {
            var local = BotTransferRules.ToLocal(stop.Position, yaw, place);
            var toSide = local.X > 0f ? 1 : -1;
            if (BotTransferRules.DockScore(toSide, local) is not { } score || score >= best)
                continue;

            best = score;
            platform = place;
            side = toSide;
        }

        if (platform is not { } end)
            return null;

        if (FindWayUp(template, end) is { } stairs)
            return new BotDock(end, side, stairs, null, null);

        var lift = world.GimmickManager?.GetActiveGimmicks()
            .Where(gimmick => gimmick.MovementHandler is GimmickMovementElevator && gimmick.Spawner != null
                && MathF.Abs(gimmick.Spawner.TopZ - end.Z) < 4f && BotTravelRules.Distance(gimmick.Transform.World.Position, end) < LiftRange)
            .MinBy(gimmick => BotTravelRules.Distance(gimmick.Transform.World.Position, end));
        if (lift == null)
            return null;

        var shaft = lift.Transform.World.Position;
        places = WalkablePlaces(template, shaft, LiftDoorMax);

        IReadOnlyList<JVector> fromLift = null;
        var doors = LiftDoors(places, shaft, lift.Spawner.TopZ);
        foreach (var door in doors)
        {
            var route = template.NavMesh.Find(door, end, true);
            List<JVector> way = [door, .. route.Points];
            if (route.Kind is not (NavRouteKind.Complete or NavRouteKind.Straight) || !BotTransferRules.IsWalkable(way) || !HasFloor(template, way))
                continue;

            fromLift = way;
            break;
        }

        if (fromLift == null && doors.Count > 0)
            fromLift = BotTransferRules.WayOver(WalkablePlaces(template, shaft, LiftRange), doors[0], place => (place - end).Length() < 0.1f);
        if (fromLift == null)
            return null;

        foreach (var door in LiftDoors(places, shaft, lift.Spawner.BottomZ))
        {
            if (FindWayUp(template, door) is { } up)
                return new BotDock(end, side, up, lift, fromLift);
        }

        return null;
    }

    /// <summary>
    /// A few places to wait at in front of a lift, the nearest first
    /// </summary>
    private static List<JVector> LiftDoors(List<JVector> places, JVector shaft, float height)
    {
        return places
            .Where(place => MathF.Abs(place.Z - height) < 2.5f && BotTravelRules.Distance(place, shaft) >= LiftDoorMin)
            .OrderBy(place => BotTravelRules.Distance(place, shaft))
            .Take(4)
            .ToList();
    }

    /// <summary>
    /// The shortest way from the ground around a tower to a place in it, starting on the ground
    /// </summary>
    /// <returns>Null when there is none</returns>
    private static List<JVector> FindWayUp(WorldTemplate template, JVector to)
    {
        foreach (var ring in s_groundRings)
        {
            List<JVector> best = null;
            var bestLength = float.MaxValue;
            for (var i = 0; i < GroundDirections; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * i / GroundDirections);
                var (x, y) = (to.X + cos * ring, to.Y + sin * ring);
                var ground = new JVector(x, y, template.GetHeight(x, y));
                if (ground.Z <= 0f)
                    continue;

                var route = template.NavMesh.Find(ground, to, true);
                if (route.Kind is not (NavRouteKind.Complete or NavRouteKind.Straight) || (route.Points[^1] - to).Length() > 2f)
                    continue;

                List<JVector> way = [ground, .. route.Points];
                var length = BotTransferRules.WayLength(way);
                if (length >= bestLength || !BotTransferRules.IsWalkable(way) || !HasFloor(template, way))
                    continue;

                best = way;
                bestLength = length;
            }

            if (best != null)
                return best;
        }

        // The stairs of some towers have gaps in the files
        var down = BotTransferRules.WayOver(WalkablePlaces(template, to, s_groundRings[^1]), to,
            place => MathF.Abs(place.Z - template.GetHeight(place.X, place.Y)) < 1f);
        down?.Reverse();
        return down;
    }

    /// <summary>
    /// Whether there is something to stand on under all of a way, some platforms seem to be on the ground beside them
    /// </summary>
    private static bool HasFloor(WorldTemplate template, List<JVector> way)
    {
        const float Step = 4f;
        const float GroundRange = 3f;
        const float PointRange = 4f;

        for (var i = 1; i < way.Count; i++)
        {
            var steps = (int)(BotTravelRules.Distance(way[i], way[i - 1]) / Step) + 1;
            for (var step = 1; step < steps; step++)
            {
                var place = way[i - 1] + (way[i] - way[i - 1]) * ((float)step / steps);
                if (MathF.Abs(template.GetHeight(place.X, place.Y) - place.Z) > GroundRange
                    && (SquareAt(template, place)?.NearestIndoor(place, PointRange) ?? -1) < 0)
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The points of the navigation data that belong to buildings, around a place
    /// </summary>
    private static List<JVector> WalkablePlaces(WorldTemplate template, JVector around, float range)
    {
        var places = new List<JVector>();
        var seen = new HashSet<NavBlock>();
        for (var east = -1; east <= 1; east++)
        {
            for (var north = -1; north <= 1; north++)
            {
                if (SquareAt(template, around + new JVector(east * range, north * range, 0f)) is not { } nav || !seen.Add(nav))
                    continue;

                for (var i = nav.GroundCount; i < nav.IndoorEnd; i++)
                {
                    if (BotTravelRules.Distance(nav.Nodes[i], around) <= range)
                        places.Add(nav.Nodes[i]);
                }
            }
        }

        return places;
    }

    /// <summary>
    /// The navigation data around a place, loaded when it is not there yet
    /// </summary>
    private static NavBlock SquareAt(WorldTemplate template, JVector place)
    {
        const float CellSize = 1024f;

        if (place.X < 0f || place.Y < 0f)
            return null;

        template.GetCell((int)(place.X / CellSize), (int)(place.Y / CellSize))?.VerifyCellLoaded();
        return template.PathBaiLoader.GetValueOrDefault(((uint)(place.X / NavBlock.Size), (uint)(place.Y / NavBlock.Size)))?.Nav;
    }
}
