using AAEmu.Game.Models.Game.Skills.Plots.Tree;

namespace AAEmu.UnitTests.Game.Models.Game.Skills;

public class PlotTargetInfoTests
{
    [Test]
    public async Task RandomDistance_ManySpots_FillTheWholeArea()
    {
        var spots = Enumerable.Range(0, 4000).Select(_ => PlotTargetInfo.RandomDistance(7.5f)).ToList();

        await Assert.That(spots.Max()).IsLessThanOrEqualTo(7.5f);
        await Assert.That(spots.Min()).IsLessThan(1f);
        // Half of the area lies within seven tenths of its radius
        await Assert.That(spots.Count(spot => spot < 7.5f * MathF.Sqrt(0.5f))).IsBetween(1800, 2200);
    }
}
