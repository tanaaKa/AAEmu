using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World;

namespace AAEmu.UnitTests.Game.Core.Managers;

public class MateManagerTests
{
    [Test]
    public async Task SpawnCalledMate_SentAwayMeanwhile_DoesNotAppear()
    {
        var manager = new MateManager(new WorldInstance(new WorldTemplate(), 1, true, 0));
        var mate = new Mate { OwnerId = 5 };

        manager.SpawnCalledMate(mate);

        await Assert.That(mate.IsVisible).IsFalse();
    }
}
