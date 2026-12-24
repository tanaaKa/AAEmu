using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>A place where a carriage or an airship waits for passengers</summary>
/// <param name="Part">The part of the route that begins there</param>
/// <param name="Position">Where the transport stands</param>
/// <param name="Angle">The direction it came in, in radians, 0 is east</param>
/// <param name="Arrives">When in its round it comes, in seconds</param>
/// <param name="Leaves">When in its round it goes on, in seconds</param>
public readonly record struct BotTransferStop(int Part, JVector Position, float Angle, float Arrives, float Leaves);

/// <summary>
/// The timetable of a transport that drives the same round again and again, worked out from its route.
/// Its clock starts when the transport reaches the first point of the first part.
/// </summary>
public sealed class BotTransferSchedule
{
    /// <summary>A last step shorter than this says nothing about the direction, in meters</summary>
    private const float MinStep = 1.6f;

    private readonly float[][] _arrivals;
    private readonly float _speed;

    public IReadOnlyList<BotTransferStop> Stops { get; }

    /// <summary>How long one round takes with all its waits</summary>
    public float RoundSeconds { get; }

    /// <param name="parts">The parts of the route in the order they are driven, the first one has at least one point</param>
    /// <param name="waits">How long the transport stands before each part, in seconds</param>
    /// <param name="speed">How fast it drives, in meters per second</param>
    /// <param name="pointSeconds">Time lost at every point of the route, in seconds</param>
    /// <param name="waitsAtTheEnd">Whether it stands where the last part ends before it begins again, and not at the first point</param>
    public BotTransferSchedule(IReadOnlyList<IReadOnlyList<JVector>> parts, IReadOnlyList<float> waits, float speed, float pointSeconds, bool waitsAtTheEnd = false)
    {
        _speed = MathF.Max(0.1f, speed);
        _arrivals = parts.Select(part => new float[part.Count]).ToArray();

        // Every part is waited for where the part before it ended, only the first one mostly at its own first point
        var way = new List<JVector> { parts[0][0] };
        var clock = waitsAtTheEnd ? 0f : MathF.Max(0f, waits[0]);
        var stops = new List<BotTransferStop>();
        for (var part = 0; part < parts.Count; part++)
        {
            if (part > 0 && waits[part] > 0f)
            {
                stops.Add(new BotTransferStop(part, way[^1], LastDirection(way), clock, clock + waits[part]));
                clock += waits[part];
            }

            for (var point = part == 0 ? 1 : 0; point < parts[part].Count; point++)
                _arrivals[part][point] = Drive(parts[part][point]);
        }

        if (waitsAtTheEnd && waits[0] > 0f)
        {
            stops.Add(new BotTransferStop(0, way[^1], LastDirection(way), clock, clock + waits[0]));
            clock += waits[0];
        }

        RoundSeconds = Drive(parts[0][0]);
        if (!waitsAtTheEnd && waits[0] > 0f)
            stops.Insert(0, new BotTransferStop(0, parts[0][0], LastDirection(way), 0f, waits[0]));
        Stops = stops;

        float Drive(JVector to)
        {
            clock += (to - way[^1]).Length() / _speed + pointSeconds;
            way.Add(to);
            return clock;
        }
    }

    private static float LastDirection(List<JVector> way)
    {
        for (var i = way.Count - 2; i >= 0; i--)
        {
            var step = way[^1] - way[i];
            if (step.X * step.X + step.Y * step.Y > MinStep * MinStep)
                return MathF.Atan2(step.Y, step.X);
        }

        return 0f;
    }

    /// <summary>
    /// Where in its round a transport is
    /// </summary>
    /// <param name="part">The part it is on</param>
    /// <param name="point">The point it drives to</param>
    /// <param name="distance">How far that point still is, in meters</param>
    /// <param name="waitLeft">How long it still stands before it drives there, in seconds</param>
    public float MomentOf(int part, int point, float distance, float waitLeft)
    {
        if (part < 0 || part >= _arrivals.Length || point < 0 || point >= _arrivals[part].Length)
            return 0f;

        var arrival = part == 0 && point == 0 ? RoundSeconds : _arrivals[part][point];
        return Wrap(arrival - distance / _speed - waitLeft);
    }

    /// <summary>
    /// How long it is from now until the transport leaves a stop, for a passenger who needs a while to get there
    /// </summary>
    /// <param name="moment">Where in its round the transport is now</param>
    /// <param name="stop">Index of the stop</param>
    /// <param name="ready">When the passenger is there, in seconds from now</param>
    public float SecondsToDeparture(float moment, int stop, float ready)
    {
        return ready + Wrap(Stops[stop].Leaves - moment - ready);
    }

