using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotTravelRulesTests
{
    private static readonly BotTravelOptions s_onFoot = new() { WalkSpeed = 5f, MountSpeed = 10f, MountMinDistance = 150f, MountOverheadSeconds = 6f };
    private static readonly BotTravelOptions s_rider = s_onFoot with { CanMount = true };

    private static readonly BotTravelRide s_ride = new(6, 0, 1);

    /// <summary>Two stops 4 km apart, too far to walk in one go, with a transport that takes 100 seconds between them</summary>
    private static BotTravelMap RideMap()
    {
        return Map(500f, [new JVector(100, 0, 0), new JVector(4100, 0, 0)], new BotTravelLink(0, 1, BotTravelLegKind.Ride, 100f, null, s_ride));
    }

    private static BotTravelMap Map(float walkLink, JVector[] places, params BotTravelLink[] links)
    {
        var points = places.Select(place => new BotTravelPoint(place, BotTravelPurpose.Merchant)).ToList();
        var nodes = BotTravelRules.Cluster(points, 10f, out _);
        return new BotTravelMap(nodes, links, walkLink);
    }

    [Test]
    public async Task Distance_PointsAtDifferentHeights_IgnoresHeight()
    {
        await Assert.That(BotTravelRules.Distance(new JVector(0, 0, 0), new JVector(3, 4, 100))).IsEqualTo(5f).Within(0.001f);
    }

    [Test]
    public async Task MoveSeconds_ShortWalk_IsWalkedEvenWithAMount()
    {
        var seconds = BotTravelRules.MoveSeconds(100f, s_rider, out var kind);

        await Assert.That(kind).IsEqualTo(BotTravelLegKind.Walk);
        await Assert.That(seconds).IsEqualTo(20f).Within(0.001f);
    }

    [Test]
    public async Task MoveSeconds_LongWalkWithAMount_IsRiddenAndCountsTheMounting()
    {
        var seconds = BotTravelRules.MoveSeconds(1000f, s_rider, out var kind);

        await Assert.That(kind).IsEqualTo(BotTravelLegKind.Mount);
        await Assert.That(seconds).IsEqualTo(106f).Within(0.001f);
    }

    [Test]
    public async Task MoveSeconds_LongWalkWithoutAMount_IsWalked()
    {
        var seconds = BotTravelRules.MoveSeconds(1000f, s_onFoot, out var kind);

        await Assert.That(kind).IsEqualTo(BotTravelLegKind.Walk);
        await Assert.That(seconds).IsEqualTo(200f).Within(0.001f);
    }

    [Test]
    [Arguments(10, 15, 12, 8, true)]
    [Arguments(10, 15, 9, 8, false)]
    [Arguments(10, 15, 23, 8, true)]
    [Arguments(10, 15, 24, 8, false)]
    [Arguments(10, 15, 0, 8, true)]
    public async Task HubFitsLevel_LevelAgainstQuestRange_FitsFromLowestQuestToALittleAboveTheHighest(int min, int max, int level, int below, bool expected)
    {
        await Assert.That(BotTravelRules.HubFitsLevel(min, max, level, below)).IsEqualTo(expected);
    }

    [Test]
    public async Task Cluster_ThingsCloseTogether_BecomeOnePlaceWithAllPurposes()
    {
        var points = new List<BotTravelPoint>
        {
            new(new JVector(100, 100, 0), BotTravelPurpose.Merchant),
            new(new JVector(110, 105, 0), BotTravelPurpose.Auction),
            new(new JVector(500, 500, 0), BotTravelPurpose.Mail),
            new(new JVector(95, 99, 0), BotTravelPurpose.Mail)
        };

        var nodes = BotTravelRules.Cluster(points, 30f, out var nodeOfPoint);

        await Assert.That(nodes.Count).IsEqualTo(2);
        await Assert.That(nodes[0].Purposes).IsEqualTo(BotTravelPurpose.Merchant | BotTravelPurpose.Auction | BotTravelPurpose.Mail);
        await Assert.That(nodes[0].Points.Count).IsEqualTo(3);
        await Assert.That(nodes[1].Purposes).IsEqualTo(BotTravelPurpose.Mail);
        await Assert.That(nodeOfPoint).IsEquivalentTo(new[] { 0, 0, 1, 0 });
    }

    [Test]
    public async Task Cluster_ThingsAcrossACellBorder_StillJoin()
    {
        // 29 and 31 lie in different cells of a 30 m grid
        var points = new List<BotTravelPoint>
        {
            new(new JVector(29, 29, 0), BotTravelPurpose.Merchant),
            new(new JVector(31, 31, 0), BotTravelPurpose.Merchant),
            new(new JVector(-1, -1, 0), BotTravelPurpose.Merchant)
        };

        var nodes = BotTravelRules.Cluster(points, 30f, out _);

        await Assert.That(nodes.Count).IsEqualTo(2);
        await Assert.That(nodes[0].Points.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Cluster_QuestGivers_GiveThePlaceItsLevelRange()
    {
        var points = new List<BotTravelPoint>
        {
            new(new JVector(0, 0, 0), BotTravelPurpose.QuestHub, 12),
            new(new JVector(5, 0, 0), BotTravelPurpose.QuestHub, 7),
            new(new JVector(0, 5, 0), BotTravelPurpose.Merchant, 99),
            new(new JVector(5, 5, 0), BotTravelPurpose.QuestHub, 15)
        };

        var nodes = BotTravelRules.Cluster(points, 30f, out _);

        await Assert.That(nodes.Count).IsEqualTo(1);
        await Assert.That(nodes[0].MinLevel).IsEqualTo(7);
        await Assert.That(nodes[0].MaxLevel).IsEqualTo(15);
    }

    [Test]
    public async Task NearestPoint_SeveralOfAKind_PicksTheClosestOfThatKind()
    {
        var points = new List<BotTravelPoint>
        {
            new(new JVector(0, 0, 0), BotTravelPurpose.Merchant, 0, 1),
            new(new JVector(20, 0, 0), BotTravelPurpose.Merchant, 0, 2),
            new(new JVector(25, 0, 0), BotTravelPurpose.Auction, 0, 3)
        };
        var node = BotTravelRules.Cluster(points, 30f, out _)[0];

        var merchant = BotTravelRules.NearestPoint(node, new JVector(30, 0, 0), BotTravelPurpose.Merchant);
        var mailbox = BotTravelRules.NearestPoint(node, new JVector(30, 0, 0), BotTravelPurpose.Mail);
        var filtered = BotTravelRules.NearestPoint(node, new JVector(30, 0, 0), BotTravelPurpose.Merchant, point => point.TemplateId != 2);

        await Assert.That(merchant.Value.TemplateId).IsEqualTo(2u);
        await Assert.That(mailbox).IsNull();
        await Assert.That(filtered.Value.TemplateId).IsEqualTo(1u);
    }

    [Test]
    public async Task Thin_DensePoints_KeepsPointsASpacingApartWithoutTheEnds()
    {
        var points = Enumerable.Range(0, 11).Select(i => new JVector(i * 10, 0, 0)).ToList();

        var kept = BotTravelRules.Thin(points, 40f);

        await Assert.That(kept.Select(point => point.X)).IsEquivalentTo(new[] { 40f });
        await Assert.That(BotTravelRules.Thin(points, 25f).Select(point => point.X)).IsEquivalentTo(new[] { 30f, 60f });
        await Assert.That(BotTravelRules.Thin(points.Take(2).ToList(), 5f).Count).IsEqualTo(0);
    }

    [Test]
    public async Task TransferHops_OnePart_IsDrivenBothWays()
    {
        var route = new List<JVector> { new(0, 0, 0), new(100, 0, 0), new(100, 100, 0) };

        var hops = BotTravelRules.TransferHops([route], 40f);

        await Assert.That(hops.Count).IsEqualTo(2);
        await Assert.That(hops[0].From).IsEqualTo(new JVector(0, 0, 0));
        await Assert.That(hops[0].To).IsEqualTo(new JVector(100, 100, 0));
        await Assert.That(hops[0].Length).IsEqualTo(200f).Within(0.001f);
        await Assert.That(hops[1].From).IsEqualTo(new JVector(100, 100, 0));
        await Assert.That(hops[1].To).IsEqualTo(new JVector(0, 0, 0));
        await Assert.That(hops[0].Via.Count).IsEqualTo(1);
    }

    [Test]
    public async Task TransferHops_SeveralParts_AreDrivenInOrderAndBackToTheStart()
    {
        var first = new List<JVector> { new(0, 0, 0), new(300, 0, 0) };
        var second = new List<JVector> { new(300, 0, 0), new(300, 400, 0) };

        var hops = BotTravelRules.TransferHops([first, second, new List<JVector>()], 40f);

        await Assert.That(hops.Count).IsEqualTo(3);
        await Assert.That(hops[1].From).IsEqualTo(new JVector(300, 0, 0));
        await Assert.That(hops[2].From).IsEqualTo(new JVector(300, 400, 0));
        await Assert.That(hops[2].To).IsEqualTo(new JVector(0, 0, 0));
        await Assert.That(hops[2].Length).IsEqualTo(500f).Within(0.001f);
    }

    [Test]
    public async Task IsAirborne_MostPointsHighUp_IsTrue()
    {
        await Assert.That(BotTravelRules.IsAirborne([0f, 40f, 60f, 55f], 12f)).IsTrue();
        await Assert.That(BotTravelRules.IsAirborne([0f, 1f, 30f, 2f], 12f)).IsFalse();
        await Assert.That(BotTravelRules.IsAirborne([], 12f)).IsFalse();
    }

    [Test]
    public async Task StandOff_ComingFromAfar_StopsShortOfTheTarget()
    {
        var spot = BotTravelRules.StandOff(new JVector(0, 0, 0), new JVector(10, 0, 7), 2.5f);
        var alreadyThere = BotTravelRules.StandOff(new JVector(9, 0, 1), new JVector(10, 0, 7), 2.5f);

        await Assert.That(spot.X).IsEqualTo(7.5f).Within(0.001f);
        await Assert.That(spot.Z).IsEqualTo(7f).Within(0.001f);
        await Assert.That(alreadyThere).IsEqualTo(new JVector(9, 0, 1));
    }

    [Test]
    [Arguments(2f, true, true)]
    [Arguments(20f, true, false)]
    [Arguments(20f, false, true)]
    [Arguments(40f, false, false)]
    public async Task Reached_StoppingOrPassing_PassingCountsFromFurtherAway(float distance, bool stopsHere, bool expected)
    {
        await Assert.That(BotTravelRules.Reached(distance, stopsHere, 3f, 28f)).IsEqualTo(expected);
    }

    [Test]
    public async Task FindRoute_GoalWithinWalkingDistance_IsOneLegStraightThere()
    {
        var map = Map(1000f, [new JVector(200, 300, 0)]);

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(400, 0, 0), s_onFoot);

        await Assert.That(legs.Count).IsEqualTo(1);
        await Assert.That(legs[0].Kind).IsEqualTo(BotTravelLegKind.Walk);
        await Assert.That(legs[0].To).IsEqualTo(new JVector(400, 0, 0));
        await Assert.That(legs[0].ToNode).IsEqualTo(-1);
        await Assert.That(legs[0].Seconds).IsEqualTo(80f).Within(0.001f);
    }

    [Test]
    public async Task FindRoute_LongWalkWithAMount_IsAMountLeg()
    {
        var map = Map(1000f, []);

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(400, 0, 0), s_rider);

        await Assert.That(legs.Count).IsEqualTo(1);
        await Assert.That(legs[0].Kind).IsEqualTo(BotTravelLegKind.Mount);
    }

    [Test]
    public async Task FindRoute_GoalTooFarToWalkStraight_GoesFromPlaceToPlace()
    {
        var map = Map(500f, [new JVector(400, 0, 0), new JVector(800, 0, 0), new JVector(400, 300, 0)]);

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(1200, 0, 0), s_onFoot);

        await Assert.That(legs.Count).IsEqualTo(3);
        await Assert.That(legs.Select(leg => leg.ToNode)).IsEquivalentTo(new[] { 0, 1, -1 });
        await Assert.That(legs.Sum(leg => leg.Seconds)).IsEqualTo(240f).Within(0.01f);
    }

    [Test]
    public async Task FindRoute_NoChainOfPlaces_IsNull()
    {
        var map = Map(500f, [new JVector(400, 0, 0)]);

        await Assert.That(map.FindRoute(new JVector(0, 0, 0), new JVector(5000, 0, 0), s_onFoot)).IsNull();
    }

    [Test]
    public async Task FindRoute_SamePoint_IsAnEmptyTrip()
    {
        var map = Map(500f, []);

        var legs = map.FindRoute(new JVector(10, 10, 0), new JVector(10, 10, 0), s_onFoot);

        await Assert.That(legs).IsNotNull();
        await Assert.That(legs.Count).IsEqualTo(0);
    }

    [Test]
    public async Task FindRoute_RideIsQuicker_TakesTheRideAndKeepsItsWaypoints()
    {
        // Two stops 4 km apart, too far to walk in one go, joined by a ride of 100 seconds
        var via = new List<JVector> { new(2000, 50, 0) };
        var map = Map(500f, [new JVector(100, 0, 0), new JVector(4100, 0, 0)],
            new BotTravelLink(0, 1, BotTravelLegKind.Transfer, 100f, via));

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(4200, 0, 0), s_onFoot);

        await Assert.That(legs.Select(leg => leg.Kind)).IsEquivalentTo(new[] { BotTravelLegKind.Walk, BotTravelLegKind.Transfer, BotTravelLegKind.Walk });
        await Assert.That(legs[1].From).IsEqualTo(new JVector(100, 0, 0));
        await Assert.That(legs[1].To).IsEqualTo(new JVector(4100, 0, 0));
        await Assert.That(legs[1].Via.Count).IsEqualTo(1);
        await Assert.That(legs.Sum(leg => leg.Seconds)).IsEqualTo(140f).Within(0.01f);
    }

    [Test]
    public async Task FindRoute_RideIsSlowerThanWalking_Walks()
    {
        var map = Map(500f, [new JVector(100, 0, 0), new JVector(400, 0, 0)],
            new BotTravelLink(0, 1, BotTravelLegKind.Transfer, 900f));

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(450, 0, 0), s_onFoot);

        await Assert.That(legs.Count).IsEqualTo(1);
        await Assert.That(legs[0].Kind).IsEqualTo(BotTravelLegKind.Walk);
    }

    [Test]
    public async Task FindRoute_RideAgainstItsDirection_IsNotTaken()
    {
        var map = Map(500f, [new JVector(100, 0, 0), new JVector(4100, 0, 0)],
            new BotTravelLink(1, 0, BotTravelLegKind.Transfer, 100f));

        await Assert.That(map.FindRoute(new JVector(0, 0, 0), new JVector(4200, 0, 0), s_onFoot)).IsNull();
    }

    [Test]
    public async Task FindRoute_TransportLeavesLater_CountsTheWait()
    {
        var map = RideMap();
        var options = s_onFoot with { RideDeparture = (_, seconds) => MathF.Max(seconds, 60f) };

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(4200, 0, 0), options);

        // 20 seconds to the stop, 40 seconds there, 100 seconds aboard
        await Assert.That(legs.Select(leg => leg.Kind)).IsEquivalentTo(new[] { BotTravelLegKind.Walk, BotTravelLegKind.Ride, BotTravelLegKind.Walk });
        await Assert.That(legs[1].Seconds).IsEqualTo(140f).Within(0.01f);
        await Assert.That(legs[1].Ride).IsEqualTo(s_ride);
    }

    [Test]
    public async Task FindRoute_TransportNeverLeavesOrNoRidesWanted_DoesNotRide()
    {
        var map = RideMap();

        await Assert.That(map.FindRoute(new JVector(0, 0, 0), new JVector(4200, 0, 0), s_onFoot)).IsNull();
        await Assert.That(map.FindRoute(new JVector(0, 0, 0), new JVector(4200, 0, 0), s_onFoot with { RideDeparture = (_, _) => float.PositiveInfinity })).IsNull();
    }

    [Test]
    [Arguments(0f, BotTravelLegKind.Walk)]
    [Arguments(0.5f, BotTravelLegKind.Ride)]
    public async Task FindRoute_RideTakesALittleLonger_IsTakenByWhoLikesIt(float weight, BotTravelLegKind expected)
    {
        // 80 seconds on foot from stop to stop, 100 seconds with the transport
        var map = Map(500f, [new JVector(100, 0, 0), new JVector(500, 0, 0)], new BotTravelLink(0, 1, BotTravelLegKind.Ride, 100f, null, s_ride));
        var options = s_onFoot with { RideDeparture = (_, seconds) => seconds, RideWeight = weight };

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(600, 0, 0), options);

        await Assert.That(legs.Any(leg => leg.Kind == BotTravelLegKind.Ride)).IsEqualTo(expected == BotTravelLegKind.Ride);
    }

    [Test]
    public async Task FindRoute_RecallPointNearTheGoal_RecallsFirst()
    {
        var map = Map(500f, []);
        var options = s_onFoot with { RecallPoint = new JVector(9000, 0, 0), RecallSeconds = 10f };

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(9100, 0, 0), options);

        await Assert.That(legs.Select(leg => leg.Kind)).IsEquivalentTo(new[] { BotTravelLegKind.Recall, BotTravelLegKind.Walk });
        await Assert.That(legs[0].To).IsEqualTo(new JVector(9000, 0, 0));
        await Assert.That(legs[1].From).IsEqualTo(new JVector(9000, 0, 0));
    }

    [Test]
    public async Task FindRoute_RecallPointOutOfTheWay_IsNotUsed()
    {
        var map = Map(500f, []);
        var options = s_onFoot with { RecallPoint = new JVector(9000, 0, 0), RecallSeconds = 10f };

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(30, 0, 0), options);

        await Assert.That(legs.Count).IsEqualTo(1);
        await Assert.That(legs[0].Kind).IsEqualTo(BotTravelLegKind.Walk);
    }

    [Test]
    public async Task Nearest_SeveralPlaces_PicksTheClosestWithThatPurposeInReach()
    {
        var points = new List<BotTravelPoint>
        {
            new(new JVector(100, 0, 0), BotTravelPurpose.Auction),
            new(new JVector(300, 0, 0), BotTravelPurpose.Merchant),
            new(new JVector(900, 0, 0), BotTravelPurpose.Merchant),
            new(new JVector(5000, 0, 0), BotTravelPurpose.Mail)
        };
        var map = new BotTravelMap(BotTravelRules.Cluster(points, 30f, out _), [], 1000f);

        await Assert.That(map.Nearest(new JVector(0, 0, 0), BotTravelPurpose.Merchant, 0, 0, 2000f).Id).IsEqualTo(1);
        await Assert.That(map.Nearest(new JVector(800, 0, 0), BotTravelPurpose.Merchant, 0, 0, 2000f).Id).IsEqualTo(2);
        await Assert.That(map.Nearest(new JVector(0, 0, 0), BotTravelPurpose.Mail, 0, 0, 2000f)).IsNull();
        await Assert.That(map.Nearest(new JVector(0, 0, 0), BotTravelPurpose.Merchant, 0, 0, 2000f, point => point.Position.X > 500).Id).IsEqualTo(2);
    }

    [Test]
    public async Task Nearest_QuestHubForALevel_SkipsHubsThatDoNotFit()
    {
        var points = new List<BotTravelPoint>
        {
            new(new JVector(100, 0, 0), BotTravelPurpose.QuestHub, 30),
            new(new JVector(400, 0, 0), BotTravelPurpose.QuestHub, 1),
            new(new JVector(700, 0, 0), BotTravelPurpose.QuestHub, 10),
            new(new JVector(705, 0, 0), BotTravelPurpose.QuestHub, 14)
        };
        var map = new BotTravelMap(BotTravelRules.Cluster(points, 30f, out _), [], 1000f);

        await Assert.That(map.Nearest(new JVector(0, 0, 0), BotTravelPurpose.QuestHub, 12, 5, 2000f).Id).IsEqualTo(2);
        await Assert.That(map.Nearest(new JVector(0, 0, 0), BotTravelPurpose.QuestHub, 0, 5, 2000f).Id).IsEqualTo(0);
        await Assert.That(map.Nearest(new JVector(0, 0, 0), BotTravelPurpose.QuestHub, 50, 5, 2000f)).IsNull();
    }

    [Test]
    public async Task FindRoute_PortalPointNearTheGoal_OpensAPortalToTheNearestOne()
    {
        var map = Map(500f, []);
        var options = s_onFoot with { PortalPoints = [new JVector(5000, 0, 0), new JVector(9000, 0, 0)], PortalSeconds = 250f };

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(9100, 0, 0), options);

        await Assert.That(legs.Select(leg => leg.Kind)).IsEquivalentTo(new[] { BotTravelLegKind.Portal, BotTravelLegKind.Walk });
        await Assert.That(legs[0].To).IsEqualTo(new JVector(9000, 0, 0));
        await Assert.That(legs[1].From).IsEqualTo(new JVector(9000, 0, 0));
    }

    [Test]
    public async Task FindRoute_WalkIsQuickerThanAPortal_Walks()
    {
        var map = Map(500f, []);
        var options = s_onFoot with { PortalPoints = [new JVector(400, 0, 0)], PortalSeconds = 250f };

        var legs = map.FindRoute(new JVector(0, 0, 0), new JVector(450, 0, 0), options);

        await Assert.That(legs.Count).IsEqualTo(1);
        await Assert.That(legs[0].Kind).IsEqualTo(BotTravelLegKind.Walk);
    }
}
