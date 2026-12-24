using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.UnitTests.Game.Models.Game.World;

public class RegionTests
{
    private static Region Create() => new(null, 0, 0, 0);

    private static Npc CreateNpc(uint objId) => new() { ObjId = objId, Transform = null };

    private static List<uint> Ids(Region region, uint exclude) => region.GetList(new List<Npc>(), exclude).ConvertAll(npc => npc.ObjId);

    [Test]
    public async Task GetList_AfterAddAndRemove_HoldsWhatIsLeft()
    {
        var region = Create();
        var (first, second, third) = (CreateNpc(1), CreateNpc(2), CreateNpc(3));
        region.AddObject(first);
        region.AddObject(second);
        region.AddObject(third);

        region.RemoveObject(second);

        await Assert.That(Ids(region, 0)).IsEquivalentTo([1u, 3u]);
        await Assert.That(Ids(region, 1)).IsEquivalentTo([3u]);
    }

    [Test]
    public async Task RemoveObject_NotInTheRegion_LeavesTheOthers()
    {
        var region = Create();
        var npc = CreateNpc(1);
        region.AddObject(npc);

        region.RemoveObject(CreateNpc(2));

        await Assert.That(Ids(region, 0)).IsEquivalentTo([1u]);
    }

    [Test]
    public async Task GetList_WhileOthersComeAndGo_AlwaysSeesTheOnesThatStay()
    {
        var region = Create();
        for (var id = 1u; id <= 20; id++)
            region.AddObject(CreateNpc(id));

        using var stop = new CancellationTokenSource();
        var changes = Enumerable.Range(0, 3).Select(worker => Task.Run(() =>
        {
            for (var i = 0; !stop.IsCancellationRequested; i++)
            {
                var visitor = CreateNpc((uint)(1000 * (worker + 1) + i % 50));
                region.AddObject(visitor);
                region.RemoveObject(visitor);
            }
        })).ToArray();

        var missing = 0;
        for (var i = 0; i < 5000; i++)
        {
            if (region.GetList(new List<Npc>(), 0).Count(npc => npc.ObjId <= 20) != 20)
                missing++;
        }

        await stop.CancelAsync();
        await Task.WhenAll(changes);

        await Assert.That(missing).IsEqualTo(0);
        await Assert.That(region.GetList(new List<Npc>(), 0).Count).IsEqualTo(20);
    }

    [Test]
    [Arguments(0, 0, true)]
    [Arguments(2, 2, true)]
    [Arguments(3, 0, false)]
    [Arguments(0, 3, false)]
    public async Task IsNeighborOf_UpToTwoRegionsAway_IsTrue(int x, int y, bool expected)
    {
        await Assert.That(Create().IsNeighborOf(new Region(null, x, y, 0))).IsEqualTo(expected);
    }
}
