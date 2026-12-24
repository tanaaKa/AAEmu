using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What a place on the travel map is good for. A place can be several things at once.</summary>
[Flags]
public enum BotTravelPurpose
{
    None = 0,
    QuestHub = 1,
    Merchant = 2,
    Auction = 4,
    Mail = 8,
    TransferStop = 16
}

/// <summary>How a bot gets from one end of a leg to the other</summary>
public enum BotTravelLegKind
{
    /// <summary>On foot</summary>
    Walk,

    /// <summary>On foot, and far enough that the bot's rider will call its mount</summary>
    Mount,

    /// <summary>Along the route of a carriage or an airship</summary>
    Transfer,

    /// <summary>The recall spell to the bot's return point</summary>
    Recall,

    /// <summary>A portal the bot opens to a return point and steps through</summary>
    Portal,

    /// <summary>Aboard a carriage or an airship</summary>
    Ride
}

/// <summary>One thing of interest: an NPC, a mailbox or a stop</summary>
/// <param name="Position">Where it stands</param>
/// <param name="Purpose">What it is</param>
/// <param name="Level">For a quest giver the level of one of its quests, otherwise 0</param>
/// <param name="TemplateId">NPC or doodad template</param>
/// <param name="FactionId">Faction of an NPC, 0 when it does not matter</param>
public readonly record struct BotTravelPoint(JVector Position, BotTravelPurpose Purpose, int Level = 0, uint TemplateId = 0, uint FactionId = 0);

/// <summary>A place on the travel map: the things of interest that stand close together</summary>
public sealed class BotTravelNode
{
    public int Id { get; init; }

    /// <summary>Where the first thing of this place stands, everything else is within the cluster radius of it</summary>
    public JVector Position { get; init; }

    public BotTravelPurpose Purposes { get; set; }

    /// <summary>Lowest quest level handed out here, 0 without quests</summary>
    public int MinLevel { get; set; }

    /// <summary>Highest quest level handed out here, 0 without quests</summary>
    public int MaxLevel { get; set; }

    public List<BotTravelPoint> Points { get; } = [];
}

/// <summary>A connection between two places other than plain walking</summary>
/// <param name="From">Id of the place it starts at</param>
/// <param name="To">Id of the place it ends at</param>
/// <param name="Kind">What kind of connection</param>
/// <param name="Seconds">How long it takes</param>
/// <param name="Via">Points on the way, without the two ends</param>
/// <param name="Ride">The transport to take, null for any other connection. What is waited for it comes on top of the seconds.</param>
public sealed record BotTravelLink(int From, int To, BotTravelLegKind Kind, float Seconds, IReadOnlyList<JVector> Via = null, BotTravelRide Ride = null);

/// <summary>One part of a planned trip</summary>
/// <param name="Kind">How this part is travelled</param>
/// <param name="From">Where it starts</param>
/// <param name="To">Where it ends</param>
/// <param name="Seconds">How long it should take</param>
/// <param name="ToNode">Id of the place it ends at, -1 when it ends somewhere else</param>
/// <param name="Via">Points on the way, without the two ends. Never null.</param>
/// <param name="Ride">The transport to take, null when none is taken</param>
public sealed record BotTravelLeg(BotTravelLegKind Kind, JVector From, JVector To, float Seconds, int ToNode, IReadOnlyList<JVector> Via, BotTravelRide Ride = null);

/// <summary>One ride of a transport between two of its stops</summary>
public sealed record BotTransferHop(JVector From, JVector To, float Length, IReadOnlyList<JVector> Via);

/// <summary>What a route search needs to know about the traveller</summary>
public readonly record struct BotTravelOptions
{
    /// <summary>Running speed in meters per second</summary>
    public float WalkSpeed { get; init; }

    /// <summary>Riding speed in meters per second</summary>
    public float MountSpeed { get; init; }

    /// <summary>Whether the traveller has a mount it may use</summary>
    public bool CanMount { get; init; }

    /// <summary>A walk at least this long is ridden, in meters</summary>
    public float MountMinDistance { get; init; }

    /// <summary>Time lost to calling a mount and getting on, in seconds</summary>
    public float MountOverheadSeconds { get; init; }

    /// <summary>Where the recall spell would take the traveller, null when it may not be used</summary>
    public JVector? RecallPoint { get; init; }

    /// <summary>What the recall spell costs: its cast time, in seconds</summary>
    public float RecallSeconds { get; init; }

    /// <summary>The places the traveller can open a portal to, null when it may not</summary>
    public IReadOnlyList<JVector> PortalPoints { get; init; }

    /// <summary>What a portal costs: its cast time and what the traveller counts for the stones it burns, in seconds</summary>
    public float PortalSeconds { get; init; }

    /// <summary>
    /// When a transport leaves for a ride, given when the traveller comes to its stop. Both count in seconds from
    /// the start of the trip, infinite is for a ride that cannot be taken. Null when the traveller takes no rides.
    /// </summary>
    public Func<BotTravelRide, float, float> RideDeparture { get; init; }

    /// <summary>What a second aboard or waiting counts for next to a second on the road, 0 for the same</summary>
    public float RideWeight { get; init; }
}

