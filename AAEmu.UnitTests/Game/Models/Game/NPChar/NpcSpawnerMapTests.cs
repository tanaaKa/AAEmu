using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World.Transform;

namespace AAEmu.UnitTests.Game.Models.Game.NPChar;

public class NpcSpawnerMapTests
{
    private static NpcSpawner Spawner(float x, float y, float radius)
    {
        return new NpcSpawner { Position = new WorldSpawnPosition { X = x, Y = y }, Template = new NpcSpawnerTemplate { TestRadiusPc = radius } };
    }

    [Test]
    public async Task CellOf_BelowZero_IsItsOwnCell()
    {
        await Assert.That(NpcSpawnerMap.CellOf(255f, 256f)).IsEqualTo((0, 1));
        await Assert.That(NpcSpawnerMap.CellOf(-1f, 0f)).IsEqualTo((-1, 0));
    }

    [Test]
    public async Task Near_PlayerInACell_FindsEverySpawnerThatReachesIt()
    {
        var here = Spawner(100f, 100f, 3f);
        var nextDoor = Spawner(400f, 100f, 3f);
        var tooFar = Spawner(500f, 100f, 3f);
        var farButWide = Spawner(1200f, 100f, 20f);
        var map = new NpcSpawnerMap([here, nextDoor, tooFar, farButWide]);

        var near = map.Near([(0, 0)]);

        await Assert.That(near).IsEquivalentTo(new[] { here, nextDoor, farButWide });
    }

    [Test]
    public async Task Near_PlayersInSeveralCells_ListsASpawnerOnce()
    {
        var map = new NpcSpawnerMap([Spawner(250f, 100f, 3f)]);

        await Assert.That(map.Near([(0, 0), (1, 0), (1, 0)]).Count).IsEqualTo(1);
        await Assert.That(map.Near([]).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Near_SpawnerWithoutAPlace_IsLeftOut()
    {
        var map = new NpcSpawnerMap([new NpcSpawner { Template = new NpcSpawnerTemplate() }, null]);

        await Assert.That(map.Near([(0, 0)]).Count).IsEqualTo(0);
    }
}
