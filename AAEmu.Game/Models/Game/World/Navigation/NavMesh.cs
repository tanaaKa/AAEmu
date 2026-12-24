using System.Diagnostics;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.World.Navigation;

/// <summary>
/// Finds ways over the navigation data of a world. A straight line that is free is the whole answer, otherwise an A*
/// search over the triangles gives a corridor and the funnel algorithm pulls the shortest way through it.
/// </summary>
/// <param name="template">The world</param>
/// <param name="terrain">Height of the ground at a place, from the height map of the world when left out</param>
public sealed class NavMesh(WorldTemplate template, Func<float, float, float> terrain = null)
{
    /// <summary>A search gives up after this many nodes</summary>
    private const int MaxExpanded = 4096;

    /// <summary>How far a way keeps from the corners of walls, in meters</summary>
    private const float BodyRadius = 0.4f;

    /// <summary>A shortcut past a turn may come this close to the corner, in meters</summary>
    private const float ShortcutRadius = 0.2f;

    /// <summary>Gaps narrower than this are no way through, in meters</summary>
    private const float MinGap = 0.2f;

    /// <summary>What squeezing through a gap narrower than a body counts for, in meters of detour</summary>
    private const float NarrowCost = 4f;

    /// <summary>What a meter through closed ground counts for</summary>
    private const float ClosedCost = 3f;

    /// <summary>Whoever stands on closed ground this close to a point indoors is most likely indoors, in meters</summary>
    private const float IndoorRange = 2.5f;

    /// <summary>What going through the wall counts for then, in meters of detour through the door</summary>
    private const float WallCost = 15f;

    /// <summary>A point indoors further away than this is of no use, in meters</summary>
    private const float IndoorReach = 6f;

    /// <summary>Feet this far above or below the ground still stand on it, in meters</summary>
    private const float GroundReach = 3f;

    /// <summary>A way that ends this close to the goal leads there, in meters</summary>
    private const float GoalReach = 3f;

    /// <summary>How far a route may leave the ground between two of its points, in meters</summary>
    private const float SlopeTolerance = 0.5f;

    /// <summary>How far a simplified route indoors may lie beside the points it was found on, in meters</summary>
    private const float IndoorTolerance = 0.5f;

    /// <summary>The files of a square hold points indoors up to this far beyond its edges, in meters</summary>
    private const float SquareOverlap = 8f;

    /// <summary>Points in the files of two squares this close together are one and the same, in meters</summary>
    private const float SamePointRange = 0.3f;

    /// <summary>
    /// What a place stands on
    /// </summary>
    /// <param name="Block">The data around it</param>
    /// <param name="Triangle">The triangle below, -1 when the place has nothing to do with the ground</param>
    /// <param name="Indoor">The nearest point indoors, -1 for places on open ground and those far from any</param>
    /// <param name="GroundCost">What it counts for to come from or to the triangle and not over the point indoors</param>
    private readonly record struct Spot(NavBlock Block, int Triangle, int Indoor, float GroundCost)
    {
        public bool IsClosed => Triangle >= 0 && Block.Forbidden[Triangle];

        /// <summary>Whether it stands on the ground for all one can tell</summary>
        public bool IsGround => Triangle >= 0 && GroundCost == 0f;
    }

    /// <summary>
    /// A node a search may end at
    /// </summary>
    /// <param name="Block">The data the node belongs to</param>
    /// <param name="Index">Its number, -1 for none</param>
    /// <param name="Place">Where on it the way to the goal leaves the data</param>
    /// <param name="Cost">What the rest of the way counts for</param>
    private readonly record struct End(NavBlock Block, int Index, JVector Place, float Cost);

    private readonly record struct Waypoint(JVector Place, bool IsIndoor, JVector Corner)
    {
        /// <summary>Whether the route turns here because something is in the way</summary>
        public bool IsAtCorner => !IsIndoor && NavSearch.Flat(Place, Corner) > 0.01f;
    }

    [ThreadStatic]
    private static NavSearch s_search;

    private static readonly long[] s_answers = new long[4];
    private static long s_ticks;
    private static long s_slowestTicks;