    /// <summary>
    /// How long a ride takes from the moment the transport leaves one stop until it comes to another
    /// </summary>
    public float RideSeconds(int from, int to)
    {
        return from == to ? RoundSeconds - (Stops[from].Leaves - Stops[from].Arrives) : Wrap(Stops[to].Arrives - Stops[from].Leaves);
    }

    private float Wrap(float seconds)
    {
        if (RoundSeconds <= 0f)
            return 0f;

        seconds %= RoundSeconds;
        return seconds < 0f ? seconds + RoundSeconds : seconds;
    }
}

/// <summary>
/// The measures of the transports bots ride on, taken from the models of the client
/// </summary>
public static class BotTransferRules
{
    /// <summary>What a transport drives on the ticks of the server, in meters per second</summary>
    public const float Speed = 10f;

    /// <summary>One tick is lost at every point of the route, in seconds</summary>
    public const float PointSeconds = 0.1f;

    /// <summary>A transport that stands this close to its stop has arrived there, in meters</summary>
    public const float StopRange = 4f;

    /// <summary>How far behind its motor the cabin of a carriage is, in meters</summary>
    private const float CabinBehind = 9.24f;

    /// <summary>A passenger who stands here reaches both benches of a carriage, in meters in front of the middle of the cabin</summary>
    private const float DoorAhead = 2.6f;

    /// <summary>And in meters to its left</summary>
    private const float DoorLeft = 3.4f;

    /// <summary>The gangways of an airship are this far behind its middle, in meters</summary>
    private const float GangwayBehind = 1.5f;

    /// <summary>Where a gangway leads along, from the outside to the deck: how far from the middle of the ship and how high</summary>
    private static readonly (float Side, float Height)[] s_gangway =
    [
        (23.2f, -13.5f), (22f, -13.93f), (21f, -14.24f), (20f, -14.54f), (18f, -14.84f), (15f, -15.05f), (12f, -15.05f),
        (11f, -14.98f), (10f, -14.77f), (9f, -14.93f), (8f, -15.4f), (7f, -15.9f), (6f, -16f)
    ];

    /// <summary>
    /// Turns a place on a transport into one in the world
    /// </summary>
    /// <param name="origin">Where the transport is</param>
    /// <param name="yaw">How far it is turned, in radians, 0 when its front points north</param>
    /// <param name="local">Meters to its right, to its front and up</param>
    public static JVector ToWorld(JVector origin, float yaw, JVector local)
    {
        var (sin, cos) = MathF.SinCos(yaw);
        return new JVector(origin.X + local.X * cos - local.Y * sin, origin.Y + local.X * sin + local.Y * cos, origin.Z + local.Z);
    }

    /// <summary>
    /// Turns a place in the world into one on a transport
    /// </summary>
    public static JVector ToLocal(JVector origin, float yaw, JVector world)
    {
        var (sin, cos) = MathF.SinCos(yaw);
        var (x, y) = (world.X - origin.X, world.Y - origin.Y);
        return new JVector(x * cos + y * sin, y * cos - x * sin, world.Z - origin.Z);
    }

    /// <summary>
    /// How far a transport is turned when it drives in a direction
    /// </summary>
    /// <param name="angle">The direction in radians, 0 is east</param>
    public static float YawOf(float angle)
    {
        return angle - MathF.PI / 2f;
    }

    /// <summary>
    /// Where to stand to get into a carriage
    /// </summary>
    /// <param name="motor">Where its motor is</param>
    /// <param name="angle">The direction it came in, in radians, 0 is east</param>
    public static JVector CarriageDoor(JVector motor, float angle)
    {
        return ToWorld(motor, YawOf(angle), new JVector(-DoorLeft, DoorAhead - CabinBehind, 0f));
    }

    /// <summary>
    /// The way over a gangway of an airship onto its deck, in the ship's own measures
    /// </summary>
    /// <param name="side">1 for the gangway to the right, -1 for the one to the left</param>
    /// <param name="place">Where on the deck it ends</param>
    public static List<JVector> Gangway(int side, JVector place)
    {
        var way = s_gangway.Select(board => new JVector(board.Side * side, -GangwayBehind, board.Height)).ToList();
        way.Add(place);
        return way;
    }

