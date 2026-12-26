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
    public async Task PathLength_ThreeWaypoints_AddsUpTheHorizontalLegs()
    {
        JVector[] path = [new(3, 0, 10), new(3, 4, 20), new(0, 4, 0)];

        await Assert.That(BotSteering.PathLength(new JVector(0, 0, 0), path)).IsEqualTo(10f).Within(0.001f);
    }

    [Test]
    public async Task IsReasonablePath_ModestDetour_IsAccepted()
    {
        JVector[] path = [new(50, 30, 0), new(100, 0, 0)];

        await Assert.That(BotSteering.IsReasonablePath(new JVector(0, 0, 0), new JVector(100, 0, 0), path)).IsTrue();
    }

    [Test]
    public async Task IsReasonablePath_RouteThatWandersOff_IsRejected()
    {
        JVector[] path = [new(0, 400, 0), new(100, 0, 0)];

        await Assert.That(BotSteering.IsReasonablePath(new JVector(0, 0, 0), new JVector(100, 0, 0), path)).IsFalse();
    }

    [Test]
    public async Task LegMakesProgress_LegTowardsTheDestination_IsAccepted()
    {
        JVector[] path = [new(30, 10, 0), new(75, 5, 0)];

        await Assert.That(BotSteering.LegMakesProgress(new JVector(0, 0, 0), new JVector(500, 0, 0), path, 10f)).IsTrue();
    }

    [Test]
    public async Task LegMakesProgress_LegThatEndsBehindOrBesideTheBot_IsRejected()
    {
        JVector[] back = [new(-6, 2, 0)];
        JVector[] aside = [new(3, 8, 0)];

        await Assert.That(BotSteering.LegMakesProgress(new JVector(0, 0, 0), new JVector(500, 0, 0), back, 10f)).IsFalse();
        await Assert.That(BotSteering.LegMakesProgress(new JVector(0, 0, 0), new JVector(500, 0, 0), aside, 10f)).IsFalse();
    }

    [Test]
    public async Task LegMakesProgress_NoWaypoints_IsRejected()
    {
        await Assert.That(BotSteering.LegMakesProgress(new JVector(0, 0, 0), new JVector(500, 0, 0), [], 10f)).IsFalse();
        await Assert.That(BotSteering.LegMakesProgress(new JVector(0, 0, 0), new JVector(500, 0, 0), null, 10f)).IsFalse();
    }

    [Test]
    public async Task IsReasonablePath_NoWaypoints_IsRejected()
    {
        await Assert.That(BotSteering.IsReasonablePath(new JVector(0, 0, 0), new JVector(100, 0, 0), [])).IsFalse();
        await Assert.That(BotSteering.IsReasonablePath(new JVector(0, 0, 0), new JVector(100, 0, 0), null)).IsFalse();
    }

    [Test]
    [Arguments(0, 0, 0)]
    [Arguments(10, -10, 20)]
    [Arguments(60, -60, 8)]
    [Arguments(-42, 85, 1)]
    [Arguments(0, 64, 64)]
    public async Task DirectionDifference_TwoFacings_GivesShortestWayAround(int a, int b, int expected)
    {
        await Assert.That(BotSteering.DirectionDifference((sbyte)a, (sbyte)b)).IsEqualTo(expected);
        await Assert.That(BotSteering.DirectionDifference((sbyte)b, (sbyte)a)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(3f, 2f)]
    [Arguments(25f, 24f)]
    [Arguments(1f, 1.5f)]
    public async Task ChaseRange_AttackRange_StopsInsideRangeButNotOnTopOfTarget(float attackRange, float expected)
    {
        await Assert.That(BotSteering.ChaseRange(attackRange)).IsEqualTo(expected).Within(0.001f);
    }

    [Test]
    [Arguments(2f, 0f, 0f, 3f, true)]
    [Arguments(4f, 0f, 0f, 3f, false)]
    [Arguments(15f, 0f, 20f, 3f, true)]
    [Arguments(25f, 0f, 20f, 3f, false)]
    [Arguments(2f, 5f, 20f, 3f, false)]
    public async Task InSkillRange_Distance_UsesWeaponRangeWhenSkillHasNoMaximum(float distance, float min, float max,
        float weaponRange, bool expected)
    {
        await Assert.That(BotSteering.InSkillRange(distance, min, max, weaponRange)).IsEqualTo(expected);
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

    [Test]
    public async Task SwimHeight_DeepWater_IsJustBelowTheSurface()
    {
        await Assert.That(BotSteering.SwimHeight(90f, 100f, 1.4f, 1.1f)).IsEqualTo(98.9f);
    }

    [Test]
    public async Task SwimHeight_ShallowWater_IsWalked()
    {
        await Assert.That(BotSteering.SwimHeight(99f, 100f, 1.4f, 1.1f)).IsNull();
    }

    [Test]
    public async Task SwimHeight_NoWater_IsWalked()
    {
        await Assert.That(BotSteering.SwimHeight(90f, null, 1.4f, 1.1f)).IsNull();
    }

    [Test]
    public async Task Approach_FarFromWantedHeight_MovesOneStep()
    {
        await Assert.That(BotSteering.Approach(80f, 99f, 0.3f)).IsEqualTo(80.3f).Within(0.001f);
        await Assert.That(BotSteering.Approach(99f, 80f, 0.3f)).IsEqualTo(98.7f).Within(0.001f);
    }

    [Test]
    public async Task Approach_CloseToWantedHeight_LandsOnIt()
    {
        await Assert.That(BotSteering.Approach(98.9f, 99f, 0.3f)).IsEqualTo(99f);
    }

    [Test]
    public async Task SwimDepth_NothingBelow_StaysAtTheTop()
    {
        await Assert.That(BotSteering.SwimDepth(99f, 80f, null, false)).IsEqualTo(99f);
        await Assert.That(BotSteering.SwimDepth(99f, 80f, 98.5f, false)).IsEqualTo(99f);
    }

    [Test]
    public async Task SwimDepth_GoalBelow_DivesButNotIntoTheGround()
    {
        await Assert.That(BotSteering.SwimDepth(99f, 80f, 90f, false)).IsEqualTo(90f);
        await Assert.That(BotSteering.SwimDepth(99f, 80f, 70f, false)).IsEqualTo(80.2f).Within(0.001f);
    }

    [Test]
    public async Task SwimDepth_OutOfAir_StaysAtTheTop()
    {
        await Assert.That(BotSteering.SwimDepth(99f, 80f, 90f, true)).IsEqualTo(99f);
    }

    [Test]
    public async Task NeedsAir_BreathBelowTheLimit_IsTrueOnlyUnderWater()
    {
        await Assert.That(BotSteering.NeedsAir(true, 20000, 60000, 40)).IsTrue();
        await Assert.That(BotSteering.NeedsAir(true, 30000, 60000, 40)).IsFalse();
        await Assert.That(BotSteering.NeedsAir(false, 20000, 60000, 40)).IsFalse();
    }

    [Test]
    public async Task IsReasonablePath_RouteMoreThanTwiceTheStraightLine_IsRejected()
    {
        // The route a mob took in game: 27 m as the crow flies, 68 m over the navigation grid
        var path = new List<JVector> { new(-7, -22, 0), new(-11, -22, 0), new(-21, -16, 0), new(-23, 13, 0) };

        await Assert.That(BotSteering.IsReasonablePath(new JVector(0, 0, 0), new JVector(-23, 13, 0), path)).IsFalse();
    }

    [Test]
    public async Task SkipNeedlessStart_FirstPointBehindTheWalker_IsLeftOut()
    {
        var path = new List<JVector> { new(-5, 0, 0), new(20, 0, 0), new(40, 5, 0) };

        var pruned = BotSteering.SkipNeedlessStart(new JVector(0, 0, 0), path);

        await Assert.That(pruned.Count).IsEqualTo(2);
        await Assert.That(pruned.Peek()).IsEqualTo(new JVector(20, 0, 0));
    }

    [Test]
    public async Task SkipNeedlessStart_RouteThatLeadsAhead_IsKept()
    {
        var path = new List<JVector> { new(10, 0, 0), new(20, 10, 0), new(40, 10, 0) };

        await Assert.That(BotSteering.SkipNeedlessStart(new JVector(0, 0, 0), path).Count).IsEqualTo(3);
    }

    [Test]
    public async Task SkipNeedlessStart_OnePoint_IsKept()
    {
        await Assert.That(BotSteering.SkipNeedlessStart(new JVector(0, 0, 0), [new JVector(-5, 0, 0)]).Count).IsEqualTo(1);
    }

    [Test]
    public async Task HeadingDifference_AcrossTheZeroMark_IsTheShortWay()
    {
        await Assert.That(BotSteering.HeadingDifference(170f, -170f)).IsEqualTo(20f).Within(0.001f);
        await Assert.That(BotSteering.HeadingDifference(0f, 180f)).IsEqualTo(180f).Within(0.001f);
    }

    [Test]
    public async Task SkipNeedlessStart_FirstPointOffToTheSide_IsLeftOut()
    {
        // The navigation point nearest to the walker lies 8 m to its left, the way goes straight ahead
        var path = new List<JVector> { new(1, 8, 0), new(30, 0, 0) };

        var pruned = BotSteering.SkipNeedlessStart(new JVector(0, 0, 0), path);

        await Assert.That(pruned.Count).IsEqualTo(1);
        await Assert.That(pruned.Peek()).IsEqualTo(new JVector(30, 0, 0));
    }

    [Test]
    public async Task IsSideStep_PointOnTheWay_IsNot()
    {
        await Assert.That(BotSteering.IsSideStep(new JVector(0, 0, 0), new JVector(10, 2, 0), new JVector(30, 0, 0))).IsFalse();
    }

    [Test]
    [Arguments(100f, true, true)]
    [Arguments(100f, false, false)]
    [Arguments(90f, true, false)]
    public async Task Fords_WagonAtTheWater_OnlyDrivesThroughWithALoad(float floor, bool hasLoad, bool expected)
    {
        await Assert.That(BotSteering.Fords(103f, floor, 1.1f, hasLoad, 6f)).IsEqualTo(expected);
    }
}