    /// <summary>For /bot info</summary>
    public static string Diagnostics
    {
        get
        {
            var total = s_answers.Sum();
            if (total == 0)
                return "no routes asked for";

            string Share(NavRouteKind kind) => $"{100.0 * s_answers[(int)kind] / total:0}%";
            return $"{total} asked for, {Share(NavRouteKind.Straight)} straight, {Share(NavRouteKind.Complete)} around something, "
                + $"{Share(NavRouteKind.Partial)} without a way, {Share(NavRouteKind.NoData)} without data, "
                + $"{Stopwatch.GetElapsedTime(0, s_ticks).TotalMilliseconds / total:0.000} ms each, slowest {Stopwatch.GetElapsedTime(0, s_slowestTicks).TotalMilliseconds:0.0} ms";
        }
    }

    /// <summary>
    /// Finds the way from one place to another
    /// </summary>
    /// <param name="start">Where it begins</param>
    /// <param name="goal">Where it should end</param>
    /// <param name="followGround">Adds points where the ground rises or falls, for walkers that take their height from the route</param>
    public NavRoute Find(JVector start, JVector goal, bool followGround = false)
    {
        var began = Stopwatch.GetTimestamp();
        var route = FindRoute(start, goal, followGround);
        var took = Stopwatch.GetTimestamp() - began;
        Interlocked.Increment(ref s_answers[(int)route.Kind]);
        Interlocked.Add(ref s_ticks, took);
        if (took > Volatile.Read(ref s_slowestTicks))
            Volatile.Write(ref s_slowestTicks, took);
        return route;
    }

    /// <summary>
    /// Whether nothing is in the way between two places on open ground
    /// </summary>
    public bool IsFree(JVector start, JVector goal)
    {
        return Locate(start) is { IsGround: true } first && Locate(goal) is { IsGround: true } last
            && IsLineFree(first.Block, first.Triangle, start, last.Block, last.Triangle, goal);
    }

    private NavRoute FindRoute(JVector start, JVector goal, bool followGround)
    {
        if (Locate(start) is not { } first || Locate(goal) is not { } last)
            return NavRoute.NoData;

        if (first.IsGround && last.IsGround && IsLineFree(first.Block, first.Triangle, start, last.Block, last.Triangle, goal))
            return new NavRoute(NavRouteKind.Straight, [goal]);
        if (first.Indoor >= 0 && last.Indoor >= 0 && first.Block == last.Block && AreLinked(first.Block, first.Indoor, last.Indoor))
            return new NavRoute(NavRouteKind.Straight, [goal]);

        // The goal is reached over a point indoors, from the ground, or where the straight line enters the closed ground it is on
        Span<End> ends =
        [
            new(last.Block, last.Indoor, goal, last.Indoor >= 0 ? (last.Block.Nodes[last.Indoor] - goal).Length() : 0f),
            new(last.Block, last.Triangle, goal, last.GroundCost),
            new(null, -1, goal, 0f)
        ];
        if (last.IsClosed)
        {
            var (block, triangle) = (last.Block, last.Triangle);
            if (TryLeave(ref block, ref triangle, goal, start, out var edge))
            {
                if (first.IsGround && last.IsGround && IsLineFree(first.Block, first.Triangle, start, block, triangle, edge))
                    return new NavRoute(NavRouteKind.Straight, [goal]);
                ends[2] = new End(block, triangle, edge, last.GroundCost + NavSearch.Flat(edge, goal) * ClosedCost);
            }
        }

        var search = s_search ??= new NavSearch();
        var reached = Search(search, first, start, ends, goal, out var end);
        if (reached < 0)
            return new NavRoute(NavRouteKind.Partial, []);

        var isIndoor = search.Nodes[reached].IsIndoor;
        var finish = end >= 0 ? ends[end].Place : search.Nodes[reached].Place;
        var waypoints = Pull(search, reached, start, new Waypoint(finish, isIndoor, finish));
        var startsOnGround = !search.Nodes[search.Chain[0]].IsIndoor;
        Tidy(waypoints, start, startsOnGround);
        var points = Place(waypoints, start, startsOnGround, followGround);

        var isComplete = end >= 0 || (points[^1] - goal).Length() <= GoalReach;
        if (isComplete && finish != goal)
            points.Add(goal);
        else if (isComplete)
            points[^1] = goal;
        return new NavRoute(isComplete ? NavRouteKind.Complete : NavRouteKind.Partial, points);
    }

