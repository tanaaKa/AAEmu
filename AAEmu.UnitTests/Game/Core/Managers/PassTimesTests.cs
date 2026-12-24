using AAEmu.Game.Core.Managers;

namespace AAEmu.UnitTests.Game.Core.Managers;

public class PassTimesTests
{
    [Test]
    public async Task Mean_NothingNoted_IsZero()
    {
        var times = new PassTimes(100);

        await Assert.That(times.Mean).IsEqualTo(0);
        await Assert.That(times.Worst).IsEqualTo(0);
        await Assert.That(times.Late).IsEqualTo(0);
    }

    [Test]
    public async Task Late_PassesOverTheirTime_AreCounted()
    {
        var times = new PassTimes(100);
        foreach (var time in new[] { 10.0, 20.0, 150.0, 100.0 })
            times.Add(time);

        await Assert.That(times.Mean).IsEqualTo(70);
        await Assert.That(times.Worst).IsEqualTo(150);
        await Assert.That(times.Late).IsEqualTo(1);
    }

    [Test]
    public async Task Worst_LongerThanAMinuteAgo_IsForgotten()
    {
        var times = new PassTimes(100);
        times.Add(5000);
        for (var i = 0; i < 599; i++)
            times.Add(1);
        await Assert.That(times.Worst).IsEqualTo(5000);

        times.Add(1);

        await Assert.That(times.Worst).IsEqualTo(1);
        await Assert.That(times.Mean).IsEqualTo(1);
    }
}