/// <summary>
/// The rules of bot travel that need no game objects: grouping things into places, timing a walk, and reading
/// the stops out of a transport's route.
/// </summary>
public static class BotTravelRules
{
    /// <summary>
    /// Distance on the ground between two points, height is ignored
    /// </summary>
    public static float Distance(JVector a, JVector b)
    {
        var x = a.X - b.X;
        var y = a.Y - b.Y;
        return MathF.Sqrt(x * x + y * y);
    }

    /// <summary>
    /// How long a walk takes and whether it is long enough to ride
    /// </summary>
    public static float MoveSeconds(float distance, BotTravelOptions options, out BotTravelLegKind kind)
    {
        distance = MathF.Max(0f, distance);
        if (options.CanMount && options.MountSpeed > 0f && distance >= options.MountMinDistance)
        {
            kind = BotTravelLegKind.Mount;
            return distance / options.MountSpeed + MathF.Max(0f, options.MountOverheadSeconds);
        }

        kind = BotTravelLegKind.Walk;
        return distance / MathF.Max(0.1f, options.WalkSpeed);
    }

    /// <summary>
    /// Whether the quests of a hub suit a character: none is above its level and the highest is not too far below
    /// </summary>
    /// <param name="minLevel">Lowest quest level of the hub</param>
    /// <param name="maxLevel">Highest quest level of the hub</param>
    /// <param name="level">Level of the character</param>
    /// <param name="maxLevelsBelow">How far below its level a quest may be for the character to still want it</param>
    public static bool HubFitsLevel(int minLevel, int maxLevel, int level, int maxLevelsBelow)
    {
        if (level <= 0)
            return true;

        return minLevel <= level && maxLevel + Math.Max(0, maxLevelsBelow) >= level;
    }

    /// <summary>
    /// Groups things of interest into places. A thing joins the first place whose first thing is within the radius,
    /// otherwise it starts a new place, so the result depends only on the order of the input.
    /// </summary>
    /// <param name="points">The things, in a fixed order</param>
    /// <param name="radius">How far from the first thing of a place another may be, in meters</param>
    /// <param name="nodeOfPoint">For each thing the id of the place it went to</param>
    public static List<BotTravelNode> Cluster(IReadOnlyList<BotTravelPoint> points, float radius, out int[] nodeOfPoint)
    {
        radius = MathF.Max(1f, radius);
        var nodes = new List<BotTravelNode>();
        var cells = new Dictionary<(int, int), List<int>>();
        nodeOfPoint = new int[points.Count];

        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            var cellX = (int)MathF.Floor(point.Position.X / radius);
            var cellY = (int)MathF.Floor(point.Position.Y / radius);

            BotTravelNode home = null;
            var best = radius;
            for (var x = cellX - 1; x <= cellX + 1; x++)
            {
                for (var y = cellY - 1; y <= cellY + 1; y++)
                {
                    if (!cells.TryGetValue((x, y), out var inCell))
                        continue;

                    foreach (var id in inCell)
                    {
                        var distance = Distance(nodes[id].Position, point.Position);
                        if (distance > best || (home != null && distance == best))
                            continue;

                        best = distance;
                        home = nodes[id];
                    }
                }
            }

            if (home == null)
            {
                home = new BotTravelNode { Id = nodes.Count, Position = point.Position };
                nodes.Add(home);
                if (!cells.TryGetValue((cellX, cellY), out var inCell))
                    cells[(cellX, cellY)] = inCell = [];
                inCell.Add(home.Id);
            }

            home.Points.Add(point);
            home.Purposes |= point.Purpose;
            if (point.Purpose.HasFlag(BotTravelPurpose.QuestHub) && point.Level > 0)
            {
                home.MinLevel = home.MinLevel == 0 ? point.Level : Math.Min(home.MinLevel, point.Level);
                home.MaxLevel = Math.Max(home.MaxLevel, point.Level);
            }

            nodeOfPoint[i] = home.Id;
        }

