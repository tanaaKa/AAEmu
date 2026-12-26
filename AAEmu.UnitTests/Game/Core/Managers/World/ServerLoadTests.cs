using AAEmu.Game.Core.Managers.World;

namespace AAEmu.UnitTests.Game.Core.Managers.World;

public class ServerLoadTests
{
    [Test]
    public async Task BusyShare_TwoReadings_GivesTheShareInUse()
    {
        await Assert.That(ServerLoad.BusyShare((100, 1000), (350, 2000))).IsEqualTo(0.75);
        await Assert.That(ServerLoad.BusyShare(default, (350, 2000))).IsEqualTo(-1);
        await Assert.That(ServerLoad.BusyShare((100, 1000), (100, 1000))).IsEqualTo(-1);
    }

    [Test]
    public async Task SystemTimes_OnWindows_CountsMoreThanTheIdleTime()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var (idle, total) = ServerLoad.SystemTimes();

        await Assert.That(idle).IsGreaterThan(0);
        await Assert.That(total).IsGreaterThan(idle);
    }

    [Test]
    public async Task Describe_AnotherProgramIsBusy_ShowsBothNumbers()
    {
        var line = ServerLoad.Describe(400, 172, 2.5, 8, 0.95, 40, 3);

        await Assert.That(line).IsEqualTo("Physics ran late 400 times in 10 seconds, up to 172 ms per step. This server used 2.5 of 8 processors and the whole computer 7.6, the garbage collector stopped it for 40 ms, 3 jobs were waiting");
    }

    [Test]
    public async Task IsServerToBlame_AnotherProgramIsBusy_IsFalse()
    {
        await Assert.That(ServerLoad.IsServerToBlame(6, 8, 0.9)).IsTrue();
        await Assert.That(ServerLoad.IsServerToBlame(1, 8, 0.9)).IsFalse();
        await Assert.That(ServerLoad.IsServerToBlame(1, 8, -1)).IsTrue();
    }
}
