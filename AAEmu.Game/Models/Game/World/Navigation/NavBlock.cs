using AAEmu.Game.Models.CryEngine.Entities;
using AAEmu.Game.Models.CryEngine.Loaders;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.World.Navigation;

/// <summary>
/// The navigation data of one loader in plain arrays. The ground is a mesh of triangles, places indoors are points
/// with links. Nothing changes once it is built, so any number of threads can read it at the same time.
/// </summary>
public sealed class NavBlock
{
    /// <summary>Length of a side of the squares the open world is cut into, in meters</summary>
    public const float Size = 256f;

    private const byte GroundType = 2;
    private const byte IndoorType = 4;
    private const int ForbiddenBits = 0x30;

    /// <summary>How far a triangle side may lie from the edge of the square to count as part of it, in meters</summary>
    private const float BorderTolerance = 0.5f;

    /// <summary>A walk over the mesh that takes more steps than this has lost its way</summary>
    private const int MaxSteps = 4096;

    /// <summary>What a triangle side has for a neighbour where the mesh ends</summary>
    internal const int Nothing = -1;
    internal const int WestBorder = -2;
    internal const int EastBorder = -3;
    internal const int SouthBorder = -4;
    internal const int NorthBorder = -5;

    /// <summary>
    /// One triangle side on the edge of the square
    /// </summary>
    /// <param name="Triangle">The triangle</param>
    /// <param name="Side">Which of its sides</param>
    /// <param name="From">Where the side begins, measured along the edge of the square</param>
    /// <param name="To">Where it ends</param>
    internal readonly record struct BorderSide(int Triangle, int Side, float From, float To);

    private static int s_lastId;

    private readonly PointTree _tree;
    private readonly BorderSide[][] _borders = [[], [], [], []];
    private int[] _hints = [];
    private int _hintsPerRow;
    private float _hintSize = 1f;
    private float _hintX;
    private float _hintY;

    internal int Id { get; } = Interlocked.Increment(ref s_lastId);

    /// <summary>Which square of the open world this is, null for the files of a whole dungeon zone</summary>
    public (int X, int Y)? Square { get; }

    /// <summary>Nodes before this one are triangles of the ground</summary>
    public int GroundCount { get; }

    /// <summary>Nodes from the triangles up to this one are points indoors that something leads to or from</summary>
    public int ReachableEnd { get; }

    /// <summary>Nodes from the triangles up to this one are points indoors</summary>
    public int IndoorEnd { get; }

    public int NodeCount => Nodes.Length;

    /// <summary>The place of every node</summary>
    internal JVector[] Nodes { get; }

    /// <summary>The places the triangles have their corners at</summary>
    internal JVector[] Corners { get; }

    /// <summary>Three corners to a triangle, counter-clockwise</summary>
    internal int[] Corner { get; }

    /// <summary>What lies across the three sides of a triangle, a side runs from the corner of the same number to the next</summary>
    internal int[] Neighbour { get; }

    /// <summary>Where the passable part of a side begins, as a share of its length</summary>
    internal float[] OpenFrom { get; }

    /// <summary>Where it ends, before its begin when the side is closed</summary>
    internal float[] OpenTo { get; }

    /// <summary>Triangles inside of rocks, walls and houses, which can be left but not entered</summary>
    internal bool[] Forbidden { get; }

    /// <summary>Corners that belong to something in the way, a tree or a wall</summary>
    internal bool[] IsHard { get; }

    /// <summary>The links of a node to and between points indoors begin here in the lists below</summary>
    internal int[] LinkStart { get; }

    internal int[] LinkTarget { get; }
    internal bool[] LinkIsOpen { get; }

