using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotFleeTests
{
    private static readonly BotFleeLimits s_limits = new(25, 3, 4);

    private static float? Flat(float x, float y) => 100f;

    [Test]
    public async Task ShouldFlee_LowHealthAndTargetHealthy_Runs()
    {
        await Assert.That(BotFlee.ShouldFlee(20, 80, 1, 70, 0, false, s_limits)).IsTrue();
    }

    [Test]
    public async Task ShouldFlee_LowHealthButTargetNearlyDead_StaysToFinishIt()
    {
        await Assert.That(BotFlee.ShouldFlee(20, 80, 1, 10, 0, false, s_limits)).IsFalse();
    }

    [Test]
    public async Task ShouldFlee_LowHealthWithTwoAttackers_RunsWhateverTheTargetHealth()
    {
        await Assert.That(BotFlee.ShouldFlee(20, 80, 2, 10, 0, false, s_limits)).IsTrue();
    }

    [Test]
    public async Task ShouldFlee_HealthyBot_Stays()
    {
        await Assert.That(BotFlee.ShouldFlee(80, 80, 1, 100, 0, false, s_limits)).IsFalse();
        await Assert.That(BotFlee.ShouldFlee(26, 80, 1, 100, 0, false, s_limits)).IsFalse();
    }

    [Test]
    [Arguments(4, 70, true)]
    [Arguments(4, 80, false)]
    [Arguments(3, 70, false)]
    public async Task ShouldFlee_Outnumbered_RunsOnceHurt(int attackers, int health, bool expected)
    {
        await Assert.That(BotFlee.ShouldFlee(health, 80, attackers, 100, 0, false, s_limits)).IsEqualTo(expected);
    }

    [Test]
    public async Task ShouldFlee_InADuel_NeverRuns()
    {
        await Assert.That(BotFlee.ShouldFlee(5, 0, 1, 100, 10, true, s_limits)).IsFalse();
        await Assert.That(BotFlee.ShouldFlee(5, 0, 6, 100, 10, true, s_limits)).IsFalse();
    }

    [Test]
    public async Task ShouldFlee_MuchStrongerEnemy_RunsEarlier()
    {
        await Assert.That(BotFlee.ShouldFlee(35, 80, 1, 90, 3, false, s_limits)).IsFalse();
        await Assert.That(BotFlee.ShouldFlee(35, 80, 1, 90, 4, false, s_limits)).IsTrue();
    }

    [Test]
    public async Task ShouldFlee_OutOfManaAndHurt_Runs()
    {
        await Assert.That(BotFlee.ShouldFlee(40, 2, 1, 90, 0, false, s_limits)).IsTrue();
        await Assert.That(BotFlee.ShouldFlee(40, 2, 1, 40, 0, false, s_limits)).IsFalse();
        await Assert.That(BotFlee.ShouldFlee(60, 2, 1, 90, 0, false, s_limits)).IsFalse();
    }

    [Test]
    public async Task ShouldFlee_NobodyAttackingOrDead_Stays()
    {
        await Assert.That(BotFlee.ShouldFlee(10, 80, 0, 100, 0, false, s_limits)).IsFalse();
        await Assert.That(BotFlee.ShouldFlee(0, 80, 2, 100, 0, false, s_limits)).IsFalse();
    }

    [Test]
    public async Task ShouldFlee_FleeingSwitchedOffByZeroLimit_Stays()
    {
        await Assert.That(BotFlee.ShouldFlee(1, 0, 9, 100, 0, false, new BotFleeLimits(0, 3, 4))).IsFalse();
    }

    [Test]
    public async Task PickFleePoint_ThreatToTheEast_RunsWest()
    {
        var position = new JVector(1000f, 1000f, 100f);
        var point = BotFlee.PickFleePoint(position, [new JVector(1005f, 1000f, 100f)], null, 30f, Flat, 6f);

        await Assert.That(point.HasValue).IsTrue();
        await Assert.That(point.Value.X).IsEqualTo(970f).Within(0.01f);
        await Assert.That(point.Value.Y).IsEqualTo(1000f).Within(0.01f);
        await Assert.That(point.Value.Z).IsEqualTo(100f);
    }

    [Test]
    public async Task PickFleePoint_OtherMobsOnTheWay_RunsAroundThem()
    {
        var position = new JVector(0f, 0f, 100f);
        JVector[] dangers = [new JVector(-25f, 0f, 100f)];

        var point = BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], null, 30f, Flat, 6f, dangers: dangers);

        await Assert.That(point.HasValue).IsTrue();
        await Assert.That(BotBuildRules.LeadsToDanger(position, point.Value, dangers, BotFlee.DangerRadius)).IsFalse();
    }

    [Test]
    public async Task PickFleePoint_MobsOnAllSides_StaysAndFights()
    {
        var dangers = Enumerable.Range(0, 36).Select(i => new JVector(20f * MathF.Cos(i * MathF.PI / 18f), 20f * MathF.Sin(i * MathF.PI / 18f), 100f)).ToList();

        var point = BotFlee.PickFleePoint(new JVector(0f, 0f, 100f), [new JVector(5f, 0f, 100f)], null, 30f, Flat, 6f, dangers: dangers);

        await Assert.That(point.HasValue).IsFalse();
    }

    [Test]
    public async Task PickFleePoint_SeveralThreats_RunsFromTheirMiddle()
    {
        var position = new JVector(0f, 0f, 100f);
        JVector[] threats = [new JVector(5f, 5f, 100f), new JVector(5f, -5f, 100f), new JVector(8f, 0f, 100f)];

        var point = BotFlee.PickFleePoint(position, threats, null, 20f, Flat, 6f);

        await Assert.That(point.Value.X).IsEqualTo(-20f).Within(0.01f);
        await Assert.That(MathF.Abs(point.Value.Y) < 0.01f).IsTrue();
    }

    [Test]
    public async Task PickFleePoint_HomeToTheNorth_LeansThatWay()
    {
        var position = new JVector(0f, 0f, 100f);
        var point = BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], new JVector(0f, 200f, 100f), 20f, Flat, 6f);

        // Still away from the threat, but north of straight west
        await Assert.That(point.Value.X < 0f).IsTrue();
        await Assert.That(point.Value.Y > 1f).IsTrue();
    }

    [Test]
    public async Task PickFleePoint_HomeBehindTheThreat_DoesNotRunIntoIt()
    {
        var position = new JVector(0f, 0f, 100f);
        var point = BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], new JVector(200f, 0f, 100f), 20f, Flat, 6f);

        await Assert.That(point.Value.X < 0f).IsTrue();
    }

    [Test]
    public async Task PickFleePoint_CliffStraightAhead_TakesTheNextBestWay()
    {
        var position = new JVector(0f, 0f, 100f);

        // Everything west of x = -15 is a drop of 40 meters
        float? Cliff(float x, float y) => x < -15f ? 60f : 100f;

        var point = BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], null, 20f, Cliff, 6f);

        await Assert.That(point.HasValue).IsTrue();
        await Assert.That(point.Value.X >= -15f && point.Value.X < 0f).IsTrue();
        await Assert.That(point.Value.Z).IsEqualTo(100f);
    }

    [Test]
    public async Task PickFleePoint_PitHalfWay_IsNotCrossed()
    {
        var position = new JVector(0f, 0f, 100f);

        // A ditch between 5 and 15 meters to the west, level ground behind it
        float? Ditch(float x, float y) => x is < -5f and > -15f && MathF.Abs(y) < 3f ? 70f : 100f;

        var point = BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], null, 20f, Ditch, 6f);

        await Assert.That(point.HasValue).IsTrue();
        await Assert.That(MathF.Abs(point.Value.Y) > 3f).IsTrue();
    }

    [Test]
    public async Task PickFleePoint_NowhereToStand_GivesNull()
    {
        var position = new JVector(0f, 0f, 100f);

        await Assert.That(BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], null, 20f, (_, _) => null, 6f).HasValue).IsFalse();
        await Assert.That(BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], null, 20f, (_, _) => 300f, 6f).HasValue).IsFalse();
        await Assert.That(BotFlee.PickFleePoint(position, [new JVector(5f, 0f, 100f)], null, 0f, Flat, 6f).HasValue).IsFalse();
    }

    [Test]
    public async Task PickFleePoint_ThreatOnTopOfTheBotAndNoHome_StillPicksAWalkablePlace()
    {
        var position = new JVector(0f, 0f, 100f);
        var point = BotFlee.PickFleePoint(position, [position], null, 20f, Flat, 6f);

        await Assert.That(point.HasValue).IsTrue();
        var run = MathF.Sqrt(point.Value.X * point.Value.X + point.Value.Y * point.Value.Y);
        await Assert.That(run).IsEqualTo(20f).Within(0.01f);
    }

    [Test]
    public async Task PickFleePoint_NoThreats_RunsHome()
    {
        var position = new JVector(0f, 0f, 100f);
        var point = BotFlee.PickFleePoint(position, [], new JVector(0f, -300f, 100f), 20f, Flat, 6f);

        await Assert.That(point.Value.Y).IsEqualTo(-20f).Within(0.01f);
    }

    [Test]
    public async Task PreferredRange_MostlyRangedSkills_IsInsideTheShortestOfThem()
    {
        await Assert.That(BotFlee.PreferredRange([20f, 25f, 4f], 15f)).IsEqualTo(16f);
        await Assert.That(BotFlee.PreferredRange([30f, 30f], 15f)).IsEqualTo(BotFlee.MaxKiteRange);
    }

    [Test]
    public async Task PreferredRange_OnlyLongCooldowns_IsZero()
    {
        await Assert.That(BotFlee.PreferredRange([20f, 25f], 15f, false)).IsEqualTo(0f);
    }

    [Test]
    public async Task PreferredRange_MeleeKit_IsZero()
    {
        await Assert.That(BotFlee.PreferredRange([4f, 4f, 20f], 15f)).IsEqualTo(0f);
        await Assert.That(BotFlee.PreferredRange([20f], 15f)).IsEqualTo(0f);
        await Assert.That(BotFlee.PreferredRange([20f, 25f, 4f, 4f, 3f], 15f)).IsEqualTo(0f);
        await Assert.That(BotFlee.PreferredRange([], 15f)).IsEqualTo(0f);
        await Assert.That(BotFlee.PreferredRange(null, 15f)).IsEqualTo(0f);
    }

    [Test]
    [Arguments(3f, 16f, BotKiteMove.StepBack)]
    [Arguments(7.9f, 16f, BotKiteMove.StepBack)]
    [Arguments(8f, 16f, BotKiteMove.Hold)]
    [Arguments(16f, 16f, BotKiteMove.Hold)]
    [Arguments(1f, 0f, BotKiteMove.Hold)]
    public async Task KiteStep_DistanceAndPreferredRange_StepsBackOnlyWhenTooClose(float distance, float preferred, BotKiteMove expected)
    {
        await Assert.That(BotFlee.KiteStep(distance, preferred)).IsEqualTo(expected);
    }
}
