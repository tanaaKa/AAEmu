using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotSteeringTests
{
    [Test]
    public async Task Step_GoalFurtherThanOneTick_MovesMaxDistanceTowardsGoal()
    {
        var step = BotSteering.Step(new JVector(10, 20, 5), new JVector(20, 20, 5), 0.5f, 0.3f);

        await Assert.That(step.X).IsEqualTo(10.5f).Within(0.001f);
        await Assert.That(step.Y).IsEqualTo(20f).Within(0.001f);
        await Assert.That(step.Travelled).IsEqualTo(0.5f).Within(0.001f);
        await Assert.That(step.HeadingDeg).IsEqualTo(0f).Within(0.001f);
        await Assert.That(step.Arrived).IsFalse();
    }

    [Test]
    public async Task Step_GoalWithinOneTick_StopsAtStopRangeAndArrives()
    {
        var step = BotSteering.Step(new JVector(0, 0, 0), new JVector(0, 1, 0), 5f, 0.25f);

        await Assert.That(step.X).IsEqualTo(0f).Within(0.001f);
        await Assert.That(step.Y).IsEqualTo(0.75f).Within(0.001f);
        await Assert.That(step.HeadingDeg).IsEqualTo(90f).Within(0.001f);
        await Assert.That(step.Arrived).IsTrue();
    }

    [Test]
    public async Task Step_AlreadyInsideStopRange_StaysPutAndArrives()
    {
        var step = BotSteering.Step(new JVector(3, 3, 0), new JVector(4, 3, 0), 5f, 2f);

        await Assert.That(step.X).IsEqualTo(3f);
        await Assert.That(step.Y).IsEqualTo(3f);
        await Assert.That(step.Travelled).IsEqualTo(0f);
        await Assert.That(step.Arrived).IsTrue();
    }

    [Test]
    public async Task Step_HeightDifferenceOnly_IgnoresHeight()
    {
        var step = BotSteering.Step(new JVector(3, 3, 0), new JVector(3, 3, 50), 5f, 0.3f);

        await Assert.That(step.Travelled).IsEqualTo(0f);
        await Assert.That(step.Arrived).IsTrue();
    }

    [Test]
    public async Task ResolveHeight_FloorWithinReach_UsesFloor()
    {
        var z = BotSteering.ResolveHeight(100f, 120f, 100.4f, 0.5f, 40f);

        await Assert.That(z).IsEqualTo(100.4f);
    }

    [Test]
    public async Task ResolveHeight_NoFloorData_SlopesTowardsGoal()
    {
        var z = BotSteering.ResolveHeight(100f, 120f, 0f, 1f, 40f);

        await Assert.That(z).IsEqualTo(100.5f).Within(0.001f);
    }

    [Test]
    public async Task ResolveHeight_FloorFarAbove_IsIgnored()
    {
        var z = BotSteering.ResolveHeight(100f, 100f, 130f, 0.5f, 40f);

        await Assert.That(z).IsEqualTo(100f).Within(0.001f);
    }

    [Test]
    [Arguments(90f, 0f)]
    [Arguments(0f, 270f)]
    [Arguments(180f, 90f)]
    [Arguments(-90f, 180f)]
    public async Task HeadingToYawDeg_Heading_GivesYawFromZeroTo360(float heading, float expectedYaw)
    {
        await Assert.That(BotSteering.HeadingToYawDeg(heading)).IsEqualTo(expectedYaw).Within(0.001f);
    }
}
