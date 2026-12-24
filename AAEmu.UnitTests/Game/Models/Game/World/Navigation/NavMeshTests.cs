using AAEmu.Game.Models.CryEngine.Entities;
using AAEmu.Game.Models.CryEngine.Loaders;
using AAEmu.Game.Models.CryEngine.Readers;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.World.Navigation;

public class NavMeshTests
{
    private const byte Closed = 0x10;

    [Test]
    public async Task FindTriangle_AnyPlace_ReturnsTheOneItLiesIn()
    {
        var scene = new Scene();
        var block = scene.AddSquare(0, 0, 14, (_, _) => false, new Random(5)).Nav;

        var random = new Random(6);
        for (var i = 0; i < 3000; i++)
        {
            var place = new JVector(random.NextSingle() * 256f, random.NextSingle() * 256f, 0f);
            var triangle = block.FindTriangle(place.X, place.Y);

            await Assert.That(triangle).IsGreaterThanOrEqualTo(0);
            await Assert.That(block.Contains(triangle, place.X, place.Y)).IsTrue();
        }

        await Assert.That(block.FindTriangle(300f, 100f)).IsEqualTo(-1);
    }

    [Test]
    public async Task Find_NothingInTheWay_ReturnsStraight()
    {
        var scene = new Scene();
        scene.AddSquare(0, 0, 16, (x, y) => x == 8 && y > 4);

        var route = scene.Mesh.Find(new JVector(10f, 10f, 0f), new JVector(240f, 20f, 0f));

        await Assert.That(route.Kind).IsEqualTo(NavRouteKind.Straight);
        await Assert.That(route.Points.Count).IsEqualTo(1);
        await Assert.That(route.Points[0]).IsEqualTo(new JVector(240f, 20f, 0f));
    }

    [Test]
    public async Task Find_WallInTheWay_TurnsAtItsCornersOnly()
    {
        var scene = new Scene();
        scene.AddSquare(0, 0, 16, (x, y) => x == 8 && y > 4);
        var (start, goal) = (new JVector(100f, 200f, 0f), new JVector(180f, 200f, 0f));

        var route = scene.Mesh.Find(start, goal);

        // The wall covers x from 128 to 144 and begins at y 80
        var shortest = (new JVector(128f, 80f, 0f) - start).Length() + 16f + (goal - new JVector(144f, 80f, 0f)).Length();
        await Assert.That(route.Kind).IsEqualTo(NavRouteKind.Complete);
        await Assert.That(route.Points.Count).IsEqualTo(3);
        await Assert.That(route.Points[^1]).IsEqualTo(goal);
        await Assert.That(Length(start, route)).IsBetween(shortest - 0.1f, shortest + 2f);
        await Assert.That(scene.IsClear(start, route)).IsTrue();
    }

    [Test]
    public async Task Find_GoalOnClosedGround_EndsAtTheGoal()
    {
        var scene = new Scene();
        scene.AddSquare(0, 0, 16, (x, y) => x == 8 && y > 4);
        var (start, goal) = (new JVector(100f, 40f, 0f), new JVector(136f, 200f, 0f));

        var route = scene.Mesh.Find(start, goal);

        await Assert.That(route.Kind).IsNotEqualTo(NavRouteKind.Partial);
        await Assert.That(route.Points[^1]).IsEqualTo(goal);
    }

    [Test]
    public async Task Find_StartOnClosedGround_LeavesIt()
    {
        var scene = new Scene();
        scene.AddSquare(0, 0, 16, (x, y) => x == 8 && y > 4);
        var (start, goal) = (new JVector(130f, 200f, 0f), new JVector(20f, 200f, 0f));

        var route = scene.Mesh.Find(start, goal);

        await Assert.That(route.Kind).IsEqualTo(NavRouteKind.Straight);
    }

    [Test]
    public async Task Find_GoalWalledIn_EndsNearIt()
    {
        var scene = new Scene();
        scene.AddSquare(0, 0, 16, (x, y) => x is >= 7 and <= 9 && y is >= 7 and <= 9 && (x, y) != (8, 8));
        var (start, goal) = (new JVector(20f, 20f, 0f), new JVector(136f, 136f, 0f));

        var route = scene.Mesh.Find(start, goal);

        await Assert.That(route.Kind).IsEqualTo(NavRouteKind.Partial);
        await Assert.That((route.Points[^1] - goal).Length()).IsLessThan(40f);
        await Assert.That(scene.IsClear(start, route)).IsTrue();
    }