    /// <summary>
    /// Finds what a place stands on
    /// </summary>
    private Spot? Locate(JVector position)
    {
        var block = BlockAt(position);
        if (block == null)
            return null;

        var triangle = block.FindTriangle(position.X, position.Y);
        var isOnGround = triangle >= 0
            && (MathF.Abs(position.Z - Terrain(position.X, position.Y)) <= GroundReach || MathF.Abs(position.Z - block.Nodes[triangle].Z) <= GroundReach);
        if (isOnGround && !block.Forbidden[triangle])
            return new Spot(block, triangle, -1, 0f);

        // Under a building the ground is closed, there and on bridges the points indoors count
        var indoor = block.NearestIndoor(position, IndoorReach);
        if (indoor < 0)
            return triangle < 0 ? null : new Spot(block, triangle, -1, 0f);
        if (!isOnGround)
            return new Spot(block, -1, indoor, 0f);

        return new Spot(block, triangle, indoor, (block.Nodes[indoor] - position).Length() <= IndoorRange ? WallCost : 0f);
    }

    private float Terrain(float x, float y)
    {
        return terrain?.Invoke(x, y) ?? template.GetHeight(x, y);
    }

    private NavBlock BlockAt(JVector position)
    {
        if (template.ZoneBaiLoader.Count > 0)
            return template.GetBaiByPos(position)?.Nav;

        return position.X < 0f || position.Y < 0f ? null : BlockOf((int)(position.X / NavBlock.Size), (int)(position.Y / NavBlock.Size));
    }

    /// <summary>
    /// One square of the open world, null while its files are not loaded
    /// </summary>
    private NavBlock BlockOf(int x, int y)
    {
        if (x < 0 || y < 0)
            return null;
        if (template.PathBaiLoader.TryGetValue(((uint)x, (uint)y), out var loader))
            return loader.Nav;

        template.GetCell(x / 4, y / 4)?.LoadInBackground();
        return null;
    }

    private NavBlock BlockAcross(NavBlock block, int border)
    {
        if (block.Square is not { } square)
            return null;

        return border switch
        {
            NavBlock.WestBorder => BlockOf(square.X - 1, square.Y),
            NavBlock.EastBorder => BlockOf(square.X + 1, square.Y),
            NavBlock.SouthBorder => BlockOf(square.X, square.Y - 1),
            NavBlock.NorthBorder => BlockOf(square.X, square.Y + 1),
            _ => null
        };
    }

    private static bool AreLinked(NavBlock block, int a, int b)
    {
        if (a == b)
            return true;

        for (var link = block.LinkStart[a]; link < block.LinkStart[a + 1]; link++)
        {
            if (block.LinkTarget[link] == b && block.LinkIsOpen[link])
                return true;
        }

        return false;
    }

    #region Straight lines

    /// <summary>
    /// Follows a line from triangle to triangle and tells whether it reaches its end without crossing a closed side
    /// </summary>
    private bool IsLineFree(NavBlock block, int triangle, JVector from, NavBlock endBlock, int endTriangle, JVector to, float radius = BodyRadius)
    {
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        var side = block.FirstSide(triangle, from.X, from.Y, dx, dy);
        for (var steps = 0; steps < MaxExpanded; steps++)
        {
            if (block == endBlock && triangle == endTriangle)
                return true;
            if (side < 0)
                return false;
            if (!block.IsBeyond(triangle, side, to.X, to.Y))
                return true;

            if (!TryStep(ref block, ref triangle, ref side, from, dx, dy, radius, out _))
                return false;
        }

        return false;
    }

    /// <summary>
    /// Follows a line out of closed ground
    /// </summary>
    /// <param name="block">Where it begins, afterwards the data its first open triangle belongs to</param>
    /// <param name="triangle">The triangle it begins in, afterwards the first open one on it</param>
    /// <param name="from">Where it begins</param>
    /// <param name="towards">Where it ends</param>
    /// <param name="place">Where it comes out</param>
    /// <returns>False when it does not come out</returns>
    private bool TryLeave(ref NavBlock block, ref int triangle, JVector from, JVector towards, out JVector place)
    {
        place = from;
        var (dx, dy) = (towards.X - from.X, towards.Y - from.Y);
        var side = block.FirstSide(triangle, from.X, from.Y, dx, dy);
        for (var steps = 0; side >= 0 && steps < MaxExpanded && block.IsBeyond(triangle, side, towards.X, towards.Y); steps++)
        {
            if (!TryStep(ref block, ref triangle, ref side, from, dx, dy, null, out place))
                return false;
            if (!block.Forbidden[triangle])
                return true;
        }

        return false;
    }