    /// <summary>
    /// A place on the deck of an airship where nothing is in the way, in the ship's own measures
    /// </summary>
    /// <param name="side">The side of the deck it is on</param>
    /// <param name="across">0 to 1, from the inside to the railing</param>
    /// <param name="along">0 to 1, from the back to the front</param>
    public static JVector DeckPlace(int side, float across, float along)
    {
        return new JVector(side * (3.8f + 2.3f * across), -5.8f + 7.6f * along, -16f);
    }

    /// <summary>
    /// How well a walkable place suits as the end of a gangway, the smallest number is the best
    /// </summary>
    /// <param name="side">The side of the ship</param>
    /// <param name="local">The place in the ship's own measures</param>
    /// <returns>Null when it does not suit at all</returns>
    public static float? DockScore(int side, JVector local)
    {
        var (outwards, along) = (local.X * side, MathF.Abs(local.Y + GangwayBehind));
        if (outwards is < 28f or > 36f || along > 3f || local.Z is < -19f or > -14f)
            return null;

        return outwards + along;
    }

    /// <summary>
    /// The length of a way in the air, up and down included
    /// </summary>
    public static float WayLength(IReadOnlyList<JVector> way)
    {
        var length = 0f;
        for (var i = 1; i < way.Count; i++)
            length += (way[i] - way[i - 1]).Length();
        return length;
    }

    /// <summary>
    /// Whether somebody on foot can walk a way, which leaves out those that jump up a wall
    /// </summary>
    public static bool IsWalkable(IReadOnlyList<JVector> way)
    {
        for (var i = 1; i < way.Count; i++)
        {
            if (MathF.Abs(way[i].Z - way[i - 1].Z) > 1.5f + 1.2f * BotTravelRules.Distance(way[i], way[i - 1]))
                return false;
        }

        return true;
    }

    /// <summary>
    /// A way over points that stand close to each other, for towers whose files leave out some of the links between them
    /// </summary>
    /// <param name="places">The points</param>
    /// <param name="from">The one it begins at</param>
    /// <param name="isEnd">Whether it may end at a point</param>
    /// <returns>Null when there is none</returns>
    public static List<JVector> WayOver(IReadOnlyList<JVector> places, JVector from, Func<JVector, bool> isEnd)
    {
        const float MaxGap = 3.2f;

        var costs = new Dictionary<int, float>();
        var before = new Dictionary<int, int>();
        var queue = new PriorityQueue<int, float>();
        var done = new HashSet<int>();
        for (var i = 0; i < places.Count; i++)
        {
            if ((places[i] - from).LengthSquared() > 0.01f)
                continue;

            costs[i] = 0f;
            queue.Enqueue(i, 0f);
        }

        while (queue.TryDequeue(out var current, out var cost))
        {
            if (!done.Add(current))
                continue;

            if (isEnd(places[current]))
            {
                var way = new List<JVector> { places[current] };
                while (before.TryGetValue(current, out current))
                    way.Add(places[current]);
                way.Reverse();
                return way;
            }

            for (var next = 0; next < places.Count; next++)
            {
                var gap = (places[next] - places[current]).LengthSquared();
                if (gap > MaxGap * MaxGap || done.Contains(next)
                    || MathF.Abs(places[next].Z - places[current].Z) > 0.3f + 1.2f * BotTravelRules.Distance(places[next], places[current]))
                    continue;

                // Many short steps count for less than a long one, which keeps the way on the stairs
                if (costs.TryGetValue(next, out var known) && known <= cost + gap)
                    continue;

                costs[next] = cost + gap;
                before[next] = current;
                queue.Enqueue(next, cost + gap);
            }
        }

        return null;
    }

    /// <summary>
    /// Where a walker who stands somewhere along a way goes on
    /// </summary>
    /// <param name="way">The points of the way</param>
    /// <param name="position">Where the walker is</param>
    /// <param name="distance">How far the walker is from the way, in meters</param>
    /// <returns>Index of the next point to go to</returns>
    public static int NextOnWay(IReadOnlyList<JVector> way, JVector position, out float distance)
    {
        var next = 0;
        distance = (way[0] - position).Length();
        for (var i = 1; i < way.Count; i++)
        {
            var step = way[i] - way[i - 1];
            var length = step.LengthSquared();
            var part = length > 0.0001f ? Math.Clamp(JVector.Dot(position - way[i - 1], step) / length, 0f, 1f) : 1f;
            var off = (way[i - 1] + step * part - position).Length();
            if (off >= distance)
                continue;

            distance = off;
            next = i;
        }

        return next;
    }
}