    [Test]
    public async Task Find_NextSquareCutDifferently_CrossesOver()
    {
        var scene = new Scene();
        scene.AddSquare(0, 0, 16, (_, _) => false);
        scene.AddSquare(1, 0, 11, (x, y) => x == 3 && y > 2);
        var (start, open, behindWall) = (new JVector(200f, 200f, 0f), new JVector(300f, 230f, 0f), new JVector(400f, 200f, 0f));

        var straight = scene.Mesh.Find(start, open);
        var back = scene.Mesh.Find(open, start);
        var around = scene.Mesh.Find(start, behindWall);

        await Assert.That(straight.Kind).IsEqualTo(NavRouteKind.Straight);
        await Assert.That(back.Kind).IsEqualTo(NavRouteKind.Straight);
        await Assert.That(around.Kind).IsEqualTo(NavRouteKind.Complete);
        await Assert.That(around.Points[^1]).IsEqualTo(behindWall);
        await Assert.That(scene.IsClear(start, around)).IsTrue();
    }

    [Test]
    public async Task Find_SquareNotLoaded_ReturnsNoData()
    {
        var scene = new Scene();
        scene.AddSquare(0, 0, 16, (_, _) => false);

        var route = scene.Mesh.Find(new JVector(200f, 200f, 0f), new JVector(-20f, 200f, 0f));

        await Assert.That(route.Kind).IsEqualTo(NavRouteKind.NoData);
    }

    [Test]
    public async Task Find_GoalIndoors_GoesInThroughTheDoor()
    {
        // A house with the door in the north, the goal stands in its far corner
        var scene = new Scene();
        JVector[] inside = [new(136f, 158f, 0f), new(136f, 154f, 0f), new(136f, 150f, 0f), new(132f, 150f, 0f)];
        var loader = scene.AddSquare(0, 0, 16, (x, y) => x == 8 && y is 8 or 9, indoor: inside, door: new JVector(136f, 164f, 0f));
        var (start, goal) = (new JVector(136f, 20f, 0f), new JVector(131f, 150f, 0f));

        var route = scene.Mesh.Find(start, goal);

        await Assert.That(loader.Nav.IndoorEnd - loader.Nav.GroundCount).IsEqualTo(4);
        await Assert.That(route.Kind).IsEqualTo(NavRouteKind.Complete);
        await Assert.That(route.Points[^1]).IsEqualTo(goal);
        await Assert.That(route.Points.Any(point => point.Y > 160f)).IsTrue();
        await Assert.That(route.Points.Any(point => (point - inside[2]).Length() < 1f)).IsTrue();
    }

    [Test]
    public async Task Find_BuildingOnTheEdgeOfTwoSquares_GoesOnInTheNextOne()
    {
        // Stairs in one square lead up to a platform, both squares know the two points at their common edge
        var scene = new Scene();
        JVector[] shared = [new(104f, 254f, 40f), new(104f, 258f, 40f)];
        JVector[] stairs = [new(100f, 240f, 0f), new(100f, 245f, 20f), new(100f, 250f, 40f), .. shared];
        JVector[] platform = [.. shared, new(110f, 262f, 40f), new(120f, 262f, 40f)];
        scene.AddSquare(0, 0, 16, (_, _) => false, indoor: stairs, door: new JVector(100f, 236f, 0f));
        scene.AddSquare(0, 1, 16, (_, _) => true, indoor: platform);
        var (ground, goal) = (new JVector(100f, 200f, 0f), platform[^1]);

        var up = scene.Mesh.Find(ground, goal);
        var down = scene.Mesh.Find(goal, ground);

        await Assert.That(up.Kind).IsEqualTo(NavRouteKind.Complete);
        await Assert.That(up.Points[^1]).IsEqualTo(goal);
        await Assert.That(up.Points.Any(point => (point - stairs[2]).Length() < 1f)).IsTrue();
        await Assert.That(up.Points.Zip(up.Points.Skip(1)).All(step => (step.First - step.Second).Length() > 0.5f)).IsTrue();
        await Assert.That(down.Kind).IsEqualTo(NavRouteKind.Complete);
        await Assert.That(down.Points[^1]).IsEqualTo(ground);
    }

    [Test]
    public async Task Find_HillBehindTheCorner_AddsPointsWhereTheGroundRises()
    {
        var scene = new Scene((x, y) => y < 80f ? 0f : (y - 80f) * 0.5f * (y < 140f ? 1f : 0f) + (y >= 140f ? 30f : 0f));
        scene.AddSquare(0, 0, 16, (x, y) => x == 8 && y > 4);
        var (start, goal) = (new JVector(100f, 60f, 0f), new JVector(180f, 200f, 30f));

        var route = scene.Mesh.Find(start, goal, followGround: true);

        // The slope begins at the end of the wall and ends 60 meters further north
        await Assert.That(route.Kind).IsEqualTo(NavRouteKind.Complete);
        await Assert.That(route.Points.Any(point => point.Y is > 138f and < 143f && MathF.Abs(point.Z - 30f) < 1f)).IsTrue();
    }

