using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotTransferRulesTests
{
    private const float BackHome = 14.142f;

    // 100 meters to the east, then 100 meters to the north, then straight back
    private static readonly IReadOnlyList<JVector>[] s_parts = [[new JVector(0, 0, 0), new JVector(100, 0, 0)], [new JVector(100, 100, 0)]];
    private static readonly float[] s_waits = [20f, 30f];

    private static BotTransferSchedule Schedule(bool waitsAtTheEnd = false) => new(s_parts, s_waits, 10f, 0f, waitsAtTheEnd);

    [Test]
    public async Task Schedule_WaitsAtTheFirstPoint_KnowsWhenItComesAndLeaves()
    {
        var schedule = Schedule();

        await Assert.That(schedule.Stops.Count).IsEqualTo(2);
        await Assert.That(schedule.Stops[0].Position).IsEqualTo(new JVector(0, 0, 0));
        await Assert.That(schedule.Stops[0].Arrives).IsEqualTo(0f);
        await Assert.That(schedule.Stops[0].Leaves).IsEqualTo(20f);
        await Assert.That(schedule.Stops[0].Angle).IsEqualTo(-0.75f * MathF.PI).Within(0.001f);
        await Assert.That(schedule.Stops[1].Position).IsEqualTo(new JVector(100, 0, 0));
        await Assert.That(schedule.Stops[1].Arrives).IsEqualTo(30f).Within(0.01f);
        await Assert.That(schedule.Stops[1].Leaves).IsEqualTo(60f).Within(0.01f);
        await Assert.That(schedule.Stops[1].Angle).IsEqualTo(0f).Within(0.001f);
        await Assert.That(schedule.RoundSeconds).IsEqualTo(70f + BackHome).Within(0.01f);
    }

    [Test]
    public async Task Schedule_WaitsAtTheEnd_StandsWhereTheLastPartEnds()
    {
        var schedule = Schedule(waitsAtTheEnd: true);
        var last = schedule.Stops[^1];

        await Assert.That(schedule.Stops.Count).IsEqualTo(2);
        await Assert.That(last.Position).IsEqualTo(new JVector(100, 100, 0));
        await Assert.That(last.Angle).IsEqualTo(MathF.PI / 2f).Within(0.001f);
        await Assert.That(last.Arrives).IsEqualTo(50f).Within(0.01f);
        await Assert.That(last.Leaves).IsEqualTo(70f).Within(0.01f);
        await Assert.That(schedule.RoundSeconds).IsEqualTo(70f + BackHome).Within(0.01f);

        // It has just come to the stop and still waits all of its time, on the way to the first point
        await Assert.That(schedule.MomentOf(0, 0, 141.42f, 20f)).IsEqualTo(last.Arrives).Within(0.01f);
    }

    [Test]
    [Arguments(0, 1, 40f, 0f, 26f)]
    [Arguments(1, 0, 100f, 0f, 60f)]
    [Arguments(1, 0, 0f, 0f, 70f)]
    [Arguments(0, 1, 100f, 15f, 5f)]
    public async Task MomentOf_SomewhereOnTheRoute_CountsBackFromTheNextPoint(int part, int point, float distance, float waitLeft, float expected)
    {
        await Assert.That(Schedule().MomentOf(part, point, distance, waitLeft)).IsEqualTo(expected).Within(0.01f);
    }

    [Test]
    [Arguments(5f, 0f, 15f)]
    [Arguments(5f, 14f, 15f)]
    [Arguments(5f, 16f, 15f + 70f + BackHome)]
    [Arguments(50f, 0f, 40f + BackHome)]
    public async Task SecondsToDeparture_ReadyInTimeOrTooLate_IsThisOneOrTheNext(float moment, float ready, float expected)
    {
        await Assert.That(Schedule().SecondsToDeparture(moment, 0, ready)).IsEqualTo(expected).Within(0.05f);
    }

    [Test]
    public async Task RideSeconds_BetweenTwoStops_LeavesOutTheWaits()
    {
        await Assert.That(Schedule().RideSeconds(0, 1)).IsEqualTo(10f).Within(0.01f);
        await Assert.That(Schedule().RideSeconds(1, 0)).IsEqualTo(10f + BackHome).Within(0.01f);
    }

    [Test]
    public async Task ToWorld_TransportDrivesWest_ItsFrontPointsWest()
    {
        var yaw = BotTransferRules.YawOf(MathF.PI);
        var origin = new JVector(50, 60, 7);

        var front = BotTransferRules.ToWorld(origin, yaw, new JVector(0, 10, 0));
        var right = BotTransferRules.ToWorld(origin, yaw, new JVector(3, 0, 1));

        await Assert.That((front - new JVector(40, 60, 7)).Length()).IsLessThan(0.001f);
        await Assert.That((right - new JVector(50, 63, 8)).Length()).IsLessThan(0.001f);
    }

    [Test]
    public async Task ToLocal_PlaceInTheWorld_IsTheOtherWayRound()
    {
        var origin = new JVector(120, -30, 5);
        var local = new JVector(4, -7, 2);

        var back = BotTransferRules.ToLocal(origin, 0.8f, BotTransferRules.ToWorld(origin, 0.8f, local));

        await Assert.That((back - local).Length()).IsLessThan(0.001f);
    }

    [Test]
    public async Task CarriageDoor_CameFromTheWest_IsBehindTheMotorOnItsLeft()
    {
        var door = BotTransferRules.CarriageDoor(new JVector(100, 100, 0), 0f);

        await Assert.That(door.X).IsEqualTo(93.36f).Within(0.01f);
        await Assert.That(door.Y).IsEqualTo(103.4f).Within(0.01f);
    }

    [Test]
    [Arguments(1)]
    [Arguments(-1)]
    public async Task Gangway_EitherSide_LeadsFromOutsideOntoTheDeck(int side)
    {
        var place = BotTransferRules.DeckPlace(side, 1f, 0.5f);

        var way = BotTransferRules.Gangway(side, place);

        await Assert.That(way[^1]).IsEqualTo(place);
        await Assert.That(way[0].X * side).IsGreaterThan(20f);
        await Assert.That(place.X * side).IsBetween(3f, 7f);
        await Assert.That(BotTransferRules.IsWalkable(way)).IsTrue();
    }

    [Test]
    [Arguments(1, 30f, -1.5f, -16.5f, true)]
    [Arguments(-1, -30f, -1.5f, -16.5f, true)]
    [Arguments(-1, 30f, -1.5f, -16.5f, false)]
    [Arguments(1, 20f, -1.5f, -16.5f, false)]
    [Arguments(1, 30f, 6f, -16.5f, false)]
    [Arguments(1, 30f, -1.5f, -30f, false)]
    public async Task DockScore_PlaceBesideTheShip_CountsOnlyAtTheEndOfItsGangway(int side, float x, float y, float z, bool expected)
    {
        await Assert.That(BotTransferRules.DockScore(side, new JVector(x, y, z)).HasValue).IsEqualTo(expected);
    }

    [Test]
    public async Task IsWalkable_StairsAndAWall_OnlyTheStairs()
    {
        JVector[] stairs = [new(0, 0, 0), new(2, 0, 2), new(4, 0, 4)];
        JVector[] wall = [new(0, 0, 0), new(1, 0, 12)];

        await Assert.That(BotTransferRules.IsWalkable(stairs)).IsTrue();
        await Assert.That(BotTransferRules.IsWalkable(wall)).IsFalse();
    }

    [Test]
    public async Task NextOnWay_BetweenTwoPoints_IsTheOneAhead()
    {
        JVector[] way = [new(0, 0, 0), new(10, 0, 0), new(10, 10, 0), new(0, 10, 0)];

        var next = BotTransferRules.NextOnWay(way, new JVector(9, 4, 0), out var distance);

        await Assert.That(next).IsEqualTo(2);
        await Assert.That(distance).IsEqualTo(1f).Within(0.001f);
    }

    [Test]
    public async Task NextOnWay_StairsAboveEachOther_KeepsTheLevel()
    {
        // One flight leads east, the next one goes back above it
        JVector[] way = [new(0, 0, 0), new(10, 0, 5), new(0, 0, 10)];

        await Assert.That(BotTransferRules.NextOnWay(way, new JVector(1, 0, 0.5f), out _)).IsEqualTo(1);
        await Assert.That(BotTransferRules.NextOnWay(way, new JVector(1, 0, 9.5f), out _)).IsEqualTo(2);
    }

    [Test]
    public async Task WayOver_PointsCloseTogether_FollowsAllOfThem()
    {
        JVector[] places = [new(0, 0, 0), new(2, 0, 1), new(4, 0, 2), new(4, 2, 3), new(4, 4, 4)];

        var way = BotTransferRules.WayOver(places, places[^1], place => place.Z < 0.5f);

        await Assert.That(way.Count).IsEqualTo(5);
        await Assert.That(way[0]).IsEqualTo(places[^1]);
        await Assert.That(way[^1]).IsEqualTo(places[0]);
    }

    [Test]
    public async Task WayOver_WideGapOrAnotherFloor_FindsNoWay()
    {
        JVector[] gap = [new(0, 0, 0), new(2, 0, 0), new(8, 0, 0)];
        JVector[] floors = [new(0, 0, 0), new(1, 0, 0), new(1, 0, 3)];

        await Assert.That(BotTransferRules.WayOver(gap, gap[^1], place => place.X < 1f)).IsNull();
        await Assert.That(BotTransferRules.WayOver(floors, floors[^1], place => place.X < 0.5f)).IsNull();
    }
}
