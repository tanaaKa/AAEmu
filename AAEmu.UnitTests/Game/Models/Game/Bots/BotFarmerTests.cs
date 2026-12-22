using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.CommonFarm.Static;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotFarmerTests
{
    private static readonly List<BotFarmSite> s_farms =
    [
        new(966, FarmGroupKind.Farm, new JVector(1000, 1000, 50), 40),
        new(967, FarmGroupKind.Ranch, new JVector(110, 100, 50), 40),
        new(968, FarmGroupKind.Nursery, new JVector(300, 100, 50), 40),
        new(974, FarmGroupKind.Stable, new JVector(100, 120, 50), 40)
    ];

    [Test]
    public async Task IsPlantableKind_FieldsAndNurseries_AreTheOnlyOnes()
    {
        await Assert.That(BotFarmerRules.IsPlantableKind(FarmGroupKind.Farm)).IsTrue();
        await Assert.That(BotFarmerRules.IsPlantableKind(FarmGroupKind.Nursery)).IsTrue();
        await Assert.That(BotFarmerRules.IsPlantableKind(FarmGroupKind.Ranch)).IsFalse();
        await Assert.That(BotFarmerRules.IsPlantableKind(FarmGroupKind.Stable)).IsFalse();
        await Assert.That(BotFarmerRules.IsPlantableKind(FarmGroupKind.Invalid)).IsFalse();
    }

    [Test]
    public async Task NearestFarm_RanchIsNearer_PicksTheNurseryItCanPlantOn()
    {
        var index = BotFarmerRules.NearestFarm(s_farms, new JVector(100, 100, 50), 600);

        await Assert.That(index).IsEqualTo(2);
    }

    [Test]
    public async Task NearestFarm_TwoInReach_PicksTheNearer()
    {
        var index = BotFarmerRules.NearestFarm(s_farms, new JVector(900, 900, 50), 2000);

        await Assert.That(index).IsEqualTo(0);
    }

    [Test]
    public async Task NearestFarm_AllTooFar_ReturnsMinusOne()
    {
        await Assert.That(BotFarmerRules.NearestFarm(s_farms, new JVector(100, 100, 50), 150)).IsEqualTo(-1);
        await Assert.That(BotFarmerRules.NearestFarm([], new JVector(100, 100, 50), 600)).IsEqualTo(-1);
        await Assert.That(BotFarmerRules.NearestFarm(null, new JVector(100, 100, 50), 600)).IsEqualTo(-1);
    }

    [Test]
    public async Task NearestFarm_HeightDiffers_IsNotCounted()
    {
        var index = BotFarmerRules.NearestFarm(s_farms, new JVector(300, 100, 900), 10);

        await Assert.That(index).IsEqualTo(2);
    }

    [Test]
    public async Task Centroid_Square_IsItsMiddle()
    {
        List<JVector> corners = [new(0, 0, 10), new(10, 0, 10), new(10, 10, 20), new(0, 10, 20)];

        var center = BotFarmerRules.Centroid(corners);

        await Assert.That(center.X).IsEqualTo(5f).Within(0.001f);
        await Assert.That(center.Y).IsEqualTo(5f).Within(0.001f);
        await Assert.That(center.Z).IsEqualTo(15f).Within(0.001f);
        await Assert.That(BotFarmerRules.Radius(corners, center)).IsEqualTo(MathF.Sqrt(50)).Within(0.001f);
    }

    [Test]
    public async Task Centroid_NoPoints_IsZero()
    {
        await Assert.That(BotFarmerRules.Centroid([])).IsEqualTo(JVector.Zero);
        await Assert.That(BotFarmerRules.Centroid(null)).IsEqualTo(JVector.Zero);
        await Assert.That(BotFarmerRules.Radius(null, JVector.Zero)).IsEqualTo(0f);
    }

    [Test]
    public async Task LayoutSpots_FreeGround_GivesTheWantedNumberSpacedApart()
    {
        var center = new JVector(100, 200, 30);

        var spots = BotFarmerRules.LayoutSpots(center, 4, 1.5f, [], 1.3f);

        await Assert.That(spots.Count).IsEqualTo(4);
        foreach (var spot in spots)
        {
            // Never where the bot stands
            await Assert.That(BotFarmerRules.Distance2D(spot, center) > 0.5f).IsTrue();
            await Assert.That(spot.Z).IsEqualTo(30f);
        }

        for (var i = 0; i < spots.Count; i++)
        {
            for (var j = i + 1; j < spots.Count; j++)
                await Assert.That(BotFarmerRules.Distance2D(spots[i], spots[j]) >= 1.499f).IsTrue();
        }
    }

    [Test]
    public async Task LayoutSpots_FreeGround_NearestSpotsFirst()
    {
        var center = new JVector(0, 0, 0);

        var spots = BotFarmerRules.LayoutSpots(center, 6, 2f, [], 1f);

        await Assert.That(spots.Count).IsEqualTo(6);
        for (var i = 1; i < spots.Count; i++)
            await Assert.That(BotFarmerRules.Distance2D(spots[i], center) >= BotFarmerRules.Distance2D(spots[i - 1], center) - 0.001f).IsTrue();
    }

    [Test]
    public async Task LayoutSpots_SpotTaken_IsSkipped()
    {
        var center = new JVector(0, 0, 0);
        var free = BotFarmerRules.LayoutSpots(center, 4, 1.5f, [], 1.3f);
        List<JVector> taken = [new(free[0].X + 0.2f, free[0].Y, 0), new(free[1].X, free[1].Y - 0.3f, 5)];

        var spots = BotFarmerRules.LayoutSpots(center, 4, 1.5f, taken, 1.3f);

        await Assert.That(spots.Count).IsEqualTo(4);
        foreach (var spot in spots)
        {
            foreach (var other in taken)
                await Assert.That(BotFarmerRules.Distance2D(spot, other) >= 1.3f).IsTrue();
        }
    }

    [Test]
    public async Task LayoutSpots_EverythingTaken_GivesNothing()
    {
        var center = new JVector(0, 0, 0);
        var all = BotFarmerRules.LayoutSpots(center, 100, 1.5f, [], 0f);

        var spots = BotFarmerRules.LayoutSpots(center, 4, 1.5f, all, 1f);

        await Assert.That(spots.Count).IsEqualTo(0);
    }

    [Test]
    public async Task LayoutSpots_NothingWanted_GivesNothing()
    {
        await Assert.That(BotFarmerRules.LayoutSpots(JVector.Zero, 0, 1.5f, [], 1f).Count).IsEqualTo(0);
        await Assert.That(BotFarmerRules.LayoutSpots(JVector.Zero, 4, 0f, [], 1f).Count).IsEqualTo(0);
        await Assert.That(BotFarmerRules.LayoutSpots(JVector.Zero, 4, 1.5f, null, 1f).Count).IsEqualTo(4);
    }

    [Test]
    [Arguments(500, 10, 100, false, true)]
    [Arguments(110, 10, 100, false, true)]
    [Arguments(109, 10, 100, false, false)]
    [Arguments(0, 10, 100, false, false)]
    [Arguments(5, 10, 0, false, false)]
    [Arguments(10, 10, 0, false, true)]
    [Arguments(10, 10, -50, false, true)]
    [Arguments(0, 10, 100, true, true)]
    [Arguments(0, 0, 100, false, true)]
    public async Task CanAffordLabor_LaborCostAndReserve_KeepsTheReserve(int labor, int cost, int reserve, bool freeLabor, bool expected)
    {
        await Assert.That(BotFarmerRules.CanAffordLabor(labor, cost, reserve, freeLabor)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(1000L, 100, 4, 4)]
    [Arguments(250L, 100, 4, 2)]
    [Arguments(99L, 100, 4, 0)]
    [Arguments(0L, 0, 4, 4)]
    [Arguments(-5L, 100, 4, 0)]
    [Arguments(1000L, 100, 0, 0)]
    public async Task SeedsAffordable_MoneyAndPrice_BuysWhatTheMoneyAllows(long money, int price, int wanted, int expected)
    {
        await Assert.That(BotFarmerRules.SeedsAffordable(money, price, wanted)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(0, 6, 4, 4)]
    [Arguments(4, 6, 4, 2)]
    [Arguments(6, 6, 4, 0)]
    [Arguments(9, 6, 4, 0)]
    [Arguments(0, 2, 4, 2)]
    public async Task PlantsToPlace_SomeInTheGround_FillsUpToTheLimit(int planted, int maxPlants, int perVisit, int expected)
    {
        await Assert.That(BotFarmerRules.PlantsToPlace(planted, maxPlants, perVisit)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsRipe_SeedlingOffersAUse_IsNotRipe()
    {
        await Assert.That(BotFarmerRules.IsRipe(12345, 7, 7)).IsFalse();
    }

    [Test]
    public async Task IsRipe_GrownAndHarvestable_IsRipe()
    {
        await Assert.That(BotFarmerRules.IsRipe(12345, 9, 7)).IsTrue();
    }

    [Test]
    public async Task IsRipe_StillGrowing_IsNotRipe()
    {
        await Assert.That(BotFarmerRules.IsRipe(0, 8, 7)).IsFalse();
    }

    [Test]
    public async Task MayHarvest_OwnPlant_IsAllowed()
    {
        await Assert.That(BotFarmerRules.MayHarvest(true, 42, 42, false)).IsTrue();
    }

    [Test]
    public async Task MayHarvest_SomeoneElsesPlant_IsNotAllowed()
    {
        await Assert.That(BotFarmerRules.MayHarvest(true, 41, 42, false)).IsFalse();
    }

    [Test]
    public async Task MayHarvest_PlantOfNobody_IsFreeForAll()
    {
        await Assert.That(BotFarmerRules.MayHarvest(false, 0, 42, true)).IsTrue();
    }

    [Test]
    public async Task MayHarvest_PlantOnAHouse_IsNotAllowed()
    {
        await Assert.That(BotFarmerRules.MayHarvest(false, 42, 42, false)).IsFalse();
        await Assert.That(BotFarmerRules.MayHarvest(false, 0, 42, false)).IsFalse();
    }

    [Test]
    public async Task NearestRipe_NearerOneStillGrows_PicksTheRipeOne()
    {
        List<(JVector Position, bool Ripe)> plants =
        [
            (new JVector(1, 0, 0), false),
            (new JVector(50, 0, 0), true),
            (new JVector(20, 0, 0), true)
        ];

        await Assert.That(BotFarmerRules.NearestRipe(plants, JVector.Zero, 600)).IsEqualTo(2);
    }

    [Test]
    public async Task NearestRipe_RipeOneTooFar_ReturnsMinusOne()
    {
        List<(JVector Position, bool Ripe)> plants = [(new JVector(1, 0, 0), false), (new JVector(700, 0, 0), true)];

        await Assert.That(BotFarmerRules.NearestRipe(plants, JVector.Zero, 600)).IsEqualTo(-1);
        await Assert.That(BotFarmerRules.NearestRipe([], JVector.Zero, 600)).IsEqualTo(-1);
        await Assert.That(BotFarmerRules.NearestRipe(null, JVector.Zero, 600)).IsEqualTo(-1);
    }

    [Test]
    public async Task PointTowards_AnyFraction_StaysAwayFromTheCorner()
    {
        var center = new JVector(0, 0, 10);
        var corner = new JVector(100, 0, 20);

        var middle = BotFarmerRules.PointTowards(center, corner, 0f);
        var far = BotFarmerRules.PointTowards(center, corner, 1f);
        var beyond = BotFarmerRules.PointTowards(center, corner, 5f);

        await Assert.That(middle.X).IsEqualTo(0f).Within(0.001f);
        await Assert.That(far.X).IsEqualTo(70f).Within(0.001f);
        await Assert.That(far.Z).IsEqualTo(17f).Within(0.001f);
        await Assert.That(beyond.X).IsEqualTo(70f).Within(0.001f);
    }

    [Test]
    public async Task HarvestFuncs_GatherersList_CoversCropsAndTrees()
    {
        // The farmer harvests with the funcs the gatherer knows, these are the ones farm plants use
        await Assert.That(BotGatherer.IsGatherFunc("DoodadFuncCropHarvest")).IsTrue();
        await Assert.That(BotGatherer.IsGatherFunc("DoodadFuncCerealHarvest")).IsTrue();
        await Assert.That(BotGatherer.IsGatherFunc("DoodadFuncFruitPick")).IsTrue();
        await Assert.That(BotGatherer.IsGatherFunc("DoodadFuncCutdown")).IsTrue();
        await Assert.That(BotGatherer.IsGatherFunc("DoodadFuncGrowth")).IsFalse();
    }

    [Test]
    public async Task Config_Defaults_FarmingIsOnWithAReserve()
    {
        var config = new BotsConfig();

        await Assert.That(config.Farm).IsTrue();
        await Assert.That(config.FarmMaxPlants >= config.FarmPlantsPerVisit).IsTrue();
        await Assert.That(config.LaborReserve).IsEqualTo(100);
        await Assert.That(config.FarmSeedPrice).IsEqualTo(0);
    }
}
