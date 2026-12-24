using System.Numerics;

using AAEmu.Game.Models.Game.World;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.World;

public class FloorQueryTests
{
    [Test]
    public async Task QueryFloor_WhenLegacyAndGeoDataOn_UsesNavNodeHeight()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 210f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.Legacy);

        var hit = floor.QueryFloor(100f, 200f, 150f, FloorContext.Move);

        await Assert.That(hit.Z).IsEqualTo(210f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.LegacyNavNode);
        await Assert.That(hit.TerrainZ).IsEqualTo(133.8f);
        await Assert.That(hit.NavNodeZ).IsEqualTo(210f);
    }

    [Test]
    public async Task QueryFloor_WhenLegacyAndGeoReturnsZero_FallsBackToTerrain()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 0f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.Legacy);

        var hit = floor.QueryFloor(100f, 200f, 150f, FloorContext.Spawn);

        await Assert.That(hit.Z).IsEqualTo(133.8f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.Terrain);
    }

    [Test]
    public async Task QueryFloor_WhenLegacyAndGeoDataOff_UsesTerrain()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 210f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => false,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.Legacy);

        var hit = floor.QueryFloor(100f, 200f, 150f, FloorContext.Move);

        await Assert.That(hit.Z).IsEqualTo(133.8f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.Terrain);
    }

    [Test]
    public async Task GetFloor_MatchesLegacyWorldManagerPriority_ForFixedPoints()
    {
        var samples = new (JVector pos, float nav, float terrain, float expected)[]
        {
            (new JVector(10, 10, 100), 120f, 100f, 120f),
            (new JVector(20, 20, 100), 0f, 105.5f, 105.5f),
            (new JVector(30, 30, 100), 99.25f, 80f, 99.25f),
        };

        foreach (var (pos, nav, terrain, expected) in samples)
        {
            var floor = new FloorQuery(
                worldTemplate: null,
                geoHeight: _ => nav,
                terrainHeight: (_, _) => terrain,
                geoDataEnabled: () => true,
                heightMapsEnabled: () => true,
                floorPolicyMode: () => FloorPolicyMode.Legacy);

            var z = floor.GetFloor(pos.X, pos.Y, pos.Z, FloorContext.Debug);
            await Assert.That(z).IsEqualTo(expected);
        }
    }

    [Test]
    public async Task QueryFloor_WhenByZHint_OutdoorPrefersTerrainOverHighNav()
    {
        // #1425: nav vertex at 210 must not lift the unit; zHint near ground → terrain in window.
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 210f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, _) => null);

        var hit = floor.QueryFloor(100f, 200f, 134f, FloorContext.Move);

        await Assert.That(hit.Z).IsEqualTo(133.8f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.Terrain);
        await Assert.That(hit.NavNodeZ).IsEqualTo(210f);
        await Assert.That(hit.DeltaNav).IsGreaterThan(70f);
    }

    [Test]
    public async Task QueryFloor_WhenByZHint_OutdoorHealsFloaterTowardTerrain()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 210f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, _) => null);

        var hit = floor.QueryFloor(100f, 200f, 210f, FloorContext.Move);

        await Assert.That(hit.Z).IsEqualTo(133.8f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.Terrain);
    }

    [Test]
    public async Task QueryFloor_WhenByZHintAndNoTerrain_FallsBackToNavNode()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 210f,
            terrainHeight: (_, _) => 0f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, _) => null);

        var hit = floor.QueryFloor(100f, 200f, 150f, FloorContext.Move);

        await Assert.That(hit.Z).IsEqualTo(210f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.LegacyNavNode);
    }

    [Test]
    public async Task QueryFloor_WhenByZHint_CaveUsesNavSurfaceNearZHint()
    {
        // #1033 Ronbann-style: heightmap is the surface ~200m above; nav edge is the cave floor.
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 480f,
            terrainHeight: (_, _) => 479.2f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, zHint) => zHint is >= 280f and <= 310f ? 293.4f : null);

        var hit = floor.QueryFloor(10f, 10f, 294f, FloorContext.Move);

        await Assert.That(hit.Z).IsEqualTo(293.4f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.NavSurface);
        await Assert.That(hit.TerrainZ).IsEqualTo(479.2f);
    }

    [Test]
    public async Task QueryFloor_WhenByZHint_MultiFloorUsesNavSurfaceWithZHint()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 280f,
            terrainHeight: (_, _) => 100f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, zHint) => zHint >= 150f ? 151.2f : 100.5f);

        var upper = floor.QueryFloor(10f, 10f, 152f, FloorContext.Move);
        await Assert.That(upper.Z).IsEqualTo(151.2f);
        await Assert.That(upper.Provider).IsEqualTo(FloorProvider.NavSurface);

        var lower = floor.QueryFloor(10f, 10f, 101f, FloorContext.Move);
        await Assert.That(lower.Z).IsEqualTo(100.5f);
        await Assert.That(lower.Provider).IsEqualTo(FloorProvider.NavSurface);
    }

    [Test]
    public async Task QueryFloor_WhenByZHintAndNoSurface_FallsBackToTerrain()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 210f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, _) => null);

        var hit = floor.QueryFloor(10f, 10f, 140f, FloorContext.Move);
        await Assert.That(hit.Z).IsEqualTo(133.8f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.Terrain);
    }

    [Test]
    public async Task QueryFloor_WhenByZHint_OutdoorSkipsNavSurfaceSampler()
    {
        // Greptile P2 early-out: terrain near zHint and nav near terrain → injected sampler must not run.
        var sampled = false;
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 135f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, _) =>
            {
                sampled = true;
                return 999f;
            });

        var hit = floor.QueryFloor(10f, 10f, 134f, FloorContext.Move);

        await Assert.That(sampled).IsFalse();
        await Assert.That(hit.Z).IsEqualTo(133.8f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.Terrain);
    }

    [Test]
    public async Task CanSkipNavSurfaceOutdoor_CaveDoesNotSkip()
    {
        var skip = FloorQuery.CanSkipNavSurfaceOutdoor(terrainZ: 479f, navNodeZ: 293f, zHint: 294f);
        await Assert.That(skip).IsFalse();
    }

    [Test]
    public async Task FloorResolver_PicksCloserCandidateInsideVerticalWindow()
    {
        var hit = FloorResolver.Pick(
            zHint: 150f,
            terrainZ: 148f,
            navSurfaceZ: 156f,
            navNodeZ: 200f,
            verticalSep: 12f);

        await Assert.That(hit.Z).IsEqualTo(148f);
        await Assert.That(hit.Provider).IsEqualTo(FloorProvider.Terrain);
    }

    [Test]
    public async Task TryProjectOnEdgeXy_Midpoint_ReturnsHalfTAndLerpZ()
    {
        var a = new JVector(0, 0, 10);
        var b = new JVector(10, 0, 20);
        var ok = NavSurfaceSampler.TryProjectOnEdgeXy(5, 0, a, b, out var t, out var px, out var py, out var distSq);

        await Assert.That(ok).IsTrue();
        await Assert.That(t).IsEqualTo(0.5f);
        await Assert.That(px).IsEqualTo(5f);
        await Assert.That(py).IsEqualTo(0f);
        await Assert.That(distSq).IsEqualTo(0f);
        await Assert.That(a.Z + (b.Z - a.Z) * t).IsEqualTo(15f);
    }

    [Test]
    public async Task ApplyPathWaypointZ_UsesNavSurfaceNotRawVertexZ()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 200f,
            terrainHeight: (_, _) => 100f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (pos, _) =>
            {
                if (pos.X is >= 0f and <= 10f)
                    return 100f + pos.X * 10f;
                return null;
            });

        var rawPath = new[]
        {
            new JVector(0, 0, 100),
            new JVector(5, 0, 200),
            new JVector(10, 0, 200),
        };

        var adjusted = floor.ApplyPathWaypointZ(rawPath).ToArray();

        await Assert.That(adjusted.Length).IsEqualTo(3);
        await Assert.That(adjusted[0].Z).IsEqualTo(100f);
        await Assert.That(adjusted[1].Z).IsEqualTo(150f);
        await Assert.That(adjusted[2].Z).IsEqualTo(200f);
        await Assert.That(adjusted[1].X).IsEqualTo(5f);
    }

    [Test]
    public async Task ApplyPathWaypointZ_WhenNoSurface_KeepsOriginalZ()
    {
        var floor = new FloorQuery(
            worldTemplate: null,
            geoHeight: _ => 210f,
            terrainHeight: (_, _) => 133.8f,
            geoDataEnabled: () => true,
            heightMapsEnabled: () => true,
            floorPolicyMode: () => FloorPolicyMode.ByZHint,
            navSurfaceHeight: (_, _) => null);

        var raw = new[] { new JVector(1, 2, 55f), new JVector(3, 4, 66f) };
        var adjusted = floor.ApplyPathWaypointZ(raw).ToArray();

        await Assert.That(adjusted[0].Z).IsEqualTo(55f);
        await Assert.That(adjusted[1].Z).IsEqualTo(66f);
    }
}