        return nodes;
    }

    /// <summary>
    /// The thing of a kind in a place that is closest to where the traveller comes from
    /// </summary>
    /// <returns>Null when the place has no such thing</returns>
    public static BotTravelPoint? NearestPoint(BotTravelNode node, JVector from, BotTravelPurpose purpose, Func<BotTravelPoint, bool> usable = null)
    {
        BotTravelPoint? found = null;
        var best = float.MaxValue;
        foreach (var point in node.Points)
        {
            if ((point.Purpose & purpose) == 0 || (usable != null && !usable(point)))
                continue;

            var distance = Distance(from, point.Position);
            if (distance >= best)
                continue;

            best = distance;
            found = point;
        }

        return found;
    }

    /// <summary>
    /// The length of a line through some points, on the ground
    /// </summary>
    public static float PathLength(IReadOnlyList<JVector> points)
    {
        var length = 0f;
        for (var i = 1; i < points.Count; i++)
            length += Distance(points[i - 1], points[i]);
        return length;
    }

    /// <summary>
    /// Leaves out points of a route so that those kept are at least a spacing apart. Both ends are dropped as well,
    /// a leg has them already.
    /// </summary>
    public static List<JVector> Thin(IReadOnlyList<JVector> points, float spacing)
    {
        var kept = new List<JVector>();
        if (points.Count < 3)
            return kept;

        var last = points[0];
        var end = points[^1];
        for (var i = 1; i < points.Count - 1; i++)
        {
            if (Distance(last, points[i]) < spacing || Distance(points[i], end) < spacing)
                continue;

            kept.Add(points[i]);
            last = points[i];
        }

        return kept;
    }

    /// <summary>
    /// The rides a transport offers, read from the parts of its route. Each part runs from one stop to the next.
    /// A transport with a single part drives it back and forth; one with several drives them in order and then
    /// returns to the start of the first.
    /// </summary>
    /// <param name="segments">The parts of the route in the order the transport drives them</param>
    /// <param name="viaSpacing">Spacing of the points kept along each ride, in meters</param>
    public static List<BotTransferHop> TransferHops(IReadOnlyList<IReadOnlyList<JVector>> segments, float viaSpacing)
    {
        var hops = new List<BotTransferHop>();
        var usable = segments.Where(segment => segment is { Count: >= 2 }).ToList();
        foreach (var segment in usable)
        {
            var length = PathLength(segment);
            if (length < 1f)
                continue;

            hops.Add(new BotTransferHop(segment[0], segment[^1], length, Thin(segment, viaSpacing)));
        }

        if (hops.Count == 1)
        {
            var back = usable.First(segment => PathLength(segment) >= 1f).Reverse().ToList();
            hops.Add(new BotTransferHop(back[0], back[^1], hops[0].Length, Thin(back, viaSpacing)));
        }
        else if (hops.Count > 1)
        {
            var closing = Distance(hops[^1].To, hops[0].From);
            if (closing >= 1f)
                hops.Add(new BotTransferHop(hops[^1].To, hops[0].From, closing, []));
        }

        return hops;
    }

    /// <summary>
    /// Whether a route runs through the air: most of its points are well above the ground. Such a route cannot be walked.
    /// </summary>
    /// <param name="heightsAboveGround">For some points of the route how far above the ground each is, in meters</param>
    /// <param name="limit">Height from which a point counts as in the air</param>
    public static bool IsAirborne(IReadOnlyList<float> heightsAboveGround, float limit)
    {
        if (heightsAboveGround.Count == 0)
            return false;

        var high = heightsAboveGround.Count(height => height > limit);
        return high * 2 > heightsAboveGround.Count;
    }

    /// <summary>
    /// A spot to stand at next to something: a little short of it on the line the traveller comes along
    /// </summary>
    public static JVector StandOff(JVector from, JVector target, float distance)
    {
        var length = Distance(from, target);
        if (length <= distance || length < 0.01f)
            return length <= distance ? from : target;

        var part = (length - distance) / length;
        return new JVector(from.X + (target.X - from.X) * part, from.Y + (target.Y - from.Y) * part, target.Z);
    }

    /// <summary>
    /// Whether a traveller is done with the point it is heading for. A point it only passes counts from further away,
    /// so a rider does not have to slow down and get off at every place on the way.
    /// </summary>
    /// <param name="distance">How far the point still is</param>
    /// <param name="stopsHere">True for the end of the trip and for a point where a ride starts</param>
    /// <param name="arriveRange">How close counts as there when stopping</param>
    /// <param name="passRange">How close counts as there when passing</param>
    public static bool Reached(float distance, bool stopsHere, float arriveRange, float passRange)
    {
        return distance <= (stopsHere ? arriveRange : MathF.Max(arriveRange, passRange));
    }
}