    /// <param name="loader">The files</param>
    /// <param name="square">Which square of the open world they belong to</param>
    /// <param name="descriptors">The nodes of the files in the order they have here</param>
    public NavBlock(BaseBaiLoader loader, (int X, int Y)? square, out NodeDescriptor[] descriptors)
    {
        Square = square;

        // Triangles name their corners by the place in the corner file that belongs to their node file
        var corners = new List<JVector>();
        var cornerStart = new List<int>();
        foreach (var reader in loader.VertexMissionReaders)
        {
            cornerStart.Add(corners.Count);
            foreach (var corner in reader.ObstacleDataDescriptorList)
                corners.Add(corner.Pos);
        }

        Corners = [.. corners];

        var ground = new List<(NodeDescriptor Node, int CornerStart)>();
        var indoor = new List<NodeDescriptor>();
        var others = new List<NodeDescriptor>();
        for (var i = 0; i < loader.NetMissionReaders.Count; i++)
        {
            var first = loader.VertexMissionReaders.Count == loader.NetMissionReaders.Count ? cornerStart[i] : 0;
            foreach (var node in loader.NetMissionReaders[i].NodeDescriptorList.Values)
            {
                if (node.Type == GroundType && node.Obstacle.Length == 3 && node.Obstacle.All(o => o >= 0 && first + o < Corners.Length))
                    ground.Add((node, first));
                else if (node.Type == IndoorType)
                    indoor.Add(node);
                else
                    others.Add(node);
            }
        }

        var linked = new HashSet<NodeDescriptor>(ReferenceEqualityComparer.Instance);
        foreach (var link in loader.NetMissionReaders.SelectMany(net => net.LinkDescriptorList))
        {
            if (link.MaxPassRadius >= 0 && link.SourceNodeDescriptor != null && link.TargetNodeDescriptor != null)
            {
                linked.Add(link.SourceNodeDescriptor);
                linked.Add(link.TargetNodeDescriptor);
            }
        }

        GroundCount = ground.Count;
        ReachableEnd = ground.Count + indoor.Count(linked.Contains);
        IndoorEnd = ground.Count + indoor.Count;
        descriptors = [.. ground.Select(g => g.Node), .. indoor.Where(linked.Contains), .. indoor.Where(node => !linked.Contains(node)), .. others];
        Nodes = [.. descriptors.Select(d => d.Pos)];
        _tree = new PointTree([.. Nodes, .. Corners]);

        Corner = new int[GroundCount * 3];
        Neighbour = new int[GroundCount * 3];
        OpenFrom = new float[GroundCount * 3];
        OpenTo = new float[GroundCount * 3];
        Forbidden = new bool[GroundCount];
        Array.Fill(Neighbour, Nothing);
        Array.Fill(OpenFrom, 1f);

        for (var i = 0; i < GroundCount; i++)
        {
            var (node, first) = ground[i];
            for (var k = 0; k < 3; k++)
                Corner[i * 3 + k] = first + node.Obstacle[k];
            Forbidden[i] = (node.BitField0 & ForbiddenBits) != 0;
        }

        var places = new Dictionary<NodeDescriptor, int>(descriptors.Length, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < descriptors.Length; i++)
            places[descriptors[i]] = i;

        var links = new List<(int From, int To, bool IsOpen)>();
        foreach (var link in loader.NetMissionReaders.SelectMany(net => net.LinkDescriptorList))
        {
            if (link.SourceNodeDescriptor == null || link.TargetNodeDescriptor == null
                || !places.TryGetValue(link.SourceNodeDescriptor, out var from) || !places.TryGetValue(link.TargetNodeDescriptor, out var to))
                continue;

            // The files of a dungeon begin with a node that is no place, its one link leads across the whole map
            if (from >= IndoorEnd || to >= IndoorEnd)
                continue;

            if (from < GroundCount && to < GroundCount)
                LinkTriangles(from, to, link);
            else
                links.Add((from, to, link.MaxPassRadius >= 0));
        }

        TurnLeft();

        LinkStart = new int[Nodes.Length + 1];
        foreach (var link in links)
            LinkStart[link.From + 1]++;
        for (var i = 0; i < Nodes.Length; i++)
            LinkStart[i + 1] += LinkStart[i];

        LinkTarget = new int[links.Count];
        LinkIsOpen = new bool[links.Count];
        var next = LinkStart.ToArray();
        foreach (var (from, to, isOpen) in links)
        {
            var place = next[from]++;
            LinkTarget[place] = to;
            LinkIsOpen[place] = isOpen;
        }

        IsHard = new bool[Corners.Length];
        for (var i = 0; i < Neighbour.Length; i++)
        {
            var end = i / 3 * 3 + (i % 3 + 1) % 3;
            if (Neighbour[i] < 0)
                continue;
            if (OpenFrom[i] > 0.001f || Forbidden[i / 3])
                IsHard[Corner[i]] = true;
            if (OpenTo[i] < 0.999f || Forbidden[i / 3])
                IsHard[Corner[end]] = true;
        }

        FindBorders();
        PrepareHints();
    }

