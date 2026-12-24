using AAEmu.Game.Core.Managers;

namespace AAEmu.UnitTests.Game.Core.Managers;

public class StepTimesTests
{
    [Test]
    public async Task Busiest_BeforeTheFirstFullMinute_SaysSo()
    {
        var times = new StepTimes();
        times.Add("flee", 5);

        await Assert.That(times.Busiest(3)).IsEqualTo("not measured yet");
        await Assert.That(times.LastMinute()).IsEmpty();
    }

    [Test]
    public async Task Busiest_SeveralSteps_NamesThemByTheirTotalTime()
    {
        var times = new StepTimes();
        times.Add("chat", 1);
        times.Add("flee", 4);
        times.Add("fight", 10);
        times.Add("fight", 5);
        times.Turn();

        await Assert.That(times.Busiest(2)).IsEqualTo("fight 75% (longest 10 ms), flee 20% (longest 4 ms)");
    }

    [Test]
    public async Task LastMinute_WhileTheNextOneRuns_StaysTheFullOne()
    {
        var times = new StepTimes();
        times.Add("fight", 10);
        times.Add("fight", 2);
        times.Turn();
        times.Add("flee", 4);

        var minute = times.LastMinute();

        await Assert.That(minute).HasCount().EqualTo(1);
        await Assert.That(minute["fight"]).IsEqualTo((12d, 10d, 2));
    }
}