/// <summary>
/// The travel map: places and the connections between them, with the search for the quickest way.
/// Any two places closer together than the walk distance are connected by walking; rides are given as links.
/// Holds no game objects and does not change after it is made, so any thread may search it.
/// </summary>
public sealed class BotTravelMap
{
    private readonly Dictionary<(int, int), List<int>> _cells = [];
    private readonly Dictionary<int, List<BotTravelLink>> _linksFrom = [];
    private readonly float _walkLinkDistance;

    public IReadOnlyList<BotTravelNode> Nodes { get; }
    public IReadOnlyList<BotTravelLink> Links { get; }

    /// <param name="nodes">The places, the id of each must be its index</param>
    /// <param name="links">The rides between places</param>
    /// <param name="walkLinkDistance">Places up to this far apart are connected by walking, in meters</param>
    public BotTravelMap(IReadOnlyList<BotTravelNode> nodes, IReadOnlyList<BotTravelLink> links, float walkLinkDistance)
    {
        Nodes = nodes;
        Links = links;
        _walkLinkDistance = MathF.Max(1f, walkLinkDistance);

        foreach (var node in nodes)
        {
            var cell = CellOf(node.Position);
            if (!_cells.TryGetValue(cell, out var inCell))
                _cells[cell] = inCell = [];
            inCell.Add(node.Id);
        }

        foreach (var link in links)
        {
            if (link.From < 0 || link.From >= nodes.Count || link.To < 0 || link.To >= nodes.Count || link.From == link.To)
                continue;

            if (!_linksFrom.TryGetValue(link.From, out var from))
                _linksFrom[link.From] = from = [];
            from.Add(link);
        }
    }

    private (int, int) CellOf(JVector position)
    {
        return ((int)MathF.Floor(position.X / _walkLinkDistance), (int)MathF.Floor(position.Y / _walkLinkDistance));
    }

    /// <summary>
    /// The closest place that serves a purpose
    /// </summary>
    /// <param name="from">Where the traveller is</param>
    /// <param name="purpose">What the place has to offer</param>
    /// <param name="level">For a quest hub the level of the character, 0 for any hub</param>
    /// <param name="maxLevelsBelow">For a quest hub how far below the character's level its quests may be</param>
    /// <param name="maxDistance">Places further away than this are not looked at, in meters</param>
    /// <param name="usable">Optional test a thing of that purpose has to pass, for example its faction</param>
    /// <returns>Null when there is no such place in reach</returns>
    public BotTravelNode Nearest(JVector from, BotTravelPurpose purpose, int level, int maxLevelsBelow, float maxDistance,
        Func<BotTravelPoint, bool> usable = null)
    {
        BotTravelNode found = null;
        var best = maxDistance;
        foreach (var node in Nodes)
        {
            if ((node.Purposes & purpose) == 0)
                continue;

            var distance = BotTravelRules.Distance(from, node.Position);
            if (distance > best)
                continue;

            if (purpose.HasFlag(BotTravelPurpose.QuestHub) && !BotTravelRules.HubFitsLevel(node.MinLevel, node.MaxLevel, level, maxLevelsBelow))
                continue;
            if (usable != null && BotTravelRules.NearestPoint(node, from, purpose, usable) == null)
                continue;

            best = distance;
            found = node;
        }

        return found;
    }

