using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Utils;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotCartTests
{
    [Test]
    [Arguments(0f)]
    [Arguments(45f)]
    [Arguments(135f)]
    [Arguments(-100f)]
    [Arguments(200f)]
    [Arguments(359f)]
    public async Task RotationZ_ReadBackByTheServer_GivesTheSameYaw(float yaw)
    {
        var (_, _, z) = MathUtil.GetSlaveRotationInDegrees(0, 0, BotCartRules.RotationZ(yaw));
        var difference = MathF.IEEERemainder(z - yaw * MathF.PI / 180f, MathF.Tau);

        await Assert.That(MathF.Abs(difference)).IsLessThan(0.02f);
    }

    [Test]
    [Arguments(350f, 10f, 5f, 355f)]
    [Arguments(10f, 350f, 5f, 5f)]
    [Arguments(0f, 3f, 5f, 3f)]
    public async Task TurnTowards_ShorterWay_StopsAtTheLimit(float current, float wanted, float most, float expected)
    {
        await Assert.That(MathF.Abs(BotCartRules.TurnTowards(current, wanted, most) - expected)).IsLessThan(0.001f);
    }

    [Test]
    public async Task IsDriver_ManyNames_GivesAboutTheShare()
    {
        var drivers = Enumerable.Range(0, 1000).Count(i => BotCartRules.IsDriver("Bot" + i, 50));

        await Assert.That(drivers).IsBetween(400, 600);
        await Assert.That(BotCartRules.IsDriver("Anna", 0)).IsFalse();
        await Assert.That(BotCartRules.IsDriver("Anna", 100)).IsTrue();
    }
}
