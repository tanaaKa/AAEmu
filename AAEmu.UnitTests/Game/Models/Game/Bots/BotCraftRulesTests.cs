using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotCraftRulesTests
{
    private static readonly JVector[] s_square = [new(0, 0, 5), new(100, 0, 5), new(100, 100, 5), new(0, 100, 5)];
    private static readonly int[] s_vocations = [1, 3, 11, 17];

    [Test]
    public async Task Batches_ScarcestMaterialDecides()
    {
        (int, int)[] materials = [(3, 10), (1, 2)];

        await Assert.That(BotCraftRules.Batches(materials, 5)).IsEqualTo(2);
    }

    [Test]
    public async Task Batches_PlentyOfEverything_StopsAtTheMost()
    {
        (int, int)[] materials = [(1, 100)];

        await Assert.That(BotCraftRules.Batches(materials, 5)).IsEqualTo(5);
    }

    [Test]
    public async Task Batches_OneMaterialMissing_None()
    {
        (int, int)[] materials = [(3, 10), (1, 0)];

        await Assert.That(BotCraftRules.Batches(materials, 5)).IsEqualTo(0);
    }

    [Test]
    public async Task MissingCost_CountsOnlyWhatIsLacking()
    {
        (int, int, long)[] materials = [(3, 1, 100L), (2, 5, 1000L)];

        await Assert.That(BotCraftRules.MissingCost(materials)).IsEqualTo(200L);
    }

    [Test]
    public async Task WorthSelling_NeedsTheProfit()
    {
        await Assert.That(BotCraftRules.WorthSelling(1100, 1000, 10)).IsTrue();
        await Assert.That(BotCraftRules.WorthSelling(1099, 1000, 10)).IsFalse();
        await Assert.That(BotCraftRules.WorthSelling(0, 0, 10)).IsFalse();
    }

    [Test]
    public async Task WorthBuyingFor_TooMuchMissingOrTooDear_No()
    {
        await Assert.That(BotCraftRules.WorthBuyingFor(400, 1000, 5000, 50)).IsTrue();
        await Assert.That(BotCraftRules.WorthBuyingFor(600, 1000, 5000, 50)).IsFalse();
        await Assert.That(BotCraftRules.WorthBuyingFor(400, 1000, 300, 50)).IsFalse();
        await Assert.That(BotCraftRules.WorthBuyingFor(0, 1000, 5000, 50)).IsFalse();
    }

    [Test]
    public async Task FairMaterialPrice_WithinTheMarkup_Yes()
    {
        await Assert.That(BotCraftRules.FairMaterialPrice(2000, 10, 100, 200)).IsTrue();
        await Assert.That(BotCraftRules.FairMaterialPrice(2001, 10, 100, 200)).IsFalse();
        await Assert.That(BotCraftRules.FairMaterialPrice(500, 10, 0, 200)).IsFalse();
    }

    [Test]
    public async Task Score_OwnUseBeatsFavouriteVocationBeatsProfit()
    {
        var ownUse = BotCraftRules.Score(true, false, 0);
        var favourite = BotCraftRules.Score(false, true, 0);
        var profit = BotCraftRules.Score(false, false, 50_000_000);

        await Assert.That(ownUse > favourite).IsTrue();
        await Assert.That(favourite > profit).IsTrue();
        await Assert.That(profit > BotCraftRules.Score(false, false, -10)).IsTrue();
    }

    [Test]
    public async Task FavouriteVocation_SameNameSameVocation()
    {
        var first = BotCraftRules.FavouriteVocation("Mira", s_vocations);

        await Assert.That(BotCraftRules.FavouriteVocation("mira", s_vocations)).IsEqualTo(first);
        await Assert.That(s_vocations.Contains(first)).IsTrue();
        await Assert.That(BotCraftRules.FavouriteVocation("Mira", [])).IsEqualTo(0);
    }

    [Test]
    public async Task CertificatesFor_OneForEveryStartedGold()
    {
        await Assert.That(BotLandRules.CertificatesFor(0)).IsEqualTo(0);
        await Assert.That(BotLandRules.CertificatesFor(10000)).IsEqualTo(1);
        await Assert.That(BotLandRules.CertificatesFor(10001)).IsEqualTo(2);
    }

    [Test]
    public async Task MayClaim_LevelMoneyAndRoomAllNeeded()
    {
        await Assert.That(BotLandRules.MayClaim(20, 15, 5000, 4000, 3, 25)).IsTrue();
        await Assert.That(BotLandRules.MayClaim(10, 15, 5000, 4000, 3, 25)).IsFalse();
        await Assert.That(BotLandRules.MayClaim(20, 15, 3000, 4000, 3, 25)).IsFalse();
        await Assert.That(BotLandRules.MayClaim(20, 15, 5000, 4000, 25, 25)).IsFalse();
    }

    [Test]
    public async Task PickDesign_CheapestThatStandsWithoutBuilding()
    {
        (uint, int, float, long, bool)[] designs =
        [
            (1, 3, 12f, 10, true), (2, 0, 8f, 50, true), (3, 0, 4f, 50, true), (4, 0, 4f, 20, false), (5, 0, 0f, 1, true)
        ];

        await Assert.That(BotLandRules.PickDesign(designs)).IsEqualTo(3u);
        await Assert.That(BotLandRules.PickDesign([])).IsEqualTo(0u);
    }

    [Test]
    public async Task PickHouseDesign_LowestTaxThenFewestPacks()
    {
        (uint, int, float, long, bool)[] designs =
        [
            (1, 0, 8f, 1, true), (2, 30, 12f, 50, true), (3, 20, 12f, 50, true), (4, 5, 12f, 10, false), (5, 40, 14f, 80, true)
        ];

        await Assert.That(BotLandRules.PickHouseDesign(designs)).IsEqualTo(3u);
        await Assert.That(BotLandRules.PickHouseDesign([])).IsEqualTo(0u);
    }

    [Test]
    public async Task WantsHouse_SameNameSameAnswer_AndTheShareDecides()
    {
        await Assert.That(BotLandRules.WantsHouse("Mira", 30)).IsEqualTo(BotLandRules.WantsHouse("mira", 30));
        await Assert.That(BotLandRules.WantsHouse("Mira", 0)).IsFalse();
        await Assert.That(BotLandRules.WantsHouse("Mira", 100)).IsTrue();
    }

    [Test]
    public async Task DecorSpot_BetweenTheBuildingAndTheFence()
    {
        for (var i = 0; i < 20; i++)
        {
            var spot = BotLandRules.DecorSpot(i * 0.7f, i / 19f, 12f, 8f);
            var distance = MathF.Sqrt(spot.X * spot.X + spot.Y * spot.Y);

            await Assert.That(distance >= 7.99f && distance <= 11.01f).IsTrue();
        }
    }

    [Test]
    public async Task FeedPrice_NothingMissingCostsNothing()
    {
        await Assert.That(BotFarmerRules.FeedPrice(250, 4)).IsEqualTo(1000L);
        await Assert.That(BotFarmerRules.FeedPrice(250, 0)).IsEqualTo(0L);
        await Assert.That(BotFarmerRules.FeedPrice(-5, 4)).IsEqualTo(0L);
    }

    [Test]
    public async Task PlotSpots_AllCornersInsideTheArea()
    {
        var spots = BotLandRules.PlotSpots(s_square, 10f, 2f);

        await Assert.That(spots.Count > 0).IsTrue();
        foreach (var spot in spots)
        {
            await Assert.That(spot.X - 10f >= 0f && spot.X + 10f <= 100f).IsTrue();
            await Assert.That(spot.Y - 10f >= 0f && spot.Y + 10f <= 100f).IsTrue();
        }
    }

    [Test]
    public async Task PlotSpots_PlotsDoNotTouchEachOther()
    {
        var spots = BotLandRules.PlotSpots(s_square, 10f, 2f);

        for (var i = 0; i < spots.Count; i++)
        {
            for (var j = i + 1; j < spots.Count; j++)
                await Assert.That(BotLandRules.Overlaps(spots[i], 10f, spots[j], 10f, 1.9f)).IsFalse();
        }
    }

    [Test]
    public async Task PlotSpots_AreaTooSmall_None()
    {
        await Assert.That(BotLandRules.PlotSpots(s_square, 60f, 2f).Count).IsEqualTo(0);
    }

    [Test]
    public async Task Overlaps_NextToEachOtherWithTheGap_No()
    {
        await Assert.That(BotLandRules.Overlaps(new JVector(0, 0, 0), 8f, new JVector(18, 0, 0), 8f, 2f)).IsFalse();
        await Assert.That(BotLandRules.Overlaps(new JVector(0, 0, 0), 8f, new JVector(17, 0, 0), 8f, 2f)).IsTrue();
        await Assert.That(BotLandRules.Overlaps(new JVector(0, 0, 0), 8f, new JVector(17, 30, 0), 8f, 2f)).IsFalse();
    }

    [Test]
    public async Task InGarden_NotAtTheEdgeAndNotInTheMiddle()
    {
        var center = new JVector(50, 50, 0);

        await Assert.That(BotLandRules.InGarden(center, 8f, new JVector(54, 50, 0), 0.5f, 1.5f)).IsTrue();
        await Assert.That(BotLandRules.InGarden(center, 8f, new JVector(50.5f, 50.5f, 0), 0.5f, 1.5f)).IsFalse();
        await Assert.That(BotLandRules.InGarden(center, 8f, new JVector(57.8f, 50, 0), 0.5f, 1.5f)).IsFalse();
        await Assert.That(BotLandRules.InGarden(center, 8f, new JVector(70, 50, 0), 0.5f, 1.5f)).IsFalse();
    }

    [Test]
    public async Task LevelEnough_SteepGround_No()
    {
        await Assert.That(BotLandRules.LevelEnough([10f, 11f, 12f], 3f)).IsTrue();
        await Assert.That(BotLandRules.LevelEnough([10f, 14f], 3f)).IsFalse();
        await Assert.That(BotLandRules.LevelEnough([], 3f)).IsTrue();
    }
}