    [Test]
    public async Task Find_RandomObstacles_FindsAWayWhenThereIsOneAndNeverCutsThrough()
    {
        for (var seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            const int Cells = 20;
            var closed = new bool[Cells, Cells];
            foreach (ref var cell in System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref closed[0, 0], closed.Length))
                cell = random.NextSingle() < 0.3f;

            var scene = new Scene();
            scene.AddSquare(0, 0, Cells, (x, y) => closed[x, y], random);
            for (var i = 0; i < 40; i++)
            {
                var (startCell, goalCell) = (RandomOpenCell(random, closed), RandomOpenCell(random, closed));
                var (start, goal) = (scene.MiddleOf(startCell), scene.MiddleOf(goalCell));
                var steps = CountSteps(closed, startCell, goalCell);

                // The search does not follow ways that are many times longer than the straight line
                if (steps * 256f / Cells > (goal - start).Length() * 4f + 60f)
                    continue;

                var route = scene.Mesh.Find(start, goal);

                await Assert.That(route.Kind == NavRouteKind.Partial).IsEqualTo(steps < 0);
                await Assert.That(scene.IsClear(start, route)).IsTrue();
                if (steps < 0)
                    continue;

                // Going from cell to cell is never shorter than the way pulled tight
                await Assert.That(route.Points[^1]).IsEqualTo(goal);
                await Assert.That(Length(start, route)).IsLessThanOrEqualTo(steps * 256f / Cells * 1.3f + 5f);
            }
        }
    }

    private static (int X, int Y) RandomOpenCell(Random random, bool[,] closed)
    {
        while (true)
        {
            var (x, y) = (random.Next(closed.GetLength(0)), random.Next(closed.GetLength(1)));
            if (!closed[x, y])
                return (x, y);
        }
    }

    /// <summary>
    /// Steps from cell to cell without going through a closed one, -1 when there is no way
    /// </summary>
    private static int CountSteps(bool[,] closed, (int X, int Y) start, (int X, int Y) goal)
    {
        var steps = new Dictionary<(int X, int Y), int> { [start] = 0 };
        var queue = new Queue<(int X, int Y)>([start]);
        while (queue.TryDequeue(out var cell))
        {
            if (cell == goal)
                return steps[cell];

            foreach (var next in new[] { (cell.X - 1, cell.Y), (cell.X + 1, cell.Y), (cell.X, cell.Y - 1), (cell.X, cell.Y + 1) })
            {
                var (x, y) = next;
                if (x < 0 || y < 0 || x >= closed.GetLength(0) || y >= closed.GetLength(1) || closed[x, y] || !steps.TryAdd(next, steps[cell] + 1))
                    continue;
                queue.Enqueue(next);
            }
        }

        return -1;
    }

    private static float Length(JVector start, NavRoute route)
    {
        var length = 0f;
        foreach (var point in route.Points)
        {
            length += (point - start).Length();
            start = point;
        }

        return length;
    }

    /// <summary>
    /// A world made of squares, each cut into cells of two triangles
    /// </summary>
    private sealed class Scene
    {
        private readonly WorldTemplate _template = new() { Name = "test_world" };
        private readonly List<(JVector A, JVector B, JVector C)> _closed = [];
        private readonly Dictionary<(int X, int Y), JVector> _middles = [];

        public NavMesh Mesh { get; }

        public Scene(Func<float, float, float> terrain = null)
        {
            Mesh = new NavMesh(_template, terrain ?? ((_, _) => 0f));
        }

        public JVector MiddleOf((int X, int Y) cell) => _middles[cell];

        /// <param name="squareX"></param>
        /// <param name="squareY"></param>
        /// <param name="cells">Number of cells along a side</param>
        /// <param name="isClosed">Which cells are inside of something</param>
        /// <param name="random">Moves the corners about and turns some triangles round when given</param>
        /// <param name="indoor">Points indoors, each linked to the next</param>
        /// <param name="door">The place outside that the first of them is linked to</param>
        public BaseBaiLoader AddSquare(int squareX, int squareY, int cells, Func<int, int, bool> isClosed, Random random = null,
            JVector[] indoor = null, JVector door = default)
        {
            var net = new NetMissionReader(Stream.Null, 0);
            var vertices = new VertexMissionReader(Stream.Null, 0);
            var size = 256f / cells;
            for (var y = 0; y <= cells; y++)
            {
                for (var x = 0; x <= cells; x++)
                {
                    var moveX = random == null || x == 0 || x == cells ? 0f : (random.NextSingle() - 0.5f) * size * 0.4f;
                    var moveY = random == null || y == 0 || y == cells ? 0f : (random.NextSingle() - 0.5f) * size * 0.4f;
                    vertices.ObstacleDataDescriptorList.Add(new ObstacleDataDescriptor(0)
                    {
                        Pos = new JVector(squareX * 256f + x * size + moveX, squareY * 256f + y * size + moveY, 0f)
                    });
                }
            }

            JVector Corner(int number) => vertices.ObstacleDataDescriptorList[number].Pos;

            var sides = new Dictionary<(int, int), List<NodeDescriptor>>();
            for (var y = 0; y < cells; y++)
            {
                for (var x = 0; x < cells; x++)
                {
                    var (a, b) = (y * (cells + 1) + x, y * (cells + 1) + x + 1);
                    var (c, d) = (b + cells + 1, a + cells + 1);
                    _middles[(x, y)] = (Corner(a) + Corner(c)) * 0.5f;
                    foreach (var corners in new[] { new[] { a, b, c }, [a, c, d] })
                    {
                        if (random?.Next(2) == 0)
                            (corners[1], corners[2]) = (corners[2], corners[1]);

                        var node = new NodeDescriptor(net)
                        {
                            Id = net.NodeDescriptorList.Count + 1,
                            Type = 2,
                            Obstacle = corners,
                            BitField0 = isClosed(x, y) ? Closed : (byte)0,
                            Pos = (Corner(corners[0]) + Corner(corners[1]) + Corner(corners[2])) * (1f / 3f)
                        };
                        net.NodeDescriptorList.TryAdd(node.Id, node);
                        if (node.BitField0 != 0)
                            _closed.Add((Corner(a), Corner(corners.Contains(b) ? b : c), Corner(corners.Contains(b) ? c : d)));

                        for (var i = 0; i < 3; i++)
                        {
                            var (from, to) = (corners[i], corners[(i + 1) % 3]);
                            var side = (Math.Min(from, to), Math.Max(from, to));
                            if (!sides.TryGetValue(side, out var nodes))
                                sides[side] = nodes = [];
                            nodes.Add(node);
                        }
                    }
                }
            }

            foreach (var ((from, to), nodes) in sides)
            {
                if (nodes.Count < 2)
                    continue;

                AddLink(nodes[0], nodes[1], from, to);
                AddLink(nodes[1], nodes[0], from, to);
            }

            var loader = new BaseBaiLoader(_template) { Square = (squareX, squareY) };
            if (indoor != null)
            {
                var before = net.NodeDescriptorList.Values.Where(node => node.BitField0 == 0).MinBy(node => (node.Pos - door).Length());
                foreach (var place in indoor)
                {
                    var node = new NodeDescriptor(net) { Id = net.NodeDescriptorList.Count + 1, Type = 4, Obstacle = [-1, -1, -1], Pos = place };
                    net.NodeDescriptorList.TryAdd(node.Id, node);
                    foreach (var (source, target) in new[] { (before, node), (node, before) })
                        net.LinkDescriptorList.Add(new LinkDescriptor(net) { SourceNodeDescriptor = source, TargetNodeDescriptor = target, MaxPassRadius = 2 });
                    before = node;
                }
            }

            loader.NetMissionReaders.Add(net);
            loader.VertexMissionReaders.Add(vertices);
            _template.PathBaiLoader[((uint)squareX, (uint)squareY)] = loader;
            return loader;

            void AddLink(NodeDescriptor source, NodeDescriptor target, int from, int to)
            {
                net.LinkDescriptorList.Add(new LinkDescriptor(net)
                {
                    SourceNodeDescriptor = source,
                    TargetNodeDescriptor = target,
                    StartIndex = (byte)Array.IndexOf(source.Obstacle, from),
                    EndIndex = (byte)Array.IndexOf(source.Obstacle, to),
                    EdgeCenter = (Corner(from) + Corner(to)) * 0.5f,
                    MaxPassRadius = target.BitField0 != 0 && source.BitField0 == 0 ? -1 : (Corner(from) - Corner(to)).Length() / 2
                });
            }
        }

        /// <summary>
        /// Whether a route stays out of all closed triangles
        /// </summary>
        public bool IsClear(JVector start, NavRoute route)
        {
            foreach (var point in route.Points)
            {
                var steps = (int)((point - start).Length() / 0.2f) + 1;
                for (var i = 0; i <= steps; i++)
                {
                    var place = start + (point - start) * ((float)i / steps);
                    if (_closed.Any(triangle => IsInside(triangle, place)))
                        return false;
                }

                start = point;
            }

            return true;
        }

        private static bool IsInside((JVector A, JVector B, JVector C) triangle, JVector place)
        {
            return IsLeft(triangle.A, triangle.B, place) && IsLeft(triangle.B, triangle.C, place) && IsLeft(triangle.C, triangle.A, place);

            // More than five centimeters inside, seen from this side
            static bool IsLeft(JVector a, JVector b, JVector place)
            {
                var (dx, dy) = (b.X - a.X, b.Y - a.Y);
                return (dx * (place.Y - a.Y) - dy * (place.X - a.X)) / MathF.Sqrt(dx * dx + dy * dy) > 0.05f;
            }
        }
    }
}
