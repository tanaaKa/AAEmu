using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.StaticValues;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotGliderTests
{
    private static float Flat(float x, float y) => 0.5f;

    private static float Unknown(float x, float y) => float.NaN;

    /// <summary>A plateau 30 meters high that ends in a cliff at x = 10</summary>
    private static float Cliff(float x, float y) => x < 10f ? 30f : 1f;

    [Test]
    public async Task ShouldGlide_DropAheadAndFarGoal_Glides()
    {
        await Assert.That(BotGliderRules.ShouldGlide(3f, 12f, 100f, true, false, false, false, 1.5f, 8f, 60f)).IsTrue();
    }

    [Test]
    [Arguments(1f, 12f, 100f)] // no edge to jump off
    [Arguments(3f, 5f, 100f)] // the way does not drop enough
    [Arguments(3f, 12f, 40f)] // the goal is too close
    [Arguments(float.NaN, 12f, 100f)] // floor not known at the edge
    [Arguments(3f, float.NaN, 100f)] // floor not known further on
    public async Task ShouldGlide_PlaceNotGoodEnough_Walks(float heightAhead, float dropAhead, float distance)
    {
        await Assert.That(BotGliderRules.ShouldGlide(heightAhead, dropAhead, distance, true, false, false, false, 1.5f, 8f, 60f)).IsFalse();
    }

    [Test]
    [Arguments(false, false, false, false)] // no glider
    [Arguments(true, true, false, false)] // in a fight
    [Arguments(true, false, true, false)] // on a mount
    [Arguments(true, false, false, true)] // carrying a trade pack
    public async Task ShouldGlide_BotCannotGlideNow_Walks(bool hasGlider, bool inCombat, bool riding, bool carryingPack)
    {
        await Assert.That(BotGliderRules.ShouldGlide(3f, 12f, 100f, hasGlider, inCombat, riding, carryingPack, 1.5f, 8f, 60f)).IsFalse();
    }

    [Test]
    public async Task SinkSpeed_RatioFive_IsAFifthOfTheForwardSpeed()
    {
        await Assert.That(BotGliderRules.SinkSpeed(10f, 5f)).IsEqualTo(2f).Within(0.001f);
        await Assert.That(float.IsFinite(BotGliderRules.SinkSpeed(10f, 0f))).IsTrue();
    }

    [Test]
    public async Task Advance_HighAboveGround_MovesForwardAndSinks()
    {
        var step = BotGliderRules.Advance(new JVector(0, 0, 50), 0f, Flat, 5f, 10f, 0.5f);

        await Assert.That(step.X).IsEqualTo(5f).Within(0.001f);
        await Assert.That(step.Y).IsEqualTo(0f).Within(0.001f);
        await Assert.That(step.Z).IsEqualTo(49f).Within(0.001f);
        await Assert.That(step.SinkSpeed).IsEqualTo(2f).Within(0.001f);
        await Assert.That(step.Travelled).IsEqualTo(5f).Within(0.001f);
        await Assert.That(step.Landed).IsFalse();
        await Assert.That(step.Blocked).IsFalse();
    }

    [Test]
    public async Task Advance_HeadingNorth_MovesAlongY()
    {
        var step = BotGliderRules.Advance(new JVector(3, 4, 50), 90f, Flat, 5f, 10f, 0.1f);

        await Assert.That(step.X).IsEqualTo(3f).Within(0.001f);
        await Assert.That(step.Y).IsEqualTo(5f).Within(0.001f);
    }

    [Test]
    public async Task Advance_ReachesGround_LandsOnTheFloor()
    {
        var step = BotGliderRules.Advance(new JVector(0, 0, 0.9f), 0f, Flat, 5f, 10f, 0.1f);

        await Assert.That(step.Landed).IsTrue();
        await Assert.That(step.Z).IsEqualTo(0.5f).Within(0.001f);
        await Assert.That(step.X).IsEqualTo(1f).Within(0.001f);
    }

    [Test]
    public async Task Advance_FloorUnknown_KeepsFlying()
    {
        var step = BotGliderRules.Advance(new JVector(0, 0, 0.1f), 0f, Unknown, 5f, 10f, 0.1f);

        await Assert.That(step.Landed).IsFalse();
        await Assert.That(step.Z).IsEqualTo(-0.1f).Within(0.001f);
    }

    [Test]
    public async Task Advance_WallAhead_StaysInPlaceAndSinks()
    {
        // Flying west at the cliff face from below the plateau
        var step = BotGliderRules.Advance(new JVector(10.5f, 0, 15), 180f, Cliff, 5f, 10f, 0.1f);

        await Assert.That(step.Blocked).IsTrue();
        await Assert.That(step.Landed).IsFalse();
        await Assert.That(step.X).IsEqualTo(10.5f).Within(0.001f);
        await Assert.That(step.Z).IsEqualTo(14.8f).Within(0.001f);
        await Assert.That(step.Travelled).IsEqualTo(0f);
    }

    [Test]
    public async Task Advance_WallAheadCloseToGround_LandsWhereItIs()
    {
        var step = BotGliderRules.Advance(new JVector(10.5f, 0, 1.2f), 180f, Cliff, 5f, 10f, 0.1f);

        await Assert.That(step.Blocked).IsTrue();
        await Assert.That(step.Landed).IsTrue();
        await Assert.That(step.X).IsEqualTo(10.5f).Within(0.001f);
        await Assert.That(step.Z).IsEqualTo(1f).Within(0.001f);
    }

    [Test]
    public async Task Advance_ManyTicksOffACliff_LandsAtTheGlideRatio()
    {
        // From the edge, 29 meters above the ground below: 5 forward for each 1 down, so about 145 meters
        var position = new JVector(10, 0, 30);
        var landed = false;
        for (var tick = 0; tick < 1000 && !landed; tick++)
        {
            var step = BotGliderRules.Advance(position, 0f, Cliff, 5f, 10f, 0.1f);
            position = new JVector(step.X, step.Y, step.Z);
            landed = step.Landed;
        }

        await Assert.That(landed).IsTrue();
        await Assert.That(position.Z).IsEqualTo(1f).Within(0.001f);
        await Assert.That(position.X - 10f).IsBetween(140f, 148f);
    }

    [Test]
    public async Task Fall_JumpOnFlatGround_RisesAboutAMeterAndComesBackDown()
    {
        var position = new JVector(0, 0, 0.5f);
        var vertical = 4.5f;
        var highest = position.Z;
        var landed = false;
        var ticks = 0;
        for (; ticks < 100 && !landed; ticks++)
        {
            var step = BotGliderRules.Fall(position, 0f, 5f, vertical, Flat, 0.1f);
            position = new JVector(step.X, step.Y, step.Z);
            vertical = step.VerticalSpeed;
            highest = MathF.Max(highest, position.Z);
            landed = step.Landed;
        }

        await Assert.That(landed).IsTrue();
        await Assert.That(highest - 0.5f).IsBetween(0.8f, 1.2f);
        await Assert.That(position.Z).IsEqualTo(0.5f).Within(0.001f);
        await Assert.That(ticks).IsBetween(7, 11);
        await Assert.That(position.X).IsBetween(3.5f, 5.5f);
    }

    [Test]
    public async Task Fall_FirstTickOfAJump_DoesNotLand()
    {
        var step = BotGliderRules.Fall(new JVector(0, 0, 0.5f), 0f, 5f, 4.5f, Flat, 0.02f);

        await Assert.That(step.Landed).IsFalse();
        await Assert.That(step.Z > 0.5f).IsTrue();
    }

    [Test]
    public async Task Fall_FromHigh_SpeedsUpToTheLimitAndLands()
    {
        var position = new JVector(20, 0, 30);
        var vertical = 0f;
        var fastest = 0f;
        var landed = false;
        for (var tick = 0; tick < 1000 && !landed; tick++)
        {
            var step = BotGliderRules.Fall(position, 0f, 0f, vertical, Cliff, 0.1f);
            position = new JVector(step.X, step.Y, step.Z);
            vertical = step.VerticalSpeed;
            fastest = MathF.Min(fastest, vertical);
            landed = step.Landed;
        }

        await Assert.That(landed).IsTrue();
        await Assert.That(position.Z).IsEqualTo(1f).Within(0.001f);
        await Assert.That(position.X).IsEqualTo(20f).Within(0.001f);
        await Assert.That(fastest >= -BotGliderRules.MaxFallSpeed).IsTrue();
        await Assert.That(fastest < -15f).IsTrue();
    }

    [Test]
    [Arguments(0f, 90f, 10f, 10f)]
    [Arguments(0f, 5f, 10f, 5f)]
    [Arguments(0f, -90f, 10f, -10f)]
    [Arguments(170f, -170f, 30f, -170f)] // the short way round, over 180
    [Arguments(-170f, 170f, 5f, -175f)]
    public async Task Turn_TowardsWantedHeading_TurnsTheShortWayByNoMoreThanTheLimit(float heading, float wanted, float maxTurn, float expected)
    {
        await Assert.That(BotGliderRules.Turn(heading, wanted, maxTurn)).IsEqualTo(expected).Within(0.001f);
    }

    [Test]
    public async Task HeadingDifference_AcrossTheSeam_IsTheShortAngle()
    {
        await Assert.That(BotGliderRules.HeadingDifference(350f, 10f)).IsEqualTo(20f).Within(0.001f);
        await Assert.That(BotGliderRules.HeadingDifference(10f, 350f)).IsEqualTo(-20f).Within(0.001f);
    }

    [Test]
    public async Task Forecast_OffACliff_LandsFarAwayOnTheLowGround()
    {
        var forecast = BotGliderRules.Forecast(new JVector(9, 0, 30.8f), 0f, Cliff, 5f, 10f, 0.4f, 60f);

        await Assert.That(forecast.Landed).IsTrue();
        await Assert.That(forecast.Length).IsBetween(140f, 156f);
        await Assert.That(forecast.Landing.Z).IsEqualTo(1f).Within(0.001f);
    }

    [Test]
    public async Task Forecast_OnFlatGround_IsOverAtOnce()
    {
        var forecast = BotGliderRules.Forecast(new JVector(0, 0, 1.3f), 0f, Flat, 5f, 10f, 0.4f, 60f);

        await Assert.That(forecast.Landed).IsTrue();
        await Assert.That(forecast.Length < 10f).IsTrue();
    }

    [Test]
    public async Task Forecast_FloorUnknownOrTooLong_DoesNotCountAsLanded()
    {
        await Assert.That(BotGliderRules.Forecast(new JVector(0, 0, 30), 0f, Unknown, 5f, 10f, 0.4f, 10f).Landed).IsFalse();
        await Assert.That(BotGliderRules.Forecast(new JVector(10, 0, 30), 0f, Cliff, 5f, 10f, 0.4f, 3f).Landed).IsFalse();
        await Assert.That(BotGliderRules.Forecast(new JVector(10, 0, 30), 0f, Cliff, 5f, 10f, 0f, 3f).Landed).IsFalse();
    }

    [Test]
    public async Task Forecast_IntoAWall_DoesNotCountAsLanded()
    {
        var forecast = BotGliderRules.Forecast(new JVector(30, 0, 15), 180f, Cliff, 5f, 10f, 0.4f, 60f);

        await Assert.That(forecast.Landed).IsFalse();
    }

    [Test]
    [Arguments(100f, 0f, false, false)] // on the way
    [Arguments(8f, 0f, false, true)] // over the goal
    [Arguments(100f, 0f, true, true)] // attacked
    [Arguments(25f, 150f, false, true)] // flew past it
    [Arguments(60f, 150f, false, false)] // behind, but far enough to turn round
    public async Task ShouldDive_GoalAndFight_DecideWhenToComeDown(float distance, float headingOff, bool inCombat, bool expected)
    {
        await Assert.That(BotGliderRules.ShouldDive(distance, headingOff, inCombat, 10f)).IsEqualTo(expected);
    }

    [Test]
    public async Task WantsFunGlide_OnlyIdleNearAPlayerAndWithinTheChance()
    {
        await Assert.That(BotGliderRules.WantsFunGlide(2d, 4f, true, true)).IsTrue();
        await Assert.That(BotGliderRules.WantsFunGlide(50d, 4f, true, true)).IsFalse();
        await Assert.That(BotGliderRules.WantsFunGlide(2d, 4f, false, true)).IsFalse();
        await Assert.That(BotGliderRules.WantsFunGlide(2d, 4f, true, false)).IsFalse();
        await Assert.That(BotGliderRules.WantsFunGlide(0d, 0f, true, true)).IsFalse();
    }

    [Test]
    public async Task PacketVelocity_Gliding_IsInMillimetersPerSecondAndStaysInRange()
    {
        var (x, y, z) = BotGliderRules.PacketVelocity(90f, 10f, -2f);

        await Assert.That(Math.Abs((int)x) <= 1).IsTrue();
        await Assert.That((int)y).IsEqualTo(10000);
        await Assert.That((int)z).IsEqualTo(-2000);

        var (fastX, _, fastZ) = BotGliderRules.PacketVelocity(0f, 500f, -500f);
        await Assert.That((int)fastX).IsEqualTo(short.MaxValue);
        await Assert.That((int)fastZ).IsEqualTo(short.MinValue);
    }

    [Test]
    public async Task IsGlider_OnlyBackpackItemsOfTheGliderKind()
    {
        await Assert.That(BotGliderRules.IsGlider(new BackpackTemplate { BackpackType = BackpackType.Glider })).IsTrue();
        await Assert.That(BotGliderRules.IsGlider(new BackpackTemplate { BackpackType = BackpackType.TradePack })).IsFalse();
        await Assert.That(BotGliderRules.IsGlider(new ItemTemplate())).IsFalse();
        await Assert.That(BotGliderRules.IsGlider(null)).IsFalse();
    }

    [Test]
    public async Task RankGliders_PlainestNamedGliderComesFirst()
    {
        var ranked = BotGliderRules.RankGliders(
        [
            new GliderCandidate(40, "Ultimate Glider", 50, 50, 4, 9000),
            new GliderCandidate(30, "Festival Wings", 1, 1, 0, 10),
            new GliderCandidate(20, "Experimental Glider", 10, 10, 1, 500),
            new GliderCandidate(25, "Improved Glider", 10, 10, 2, 800),
            new GliderCandidate(10, "experimental glider", 10, 10, 1, 500)
        ]);

        await Assert.That(ranked.Select(candidate => candidate.Id).ToList()).IsEquivalentTo(new List<uint> { 10, 20, 25, 40, 30 });
        await Assert.That(ranked[0].Id).IsEqualTo(10u);
        await Assert.That(ranked[^1].Id).IsEqualTo(30u);
    }

    [Test]
    public async Task PickGlider_TakesTheFirstTheCharacterMayWear()
    {
        var ranked = BotGliderRules.RankGliders(
        [
            new GliderCandidate(20, "Experimental Glider", 10, 10, 1, 500),
            new GliderCandidate(40, "Ultimate Glider", 50, 50, 4, 9000)
        ]);

        await Assert.That(BotGliderRules.PickGlider(ranked, 12)).IsEqualTo(20u);
        await Assert.That(BotGliderRules.PickGlider(ranked, 60)).IsEqualTo(20u);
        await Assert.That(BotGliderRules.PickGlider(ranked, 5)).IsEqualTo(0u);
        await Assert.That(BotGliderRules.PickGlider(null, 5)).IsEqualTo(0u);
    }

    [Test]
    public async Task ToMoveType_GlidingStep_CarriesTheFieldsOfTheStep()
    {
        var step = new GlideStep(1f, 2f, 3f, 90f, 0, 10000, -2000, MoveTypeFlags.Moving, MoveTypeActorFlags.None,
            GameStanceType.Relaxed, AAEmu.Game.Models.Game.Units.Movements.MoveTypeAlertness.Idle, 127, BotGlidePhase.Glide, false);

        var moveType = BotGlider.ToMoveType(step);

        await Assert.That(moveType.X).IsEqualTo(1f);
        await Assert.That(moveType.Y).IsEqualTo(2f);
        await Assert.That(moveType.Z).IsEqualTo(3f);
        await Assert.That((int)moveType.VelY).IsEqualTo(10000);
        await Assert.That((int)moveType.VelZ).IsEqualTo(-2000);
        await Assert.That(moveType.Flags).IsEqualTo(MoveTypeFlags.Moving);
        await Assert.That((int)moveType.ActorFlags).IsEqualTo(0);
        await Assert.That((int)moveType.DeltaMovement[1]).IsEqualTo(127);
        // Heading 90 is +Y, which is yaw 0
        await Assert.That((int)moveType.RotationZ).IsEqualTo(0);
    }

    [Test]
    public async Task TryStep_OnTheGround_LeavesTheBotToTheMover()
    {
        var glider = new BotGlider(new Bot("Glidey", 1, 1));

        await Assert.That(glider.IsAirborne).IsFalse();
        await Assert.That(glider.TryStep(null, 0.1f, new JVector(1, 2, 3), out _)).IsFalse();
        await Assert.That(glider.Phase).IsEqualTo(BotGlidePhase.None);
        await Assert.That(BotGlider.Diagnostics).Contains("jumps");
    }
}
