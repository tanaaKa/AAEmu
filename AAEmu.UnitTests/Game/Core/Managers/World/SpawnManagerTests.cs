using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.DoodadObj;

namespace AAEmu.UnitTests.Game.Core.Managers.World;

public class SpawnManagerTests
{
    [Test]
    public async Task AddPlayerDoodad_FromSeveralThreads_KeepsThemAll()
    {
        var manager = new SpawnManager(null);

        await Task.WhenAll(Enumerable.Range(1, 8).Select(owner => Task.Run(() =>
        {
            for (var i = 0; i < 500; i++)
            {
                var passing = new Doodad { OwnerId = 99 };
                manager.AddPlayerDoodad(passing);
                manager.AddPlayerDoodad(new Doodad { OwnerId = (uint)owner });
                _ = manager.GetPlayerDoodads((uint)owner);
                manager.RemovePlayerDoodad(passing);
            }
        })));

        await Assert.That(manager.GetAllPlayerDoodads().Count).IsEqualTo(4000);
        await Assert.That(manager.GetPlayerDoodads(3).Count).IsEqualTo(500);
        await Assert.That(manager.GetPlayerDoodads(99).Count).IsEqualTo(0);
    }
}
