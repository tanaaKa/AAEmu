using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;

namespace AAEmu.UnitTests.Game.Core.Managers;

public class SaveManagerTests
{
    [Test]
    public async Task Constructor_DoesNotCallDeps()
    {
        var mockTask = Mock.Of<ITaskManager>();
        var mockHousing = Mock.Of<IHousingManager>();
        var mockMail = Mock.Of<IMailManager>();
        var mockItem = Mock.Of<IItemManager>();
        var mockAuction = Mock.Of<IAuctionManager>();
        var mockCrime = Mock.Of<ICrimeManager>();
        var mockWorld = Mock.Of<IWorldManager>();

        var manager = new SaveManager(
            mockTask.Object,
            mockHousing.Object,
            mockMail.Object,
            mockItem.Object,
            mockAuction.Object,
            mockCrime.Object,
            mockWorld.Object);

        await Assert.That(manager).IsNotNull();
        Mock.VerifyNoOtherCalls(mockTask);
        Mock.VerifyNoOtherCalls(mockHousing);
        Mock.VerifyNoOtherCalls(mockMail);
        Mock.VerifyNoOtherCalls(mockItem);
        Mock.VerifyNoOtherCalls(mockAuction);
        Mock.VerifyNoOtherCalls(mockCrime);
        Mock.VerifyNoOtherCalls(mockWorld);
    }

    [Test]
    public async Task Describe_SeveralParts_NamesTheSlowestFirst()
    {
        var line = SaveManager.Describe(TimeSpan.FromMilliseconds(1250), 300, [("mails", 0.4), ("items", 400.2), ("characters", 800.6)]);

        await Assert.That(line).IsEqualTo("Saving 300 changes took 1250 ms, characters 801 ms, items 400 ms");
        await Assert.That(SaveManager.Describe(TimeSpan.FromMilliseconds(3), 0, [])).IsEqualTo("Saving 0 changes took 3 ms");
    }
}
