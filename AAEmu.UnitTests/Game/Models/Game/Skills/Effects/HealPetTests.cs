using AAEmu.Game.Models.Game.Skills.Effects.SpecialEffects;

namespace AAEmu.UnitTests.Game.Models.Game.Skills.Effects;

public class HealPetTests
{
    [Test]
    [Arguments(100, 1000, 50, 600)]
    [Arguments(900, 1000, 50, 1000)]
    [Arguments(0, 1000, 50, 500)]
    [Arguments(-20, 1000, 0, 0)]
    public async Task Restore_DifferentHealth_NeverGoesAboveTheMost(int points, int max, int percent, int expected)
    {
        await Assert.That(HealPet.Restore(points, max, percent)).IsEqualTo(expected);
    }
}