public class NavEdgeSpatialIndexTests
{
    [Test]
    public async Task TryFindNearest_OnlyFindsEdgesInRadius()
    {
        JVector[] nodes = [new(0, 0, 10), new(8, 0, 10), new(200, 200, 12), new(210, 200, 12)];
        var index = new NavEdgeSpatialIndex(nodes, [(0, 1), (2, 3)], cellSize: 16f);

        var isNearFound = index.TryFindNearest(4f, 15f, 11f, 8f, 16f, out var z);
        var isFarFound = index.TryFindNearest(4f, 17f, 11f, 8f, 16f, out _);

        await Assert.That(isNearFound).IsTrue();
        await Assert.That(z).IsEqualTo(10f);
        await Assert.That(isFarFound).IsFalse();
    }

    [Test]
    public async Task TryFindNearest_MidEdgeProjection_MatchesSamplerMath()
    {
        JVector[] nodes = [new(0, 0, 100), new(10, 0, 200)];
        var index = new NavEdgeSpatialIndex(nodes, [(0, 1)], cellSize: 16f);

        var isFound = index.TryFindNearest(5f, 0f, 150f, 60f, 16f, out var z);

        await Assert.That(isFound).IsTrue();
        await Assert.That(z).IsEqualTo(150f);
    }

    [Test]
    public async Task TryFindNearest_RandomEdges_MatchesLookingAtAllOfThem()
    {
        var random = new Random(7);
        var nodes = Enumerable.Range(0, 600)
            .Select(_ => new JVector(random.NextSingle() * 300f - 20f, random.NextSingle() * 300f - 20f, random.NextSingle() * 30f))
            .ToArray();
        var edges = Enumerable.Range(0, 900)
            .Select(_ => (A: random.Next(nodes.Length), B: random.Next(nodes.Length)))
            .Where(edge => (nodes[edge.A] - nodes[edge.B]).Length() < 60f)
            .ToArray();
        var index = new NavEdgeSpatialIndex(nodes, edges);

        for (var i = 0; i < 2000; i++)
        {
            var (x, y, zHint) = (random.NextSingle() * 300f - 20f, random.NextSingle() * 300f - 20f, random.NextSingle() * 30f);
            float? expected = null;
            var nearestSq = 16f * 16f;
            foreach (var (a, b) in edges)
            {
                if (MathF.Abs(nodes[a].Z - zHint) > 8f && MathF.Abs(nodes[b].Z - zHint) > 8f)
                    continue;
                if (!NavSurfaceSampler.TryProjectOnEdgeXy(x, y, nodes[a], nodes[b], out var t, out _, out _, out var distSq) || distSq >= nearestSq)
                    continue;
                var z = NavSurfaceSampler.LerpEdgeZ(nodes[a], nodes[b], t);
                if (MathF.Abs(z - zHint) > 8f)
                    continue;
                nearestSq = distSq;
                expected = z;
            }

            float? found = index.TryFindNearest(x, y, zHint, 8f, 16f, out var foundZ) ? foundZ : null;
            await Assert.That(found).IsEqualTo(expected);
        }
    }
}
