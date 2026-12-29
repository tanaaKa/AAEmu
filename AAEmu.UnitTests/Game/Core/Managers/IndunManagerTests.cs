using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Indun;

namespace AAEmu.UnitTests.Game.Core.Managers;

public class IndunManagerTests
{
    [Test]
    public void Initialize_SubscribesToTickManager()
    {
        var mockTick = Mock.Of<ITickManager>();
        mockTick.OnTick.Returns(new TickManager.TickEventHandler());
        var manager = new IndunManager(mockTick.Object, Mock.Of<IWorldManager>().Object, Mock.Of<IZoneManager>().Object, Mock.Of<ITeamManager>().Object);
        manager.Initialize();

        mockTick.OnTick.WasCalled(Times.Once);
    }

    [Test]
    public async Task ClearEntryHistory_LimitReached_OnlyThatPlayerMayEnterAgain()
    {
        var manager = new IndunManager(Mock.Of<ITickManager>().Object, Mock.Of<IWorldManager>().Object, Mock.Of<IZoneManager>().Object, Mock.Of<ITeamManager>().Object);
        var zone = new IndunZone { ZoneGroupId = 50, EnterCount = 1 };
        manager.AddEntry(1, 50);
        manager.AddEntry(2, 50);

        manager.ClearEntryHistory(1);

        await Assert.That(manager.CheckEntryAttemptCount(1, 50, zone)).IsTrue();
        await Assert.That(manager.CheckEntryAttemptCount(2, 50, zone)).IsFalse();
    }
}
