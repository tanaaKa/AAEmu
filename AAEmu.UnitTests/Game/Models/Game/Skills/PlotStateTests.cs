using System.Diagnostics;
using AAEmu.Game.Models.Game.Skills.Plots.Tree;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

public class PlotStateTests
{
    private static PlotState Create() => new(null, null, null, null, null, null);

    [Test]
    public async Task WaitAsync_NobodyStopsThePlot_WaitsTheWholeTime()
    {
        var watch = Stopwatch.StartNew();

        await Create().WaitAsync(100);

        await Assert.That(watch.ElapsedMilliseconds).IsGreaterThanOrEqualTo(80);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task WaitAsync_PlotIsStopped_EndsAtOnce(bool isCancelled)
    {
        var state = Create();
        var waiting = state.WaitAsync(30000);

        if (isCancelled)
            state.RequestCancellation();
        else
            state.FinishChanneling();

        await waiting.WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.That(state.CancellationRequested()).IsEqualTo(isCancelled);
        await Assert.That(state.ChannelingFinishRequested()).IsEqualTo(!isCancelled);
    }
}