    /// <summary>
    /// The quickest way from one point to another: straight there when it is close enough to walk, otherwise from
    /// place to place, taking a ride or the recall spell where that saves time (Dijkstra's search).
    /// </summary>
    /// <returns>The legs in the order they are travelled; empty when the two points are the same; null when there is no way</returns>
    public List<BotTravelLeg> FindRoute(JVector from, JVector to, BotTravelOptions options)
    {
        var count = Nodes.Count;
        var start = count;
        var goal = count + 1;
        var recall = count + 2;
        var firstPortal = count + 3;
        var portals = options.PortalPoints ?? [];
        var total = firstPortal + portals.Count;

        // What a way counts for decides, how long it takes tells when a transport is caught
        var cost = new float[total];
        var clock = new float[total];
        var previous = new int[total];
        var viaLink = new BotTravelLink[total];
        var done = new bool[total];
        Array.Fill(cost, float.PositiveInfinity);
        Array.Fill(previous, -1);

        JVector PositionOf(int vertex)
        {
            if (vertex < count)
                return Nodes[vertex].Position;
            if (vertex == start)
                return from;
            if (vertex >= firstPortal)
                return portals[vertex - firstPortal];
            return vertex == goal ? to : options.RecallPoint ?? to;
        }

        var queue = new PriorityQueue<int, float>();
        cost[start] = 0f;
        queue.Enqueue(start, 0f);

        void Relax(int source, int target, float seconds, BotTravelLink link, float weight = 1f)
        {
            var reached = cost[source] + seconds * weight;
            if (done[target] || reached >= cost[target])
                return;

            cost[target] = reached;
            clock[target] = clock[source] + seconds;
            previous[target] = source;
            viaLink[target] = link;
            queue.Enqueue(target, reached);
        }

        while (queue.TryDequeue(out var current, out var queuedCost))
        {
            if (done[current] || queuedCost > cost[current])
                continue;
            done[current] = true;
            if (current == goal)
                break;

            var here = PositionOf(current);

            // Walking: to the goal and to every place close enough
            var toGoal = BotTravelRules.Distance(here, to);
            if (toGoal <= _walkLinkDistance)
                Relax(current, goal, BotTravelRules.MoveSeconds(toGoal, options, out _), null);

            var (cellX, cellY) = CellOf(here);
            for (var x = cellX - 1; x <= cellX + 1; x++)
            {
                for (var y = cellY - 1; y <= cellY + 1; y++)
                {
                    if (!_cells.TryGetValue((x, y), out var inCell))
                        continue;

                    foreach (var id in inCell)
                    {
                        if (id == current || done[id])
                            continue;

                        var distance = BotTravelRules.Distance(here, Nodes[id].Position);
                        if (distance <= _walkLinkDistance)
                            Relax(current, id, BotTravelRules.MoveSeconds(distance, options, out _), null);
                    }
                }
            }

            if (current == start && options.RecallPoint.HasValue)
                Relax(current, recall, MathF.Max(0f, options.RecallSeconds), null);

            if (current == start)
            {
                for (var i = 0; i < portals.Count; i++)
                    Relax(current, firstPortal + i, MathF.Max(0f, options.PortalSeconds), null);
            }

            if (current < count && _linksFrom.TryGetValue(current, out var links))
            {
                foreach (var link in links)
                {
                    if (link.Ride == null)
                    {
                        Relax(current, link.To, MathF.Max(0f, link.Seconds), link);
                        continue;
                    }

                    var leaves = options.RideDeparture?.Invoke(link.Ride, clock[current]) ?? float.PositiveInfinity;
                    if (!float.IsPositiveInfinity(leaves))
                        Relax(current, link.To, MathF.Max(0f, leaves - clock[current]) + link.Seconds, link, options.RideWeight > 0f ? options.RideWeight : 1f);
                }
            }
        }

        if (float.IsPositiveInfinity(cost[goal]))
            return null;

        var legs = new List<BotTravelLeg>();
        for (var vertex = goal; previous[vertex] >= 0; vertex = previous[vertex])
        {
            var source = previous[vertex];
            var a = PositionOf(source);
            var b = PositionOf(vertex);
            var toNode = vertex < count ? vertex : -1;
            var link = viaLink[vertex];

            if (link != null)
            {
                legs.Add(new BotTravelLeg(link.Kind, a, b, link.Ride == null ? link.Seconds : clock[vertex] - clock[source], toNode, link.Via ?? [], link.Ride));
            }
            else if (vertex == recall)
            {
                legs.Add(new BotTravelLeg(BotTravelLegKind.Recall, a, b, MathF.Max(0f, options.RecallSeconds), toNode, []));
            }
            else if (vertex >= firstPortal)
            {
                legs.Add(new BotTravelLeg(BotTravelLegKind.Portal, a, b, MathF.Max(0f, options.PortalSeconds), toNode, []));
            }
            else
            {
                var seconds = BotTravelRules.MoveSeconds(BotTravelRules.Distance(a, b), options, out var kind);
                if (seconds > 0f)
                    legs.Add(new BotTravelLeg(kind, a, b, seconds, toNode, []));
            }
        }

        legs.Reverse();
        return legs;
    }
}