    /// <summary>
    /// Makes the corners of all triangles run counter-clockwise, in the files both directions occur
    /// </summary>
    private void TurnLeft()
    {
        // Some triangles are so thin that rounding decides which way they seem to turn. These follow their neighbours:
        // the side between two triangles runs one way in the first and the other way in the second.
        var isKnown = new bool[GroundCount];
        var queue = new Queue<int>();
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < GroundCount; i++)
            {
                if (isKnown[i])
                    continue;

                var (a, b, c) = (Corners[Corner[i * 3]], Corners[Corner[i * 3 + 1]], Corners[Corner[i * 3 + 2]]);
                var area = Cross(a, b, c);
                var longest = MathF.Max((b - a).Length(), MathF.Max((c - b).Length(), (a - c).Length()));
                if (pass == 0 && MathF.Abs(area) < longest * 0.02f)
                    continue;

                if (area < 0f)
                    Turn(i);
                isKnown[i] = true;
                queue.Enqueue(i);
                if (pass == 1)
                    Spread();
            }

            Spread();
        }

        void Spread()
        {
            while (queue.TryDequeue(out var triangle))
            {
                for (var side = 0; side < 3; side++)
                {
                    var next = Neighbour[triangle * 3 + side];
                    if (next < 0 || isKnown[next])
                        continue;

                    var (from, to) = (Corner[triangle * 3 + side], Corner[triangle * 3 + (side + 1) % 3]);
                    for (var k = 0; k < 3; k++)
                    {
                        if (Corner[next * 3 + k] != from || Corner[next * 3 + (k + 1) % 3] != to)
                            continue;
                        Turn(next);
                        break;
                    }

                    isKnown[next] = true;
                    queue.Enqueue(next);
                }
            }
        }

        // Swaps the last two corners, which makes the first side the last one and all of them run the other way
        void Turn(int triangle)
        {
            var (first, second, third) = (triangle * 3, triangle * 3 + 1, triangle * 3 + 2);
            (Corner[second], Corner[third]) = (Corner[third], Corner[second]);
            (Neighbour[first], Neighbour[third]) = (Neighbour[third], Neighbour[first]);
            (OpenFrom[first], OpenTo[first], OpenFrom[third], OpenTo[third]) = (1f - OpenTo[third], 1f - OpenFrom[third], 1f - OpenTo[first], 1f - OpenFrom[first]);
            (OpenFrom[second], OpenTo[second]) = (1f - OpenTo[second], 1f - OpenFrom[second]);
        }
    }

    private void LinkTriangles(int from, int to, LinkDescriptor link)
    {
        var (first, second) = ((int)link.StartIndex, (int)link.EndIndex);
        if (first > 2 || second > 2 || first == second)
            return;

        var side = (first + 1) % 3 == second ? first : second;
        var place = from * 3 + side;
        Neighbour[place] = to;

        // A radius below zero closes the side in this direction, otherwise it is half the width of the way through
        if (link.MaxPassRadius < 0)
            return;

        var a = Corners[Corner[place]];
        var b = Corners[Corner[from * 3 + (side + 1) % 3]];
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.001f)
            return;

        var middle = ((link.EdgeCenter.X - a.X) * dx + (link.EdgeCenter.Y - a.Y) * dy) / (length * length);
        var half = (float)link.MaxPassRadius / length;
        OpenFrom[place] = Math.Clamp(middle - half, 0f, 1f);
        OpenTo[place] = Math.Clamp(middle + half, 0f, 1f);
    }

    /// <summary>
    /// Notes the triangle sides along the edges of the square, where the mesh of the next square goes on
    /// </summary>
    private void FindBorders()
    {
        if (Square is not { } square)
            return;

        var (west, south) = (square.X * Size, square.Y * Size);
        var found = new List<BorderSide>[] { [], [], [], [] };
        for (var i = 0; i < Neighbour.Length; i++)
        {
            if (Neighbour[i] != Nothing)
                continue;

            var a = Corners[Corner[i]];
            var b = Corners[Corner[i / 3 * 3 + (i % 3 + 1) % 3]];
            var border = IsAt(a.X, b.X, west) ? WestBorder
                : IsAt(a.X, b.X, west + Size) ? EastBorder
                : IsAt(a.Y, b.Y, south) ? SouthBorder
                : IsAt(a.Y, b.Y, south + Size) ? NorthBorder : Nothing;
            if (border == Nothing)
                continue;

            Neighbour[i] = border;
            var (from, to) = border >= EastBorder ? (a.Y, b.Y) : (a.X, b.X);
            found[WestBorder - border].Add(new BorderSide(i / 3, i % 3, MathF.Min(from, to), MathF.Max(from, to)));
        }

        for (var i = 0; i < found.Length; i++)
            _borders[i] = [.. found[i].OrderBy(side => side.From)];

        static bool IsAt(float a, float b, float edge) => MathF.Abs(a - edge) <= BorderTolerance && MathF.Abs(b - edge) <= BorderTolerance;
    }

    /// <summary>
    /// The triangle sides along one edge of the square, in order
    /// </summary>
    internal ReadOnlySpan<BorderSide> Border(int border) => _borders[WestBorder - border];

    /// <summary>
    /// The edge of the next square that lies on an edge of this one
    /// </summary>
    internal static int Opposite(int border) => border switch
    {
        WestBorder => EastBorder,
        EastBorder => WestBorder,
        SouthBorder => NorthBorder,
        _ => SouthBorder
    };

    /// <summary>
    /// Finds a triangle to begin at for each square of a coarse grid, from there it is only a few steps to any place
    /// </summary>
    private void PrepareHints()
    {
        if (GroundCount == 0)
            return;

        if (Square is { } square)
        {
            _hintsPerRow = 32;
            (_hintX, _hintY, _hintSize) = (square.X * Size, square.Y * Size, Size / _hintsPerRow);
        }
        else
        {
            // The outermost triangles of a dungeon reach far beyond the map, only the small ones show where it is
            var (min, max) = (new JVector(float.MaxValue), new JVector(float.MinValue));
            for (var i = 0; i < GroundCount; i++)
            {
                var (a, b, c) = (Corners[Corner[i * 3]], Corners[Corner[i * 3 + 1]], Corners[Corner[i * 3 + 2]]);
                var (low, high) = (JVector.Min(a, JVector.Min(b, c)), JVector.Max(a, JVector.Max(b, c)));
                if (high.X - low.X > 300f || high.Y - low.Y > 300f)
                    continue;

                min = JVector.Min(min, low);
                max = JVector.Max(max, high);
            }

            if (min.X > max.X)
                (min, max) = (Corners[Corner[0]], Corners[Corner[0]] + new JVector(Size));

            _hintsPerRow = 64;
            (_hintX, _hintY, _hintSize) = (min.X, min.Y, MathF.Max(1f, MathF.Max(max.X - min.X, max.Y - min.Y) / _hintsPerRow));
        }

        _hints = new int[_hintsPerRow * _hintsPerRow];
        var last = 0;
        for (var i = 0; i < _hints.Length; i++)
        {
            var x = _hintX + (i % _hintsPerRow + 0.5f) * _hintSize;
            var y = _hintY + (i / _hintsPerRow + 0.5f) * _hintSize;
            var triangle = WalkTo(i % _hintsPerRow == 0 && i > 0 ? _hints[i - _hintsPerRow] : last, x, y);
            _hints[i] = last = triangle >= 0 ? triangle : Math.Max(0, Scan(x, y));
        }
    }

    /// <summary>
    /// The triangle a place lies in, seen from above
    /// </summary>
    /// <returns>-1 outside of the mesh</returns>
    public int FindTriangle(float x, float y)
    {
        if (GroundCount == 0)
            return -1;

        var column = Math.Clamp((int)((x - _hintX) / _hintSize), 0, _hintsPerRow - 1);
        var row = Math.Clamp((int)((y - _hintY) / _hintSize), 0, _hintsPerRow - 1);
        var triangle = WalkTo(_hints[row * _hintsPerRow + column], x, y);
        return triangle >= 0 ? triangle : Scan(x, y);
    }

    /// <summary>
    /// Follows the straight line from the middle of a triangle to a place, from one triangle to the next
    /// </summary>
    private int WalkTo(int triangle, float x, float y)
    {
        var start = Middle(triangle);
        var (dx, dy) = (x - start.X, y - start.Y);
        var side = FirstSide(triangle, start.X, start.Y, dx, dy);
        for (var steps = 0; side >= 0 && steps < MaxSteps && IsBeyond(triangle, side, x, y); steps++)
        {
            var next = Neighbour[triangle * 3 + side];
            if (next < 0)
                return -1;

            var entry = SideTo(next, triangle);
            if (entry < 0)
                return -1;

            side = NextSide(next, entry, start.X, start.Y, dx, dy);
            triangle = next;
        }

        return Contains(triangle, x, y) ? triangle : -1;
    }

    private int Scan(float x, float y)
    {
        for (var i = 0; i < GroundCount; i++)
        {
            if (Contains(i, x, y))
                return i;
        }

        return -1;
    }

    internal bool Contains(int triangle, float x, float y)
    {
        for (var side = 0; side < 3; side++)
        {
            var a = Corners[Corner[triangle * 3 + side]];
            var b = Corners[Corner[triangle * 3 + (side + 1) % 3]];
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);

            // A hair outside still counts, a place on a side belongs to both triangles
            if (dx * (y - a.Y) - dy * (x - a.X) < -0.01f * (MathF.Abs(dx) + MathF.Abs(dy)) - 0.0001f)
                return false;
        }

        return true;
    }

    internal JVector Middle(int triangle)
    {
        return (Corners[Corner[triangle * 3]] + Corners[Corner[triangle * 3 + 1]] + Corners[Corner[triangle * 3 + 2]]) * (1f / 3f);
    }

    /// <summary>
    /// The place in a triangle that is nearest to another one
    /// </summary>
    internal JVector Closest(int triangle, JVector place)
    {
        if (Contains(triangle, place.X, place.Y))
            return place;

        var (best, bestSquared) = (Middle(triangle), float.MaxValue);
        for (var side = 0; side < 3; side++)
        {
            var a = Corners[Corner[triangle * 3 + side]];
            var b = Corners[Corner[triangle * 3 + (side + 1) % 3]];
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var squared = dx * dx + dy * dy;
            var share = squared > 0.0001f ? Math.Clamp(((place.X - a.X) * dx + (place.Y - a.Y) * dy) / squared, 0f, 1f) : 0f;
            var candidate = a + (b - a) * share;
            var (offX, offY) = (candidate.X - place.X, candidate.Y - place.Y);
            if (offX * offX + offY * offY < bestSquared)
                (best, bestSquared) = (candidate, offX * offX + offY * offY);
        }

        return best;
    }

    /// <summary>
    /// The side through which a line leaves the triangle it begins in, -1 for a line without a direction
    /// </summary>
    internal int FirstSide(int triangle, float x, float y, float dx, float dy)
    {
        for (var side = 0; side < 3; side++)
        {
            var right = Corners[Corner[triangle * 3 + side]];
            var left = Corners[Corner[triangle * 3 + (side + 1) % 3]];
            if (dx * (right.Y - y) - dy * (right.X - x) <= 0f && dx * (left.Y - y) - dy * (left.X - x) > 0f)
                return side;
        }

        return -1;
    }

    /// <summary>
    /// The side through which a line leaves a triangle that it came into through another side
    /// </summary>
    internal int NextSide(int triangle, int entry, float x, float y, float dx, float dy)
    {
        var across = Corners[Corner[triangle * 3 + (entry + 2) % 3]];
        return dx * (across.Y - y) - dy * (across.X - x) > 0f ? (entry + 1) % 3 : (entry + 2) % 3;
    }

    /// <summary>
    /// Whether a place lies across a side of a triangle
    /// </summary>
    internal bool IsBeyond(int triangle, int side, float x, float y)
    {
        var a = Corners[Corner[triangle * 3 + side]];
        var b = Corners[Corner[triangle * 3 + (side + 1) % 3]];
        return (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X) < 0f;
    }

    /// <summary>
    /// The side of a triangle that a neighbour lies across
    /// </summary>
    internal int SideTo(int triangle, int neighbour)
    {
        for (var side = 0; side < 3; side++)
        {
            if (Neighbour[triangle * 3 + side] == neighbour)
                return side;
        }

        return -1;
    }

    /// <summary>
    /// The point indoors nearest to a position, leaving out those that nothing leads to
    /// </summary>
    /// <returns>-1 when there is none within the distance</returns>
    internal int NearestIndoor(JVector position, float maxDistance)
    {
        return ReachableEnd == GroundCount ? -1 : _tree.Nearest(position, maxDistance, GroundCount, ReachableEnd);
    }

    /// <summary>
    /// The number of the node nearest to a position
    /// </summary>
    /// <returns>-1 when the files held no nodes</returns>
    internal int NearestNode(JVector position)
    {
        return NodeCount == 0 ? -1 : _tree.Nearest(position, endId: NodeCount);
    }

    /// <summary>
    /// The place of the node nearest to a position, null when the files held no nodes
    /// </summary>
    public JVector? NearestNodePlace(JVector position)
    {
        var node = NearestNode(position);
        return node < 0 ? null : Nodes[node];
    }

    /// <summary>
    /// The node or triangle corner nearest to a position, null when the files held neither
    /// </summary>
    public JVector? NearestPlace(JVector position)
    {
        var place = _tree.Nearest(position);
        return place < 0 ? null : place < NodeCount ? Nodes[place] : Corners[place - NodeCount];
    }

    /// <summary>
    /// Every pair of linked nodes once, open or not
    /// </summary>
    internal IEnumerable<(int A, int B)> LinkedPairs()
    {
        for (var i = 0; i < Neighbour.Length; i++)
        {
            if (Neighbour[i] > i / 3)
                yield return (i / 3, Neighbour[i]);
        }

        for (var i = 0; i < Nodes.Length; i++)
        {
            for (var link = LinkStart[i]; link < LinkStart[i + 1]; link++)
            {
                if (LinkTarget[link] > i)
                    yield return (i, LinkTarget[link]);
            }
        }
    }

    private static float Cross(JVector a, JVector b, JVector c)
    {
        return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }
}