    /// <summary>
    /// Goes on to the triangle that a line comes to next
    /// </summary>
    /// <param name="radius">How far the line has to keep from corners, null to go through closed sides as well</param>
    private bool TryStep(ref NavBlock block, ref int triangle, ref int side, JVector from, float dx, float dy, float? radius, out JVector place)
    {
        var at = triangle * 3 + side;
        var right = block.Corners[block.Corner[at]];
        var left = block.Corners[block.Corner[triangle * 3 + (side + 1) % 3]];

        // How far along the side the line crosses it
        var beside = dx * (right.Y - from.Y) - dy * (right.X - from.X);
        var span = dx * (left.Y - from.Y) - dy * (left.X - from.X) - beside;
        var share = span > 0f ? Math.Clamp(-beside / span, 0f, 1f) : 0.5f;
        place = right + (left - right) * share;

        var next = block.Neighbour[at];
        if (next >= 0)
        {
            if (radius.HasValue
                && (!TryGetGap(block, triangle, side, radius.Value, out var gapFrom, out var gapTo, out _) || share < gapFrom || share > gapTo))
                return false;

            var entry = block.SideTo(next, triangle);
            if (entry < 0)
                return false;

            side = block.NextSide(next, entry, from.X, from.Y, dx, dy);
            triangle = next;
            return true;
        }

        if (next == NavBlock.Nothing || BlockAcross(block, next) is not { } across)
            return false;

        var along = next >= NavBlock.EastBorder ? place.Y : place.X;
        foreach (var other in across.Border(NavBlock.Opposite(next)))
        {
            if (along < other.From || along > other.To)
                continue;
            if (radius.HasValue && across.Forbidden[other.Triangle] && !block.Forbidden[triangle])
                return false;

            block = across;
            triangle = other.Triangle;
            side = across.NextSide(triangle, other.Side, from.X, from.Y, dx, dy);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The part of a triangle side a body fits through, as shares of its length. It keeps away from the ends of the side
    /// where these are corners of something.
    /// </summary>
    /// <param name="block"></param>
    /// <param name="triangle"></param>
    /// <param name="side"></param>
    /// <param name="radius">How far, in meters</param>
    /// <param name="from">Where the part begins</param>
    /// <param name="to">Where it ends</param>
    /// <param name="width">Width of the whole gap, in meters</param>
    private static bool TryGetGap(NavBlock block, int triangle, int side, float radius, out float from, out float to, out float width)
    {
        var at = triangle * 3 + side;
        var (a, b) = (block.Corner[at], block.Corner[triangle * 3 + (side + 1) % 3]);
        (from, to) = (block.OpenFrom[at], block.OpenTo[at]);
        var length = NavSearch.Flat(block.Corners[a], block.Corners[b]);
        width = (to - from) * length;
        if (width < MinGap)
            return false;

        var keepFrom = from > 0.001f || block.IsHard[a] ? radius : 0f;
        var keepTo = to < 0.999f || block.IsHard[b] ? radius : 0f;
        if (keepFrom + keepTo >= width)
        {
            // Too narrow to keep away from both ends
            from = to = from + (to - from) * (keepFrom > 0f ? keepTo > 0f ? 0.5f : 1f : 0f);
            return true;
        }

        from += keepFrom / length;
        to -= keepTo / length;
        return true;
    }

    #endregion

    #region Search

    /// <summary>
    /// A* over triangles and points indoors
    /// </summary>
    /// <param name="search"></param>
    /// <param name="first">What the start stands on</param>
    /// <param name="start"></param>
    /// <param name="ends">The nodes that lead to the goal</param>
    /// <param name="goal"></param>
    /// <param name="end">Which of them the way ends at, -1 when it leads to none</param>
    /// <returns>The last node of the way, -1 when there is none that leads anywhere</returns>
    private int Search(NavSearch search, Spot first, JVector start, ReadOnlySpan<End> ends, JVector goal, out int end)
    {
        end = -1;
        var straight = NavSearch.Flat(start, goal);
        search.Begin(goal, straight * 4f + 60f);

        if (first.Triangle >= 0)
            search.Reach(first.Block, first.Triangle, -1, start, first.GroundCost);
        if (first.Indoor >= 0)
            search.Reach(first.Block, first.Indoor, -1, first.Block.Nodes[first.Indoor], (first.Block.Nodes[first.Indoor] - start).Length());

        var (best, bestCost) = (-1, float.MaxValue);
        for (var expanded = 0; expanded < MaxExpanded && search.TryTakeNext(out var current); expanded++)
        {
            // The cheapest way to an end is the best one once nothing left could still lead to a cheaper one
            if (search.Nodes[current].Estimate >= bestCost)
                break;

            for (var i = 0; i < ends.Length; i++)
            {
                if (!IsAt(search.Nodes[current], ends[i]))
                    continue;

                var cost = search.Nodes[current].Cost + ends[i].Cost + (search.Nodes[current].IsIndoor ? 0f : NavSearch.Flat(search.Nodes[current].Place, ends[i].Place));
                if (cost < bestCost)
                    (best, bestCost, end) = (current, cost, i);
            }

            if (search.Nodes[current].IsIndoor)
                ExpandIndoor(search, current);
            else
                ExpandGround(search, current, goal);
        }

        if (best >= 0)
            return best;

        // Without a way the nearest place to the goal is worth going to when it is a good deal nearer than the start
        var nearest = search.Nearest;
        return nearest >= 0 && NavSearch.Flat(search.Nodes[nearest].Place, goal) < straight - 1f ? nearest : -1;
    }

    private static bool IsAt(in NavSearch.Node node, in End end)
    {
        if (end.Index < 0)
            return false;

        // A building on the edge of two squares is in the files of both, so its points are compared by place
        return node.IsIndoor
            ? end.Index >= end.Block.GroundCount && (node.Place - end.Block.Nodes[end.Index]).LengthSquared() < 0.1f
            : node.Index == end.Index && node.Block == end.Block;
    }

    private void ExpandGround(NavSearch search, int current, JVector goal)
    {
        var (block, triangle) = (search.Nodes[current].Block, search.Nodes[current].Index);
        for (var side = 0; side < 3; side++)
        {
            var next = block.Neighbour[triangle * 3 + side];
            if (next >= 0)
            {
                if (!search.IsDone(block, next) && TryGetGap(block, triangle, side, BodyRadius, out var from, out var to, out var width))
                    Cross(search, current, block, next, side, from, to, width, goal);
                continue;
            }

            if (next == NavBlock.Nothing || BlockAcross(block, next) is not { } across)
                continue;

            var a = block.Corners[block.Corner[triangle * 3 + side]];
            var b = block.Corners[block.Corner[triangle * 3 + (side + 1) % 3]];
            var (begin, length) = next >= NavBlock.EastBorder ? (a.Y, b.Y - a.Y) : (a.X, b.X - a.X);
            foreach (var other in across.Border(NavBlock.Opposite(next)))
            {
                // Both squares cut their common edge at different places, the way through is where two sides overlap
                var (low, high) = (MathF.Max(other.From, MathF.Min(begin, begin + length)), MathF.Min(other.To, MathF.Max(begin, begin + length)));
                if (high - low < MinGap || across.Forbidden[other.Triangle] && !block.Forbidden[triangle] || search.IsDone(across, other.Triangle))
                    continue;

                var (first, second) = ((low - begin) / length, (high - begin) / length);
                Cross(search, current, across, other.Triangle, side, MathF.Min(first, second), MathF.Max(first, second), high - low, goal);
            }
        }

        for (var link = block.LinkStart[triangle]; link < block.LinkStart[triangle + 1]; link++)
            StepInto(search, current, block, link);
    }

    private void ExpandIndoor(NavSearch search, int current)
    {
        var (block, index) = (search.Nodes[current].Block, search.Nodes[current].Index);
        for (var link = block.LinkStart[index]; link < block.LinkStart[index + 1]; link++)
            StepInto(search, current, block, link);

        if (block.Square is not { } square)
            return;

        // A building on the edge of two squares is cut in half, both halves share the points along the cut
        var (x, y) = (block.Nodes[index].X - square.X * NavBlock.Size, block.Nodes[index].Y - square.Y * NavBlock.Size);
        if (x < SquareOverlap)
            GoOnIn(search, current, BlockOf(square.X - 1, square.Y));
        if (x > NavBlock.Size - SquareOverlap)
            GoOnIn(search, current, BlockOf(square.X + 1, square.Y));
        if (y < SquareOverlap)
            GoOnIn(search, current, BlockOf(square.X, square.Y - 1));
        if (y > NavBlock.Size - SquareOverlap)
            GoOnIn(search, current, BlockOf(square.X, square.Y + 1));
    }

    /// <summary>
    /// Changes over to the same point indoors in the files of the next square
    /// </summary>
    private static void GoOnIn(NavSearch search, int current, NavBlock across)
    {
        var point = across?.NearestIndoor(search.Nodes[current].Place, SamePointRange) ?? -1;
        if (point >= 0 && !search.IsDone(across, point))
            search.Reach(across, point, current, across.Nodes[point], search.Nodes[current].Cost);
    }

    /// <summary>
    /// Notes the way through a triangle side, at the place on it that makes the whole way shortest
    /// </summary>
    private static void Cross(NavSearch search, int current, NavBlock nextBlock, int next, int side, float from, float to, float width, JVector goal)
    {
        ref var node = ref search.Nodes[current];
        var a = node.Block.Corners[node.Block.Corner[node.Index * 3 + side]];
        var b = node.Block.Corners[node.Block.Corner[node.Index * 3 + (side + 1) % 3]];
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var squared = dx * dx + dy * dy;

        var hereShare = ((node.Place.X - a.X) * dx + (node.Place.Y - a.Y) * dy) / squared;
        var goalShare = ((goal.X - a.X) * dx + (goal.Y - a.Y) * dy) / squared;
        var hereOff = MathF.Abs(dx * (node.Place.Y - a.Y) - dy * (node.Place.X - a.X));
        var goalOff = MathF.Abs(dx * (goal.Y - a.Y) - dy * (goal.X - a.X));
        var share = hereOff + goalOff > 0.001f ? (hereShare * goalOff + goalShare * hereOff) / (hereOff + goalOff) : goalShare;
        var place = a + (b - a) * Math.Clamp(share, from, to);

        var cost = node.Cost + NavSearch.Flat(node.Place, place) * (node.Block.Forbidden[node.Index] ? ClosedCost : 1f)
            + (width < BodyRadius * 2f ? NarrowCost : 0f);
        search.Reach(nextBlock, next, current, place, new NavSearch.GapEnd(a + (b - a) * to, b), new NavSearch.GapEnd(a + (b - a) * from, a), cost);
    }

    private static void StepInto(NavSearch search, int current, NavBlock block, int link)
    {
        var target = block.LinkTarget[link];
        if (!block.LinkIsOpen[link] || search.IsDone(block, target))
            return;

        // From a door the way goes on at the nearest place of the triangle outside
        var here = search.Nodes[current].Place;
        var place = target >= block.GroundCount ? block.Nodes[target] : block.Closest(target, here);
        var distance = target >= block.GroundCount && search.Nodes[current].IsIndoor ? (place - here).Length() : NavSearch.Flat(place, here);
        search.Reach(block, target, current, place, search.Nodes[current].Cost + distance);
    }

    #endregion

    #region Route

    /// <summary>
    /// Pulls the way tight like a string, so that it only turns at corners (funnel algorithm)
    /// </summary>
    /// <param name="search"></param>
    /// <param name="last">The last node of the way</param>
    /// <param name="start"></param>
    /// <param name="finish">Where the way ends</param>
    private static List<Waypoint> Pull(NavSearch search, int last, JVector start, Waypoint finish)
    {
        var chain = search.Chain;
        chain.Clear();
        for (var node = last; node >= 0; node = search.Nodes[node].Parent)
            chain.Add(node);
        chain.Reverse();

        var gaps = search.Gaps;
        gaps.Clear();
        var begin = new NavSearch.GapEnd(start, start);
        gaps.Add((begin, begin, false));
        foreach (var i in chain)
        {
            ref var node = ref search.Nodes[i];
            if (node.Parent >= 0 || node.IsIndoor)
                gaps.Add((node.Left, node.Right, node.IsIndoor));
        }

        var close = new NavSearch.GapEnd(finish.Place, finish.Place);
        gaps.Add((close, close, finish.IsIndoor));

        var result = new List<Waypoint>();
        var (apex, left, right) = (start, begin, begin);
        var (leftAt, rightAt) = (0, 0);
        var limit = gaps.Count * 32 + 256;
        for (var i = 1; i < gaps.Count && limit > 0; i++, limit--)
        {
            var (nextLeft, nextRight, _) = gaps[i];
            if (Turn(apex, right.Place, nextRight.Place) >= 0f)
            {
                if (IsSame(apex, right.Place) || Turn(apex, left.Place, nextRight.Place) < 0f)
                {
                    (right, rightAt) = (nextRight, i);
                }
                else
                {
                    // The right side has come over the left one, so the way turns at the left corner
                    result.Add(new Waypoint(left.Place, gaps[leftAt].IsIndoor, left.Corner));
                    apex = left.Place;
                    right = left;
                    i = rightAt = leftAt;
                    continue;
                }
            }

            if (Turn(apex, left.Place, nextLeft.Place) <= 0f)
            {
                if (IsSame(apex, left.Place) || Turn(apex, right.Place, nextLeft.Place) > 0f)
                {
                    (left, leftAt) = (nextLeft, i);
                }
                else
                {
                    result.Add(new Waypoint(right.Place, gaps[rightAt].IsIndoor, right.Corner));
                    apex = right.Place;
                    left = right;
                    i = leftAt = rightAt;
                }
            }
        }

        result.Add(finish);
        return result;
    }

    /// <summary>
    /// Above zero when the last place lies to the left of the way from the first to the second
    /// </summary>
    private static float Turn(JVector a, JVector b, JVector c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool IsSame(JVector a, JVector b) => MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y) < 0.001f;

    /// <summary>
    /// Takes out points that change nothing, and turns that a free line makes needless
    /// </summary>
    private void Tidy(List<Waypoint> points, JVector start, bool startsOnGround)
    {
        // Whoever stands beside the first point indoors has no need to go there first, the same goes for the last one
        if (points.Count > 1 && points[0].IsIndoor
            && (start - points[1].Place).Length() <= (points[0].Place - points[1].Place).Length() + 0.5f)
            points.RemoveAt(0);
        if (points.Count > 2 && points[^2].IsIndoor
            && (points[^3].Place - points[^1].Place).Length() <= (points[^3].Place - points[^2].Place).Length() + 0.5f)
            points.RemoveAt(points.Count - 2);

        // Twice, because a turn that was moved can make the one before it needless
        var begin = new Waypoint(start, !startsOnGround, start);
        for (var round = 0; round < 2 && points.Count > 1; round++)
        {
            for (var i = 0; i < points.Count - 1;)
            {
                if (IsNeedless(i > 0 ? points[i - 1] : begin, points[i], points[i + 1]))
                    points.RemoveAt(i);
                else
                    i++;
            }

            for (var i = 0; i < points.Count - 1; i++)
                MoveOffCorner(points, i, i > 0 ? points[i - 1] : begin);
        }

        // Points indoors stand two to three meters apart, most of them lie on one line
        for (var first = 0; first < points.Count; first++)
        {
            if (!points[first].IsIndoor)
                continue;

            var end = first;
            while (end + 1 < points.Count && points[end + 1].IsIndoor)
                end++;
            first = Straighten(points, first, end);
        }
    }

    private bool IsNeedless(Waypoint before, Waypoint point, Waypoint next)
    {
        if (before.IsIndoor || point.IsIndoor || next.IsIndoor)
            return false;

        // A route found from triangle to triangle also turns at corners where nothing is
        return IsGroundFree(before.Place, next.Place, point.IsAtCorner ? ShortcutRadius : 0f);
    }

    /// <summary>
    /// Makes one point of all those around the same corner, as far from it on the way in as on the way out
    /// </summary>
    private void MoveOffCorner(List<Waypoint> points, int at, Waypoint before)
    {
        var point = points[at];
        if (!point.IsAtCorner)
            return;

        var last = at;
        while (last + 2 < points.Count && points[last + 1].IsAtCorner && IsSame(points[last + 1].Corner, point.Corner))
            last++;

        var next = points[last + 1];
        var corner = point.Corner;
        var (inX, inY) = (corner.X - before.Place.X, corner.Y - before.Place.Y);
        var (outX, outY) = (next.Place.X - corner.X, next.Place.Y - corner.Y);
        var (inLength, outLength) = (MathF.Sqrt(inX * inX + inY * inY), MathF.Sqrt(outX * outX + outY * outY));
        if (inLength < 0.01f || outLength < 0.01f)
            return;

        // Half of the turn, which the point lies on the outside of
        var (sideX, sideY) = (inX / inLength - outX / outLength, inY / inLength - outY / outLength);
        var sine = MathF.Sqrt(sideX * sideX + sideY * sideY) / 2f;
        if (sine is < 0.01f or > 0.8f)
            return;

        var distance = NavSearch.Flat(point.Place, corner) / MathF.Sqrt(1f - sine * sine);
        var place = new JVector(corner.X + sideX / (2f * sine) * distance, corner.Y + sideY / (2f * sine) * distance, point.Place.Z);
        if (before.IsIndoor || next.IsIndoor || !IsGroundFree(before.Place, place, ShortcutRadius) || !IsGroundFree(place, next.Place, ShortcutRadius))
            return;

        points[at] = point with { Place = place };
        points.RemoveRange(at + 1, last - at);
    }

    private bool IsGroundFree(JVector from, JVector to, float radius)
    {
        if (BlockAt(from) is not { } block || BlockAt(to) is not { } endBlock)
            return false;

        var (triangle, endTriangle) = (block.FindTriangle(from.X, from.Y), endBlock.FindTriangle(to.X, to.Y));
        return triangle >= 0 && endTriangle >= 0 && IsLineFree(block, triangle, from, endBlock, endTriangle, to, radius);
    }

    /// <summary>
    /// Leaves out the points between two others that lie close to the line between these (Douglas-Peucker)
    /// </summary>
    /// <returns>Where the last point is afterwards</returns>
    private static int Straighten(List<Waypoint> points, int first, int last)
    {
        if (last - first < 2)
            return last;

        var (farthest, distance) = (first, 0f);
        var (a, b) = (points[first].Place, points[last].Place);
        var along = b - a;
        var squared = along.LengthSquared();
        for (var i = first + 1; i < last; i++)
        {
            var offset = points[i].Place - a;
            var share = squared > 0.0001f ? Math.Clamp(JVector.Dot(offset, along) / squared, 0f, 1f) : 0f;
            var off = (offset - along * share).Length();
            if (off > distance)
                (farthest, distance) = (i, off);
        }

        if (distance <= IndoorTolerance)
        {
            points.RemoveRange(first + 1, last - first - 1);
            return first + 1;
        }

        var middle = Straighten(points, first, farthest);
        return Straighten(points, middle, last - (farthest - middle));
    }

    /// <summary>
    /// Gives the points of a route their height
    /// </summary>
    private List<JVector> Place(List<Waypoint> points, JVector start, bool startsOnGround, bool followGround)
    {
        var result = new List<JVector>(points.Count);
        var (before, wasOnGround) = (start, startsOnGround);
        foreach (var point in points)
        {
            var place = point.IsIndoor ? point.Place : Stand(point.Place, before.Z);
            if (followGround && wasOnGround && !point.IsIndoor)
                AddSlopes(result, before, place);
            result.Add(place);
            (before, wasOnGround) = (place, !point.IsIndoor);
        }

        return result;
    }

    private JVector Stand(JVector place, float nearZ)
    {
        return new JVector(place.X, place.Y, template.Floor?.GetFloor(place.X, place.Y, nearZ) ?? nearZ);
    }

    /// <summary>
    /// Adds the places between two points where the ground lies well above or below the straight slope
    /// </summary>
    private void AddSlopes(List<JVector> result, JVector from, JVector to)
    {
        var steps = Math.Min(64, (int)(NavSearch.Flat(from, to) / 2f));
        if (steps < 2)
            return;

        Span<float> heights = stackalloc float[steps + 1];
        heights[0] = from.Z;
        heights[steps] = to.Z;
        for (var i = 1; i < steps; i++)
            heights[i] = Terrain(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps);
        Split(heights, 0, steps);

        void Split(Span<float> ground, int first, int last)
        {
            var (farthest, distance) = (first, SlopeTolerance);
            for (var i = first + 1; i < last; i++)
            {
                var off = MathF.Abs(ground[i] - ground[first] - (ground[last] - ground[first]) * (i - first) / (last - first));

                // Far off is no slope but a cave below or a bridge above the ground
                if (off > distance && off < 30f)
                    (farthest, distance) = (i, off);
            }

            if (farthest == first)
                return;

            Split(ground, first, farthest);
            result.Add(new JVector(from.X + (to.X - from.X) * farthest / steps, from.Y + (to.Y - from.Y) * farthest / steps, ground[farthest]));
            Split(ground, farthest, last);
        }
    }

    #endregion
}
