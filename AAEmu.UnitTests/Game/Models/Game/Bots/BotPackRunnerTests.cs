using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Items.Templates;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotPackRunnerTests
{
    private static bool Start(bool enabled = true, int level = 20, int minLevel = 10, bool inParty = false, bool questing = false,
        bool mayLeaveQuest = false, bool canSell = true, int activeRuns = 0, int maxActiveRuns = 50, double roll = 0.0, int chancePercent = 10)
    {
        return BotPackRunner.ShouldStartRun(enabled, level, minLevel, inParty, questing, mayLeaveQuest, canSell, activeRuns, maxActiveRuns,
            roll, chancePercent);
    }

    [Test]
    public async Task ShouldStartRun_FreeBotWithLuckyRoll_Starts()
    {
        await Assert.That(Start()).IsTrue();
    }

    [Test]
    public async Task ShouldStartRun_SwitchedOff_DoesNotStart()
    {
        await Assert.That(Start(enabled: false)).IsFalse();
    }

    [Test]
    public async Task ShouldStartRun_BelowMinimumLevel_DoesNotStart()
    {
        await Assert.That(Start(level: 9)).IsFalse();
        await Assert.That(Start(level: 10)).IsTrue();
    }

    [Test]
    public async Task ShouldStartRun_InParty_DoesNotStart()
    {
        await Assert.That(Start(inParty: true)).IsFalse();
    }

    [Test]
    public async Task ShouldStartRun_Questing_OnlyStartsWhenQuestsMayWait()
    {
        await Assert.That(Start(questing: true)).IsFalse();
        await Assert.That(Start(questing: true, mayLeaveQuest: true)).IsTrue();
    }

    [Test]
    public async Task ShouldStartRun_NoLaborForTheSale_DoesNotStart()
    {
        await Assert.That(Start(canSell: false)).IsFalse();
    }

    [Test]
    public async Task ShouldStartRun_EnoughBotsCarrying_DoesNotStart()
    {
        await Assert.That(Start(activeRuns: 50)).IsFalse();
        await Assert.That(Start(activeRuns: 49)).IsTrue();
        await Assert.That(Start(activeRuns: 5000, maxActiveRuns: 0)).IsTrue();
    }

    [Test]
    [Arguments(0.0, 10, true)]
    [Arguments(0.099, 10, true)]
    [Arguments(0.1, 10, false)]
    [Arguments(0.99, 10, false)]
    [Arguments(0.0, 0, false)]
    [Arguments(0.999, 100, true)]
    public async Task ShouldStartRun_Roll_StartsWithinTheChance(double roll, int chancePercent, bool expected)
    {
        await Assert.That(Start(roll: roll, chancePercent: chancePercent)).IsEqualTo(expected);
    }

    [Test]
    public async Task ChooseTrader_NoCandidates_PicksNone()
    {
        await Assert.That(BotPackRunner.ChooseTrader(null, 1, 0f, 3000f, true, false, 0.0)).IsEqualTo(-1);
        await Assert.That(BotPackRunner.ChooseTrader([], 1, 0f, 3000f, true, false, 0.0)).IsEqualTo(-1);
    }

    [Test]
    public async Task ChooseTrader_OtherZoneInReach_IsPreferredOverABetterPayingOneInTheSameZone()
    {
        BotPackTrader[] candidates =
        [
            new(400f, 1, 90000, true), // same zone, pays a lot
            new(1500f, 2, 30000, true)
        ];

        for (var roll = 0.0; roll < 1.0; roll += 0.1)
            await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, true, true, roll)).IsEqualTo(1);
    }

    [Test]
    public async Task ChooseTrader_OnlySameZone_DependsOnTheSetting()
    {
        BotPackTrader[] candidates = [new(800f, 1, 20000, true)];

        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, 0.0)).IsEqualTo(-1);
        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, true, true, 0.0)).IsEqualTo(0);
    }

    [Test]
    public async Task ChooseTrader_TooFarOrTooNear_IsLeftOut()
    {
        BotPackTrader[] candidates =
        [
            new(3500f, 2, 90000, true),
            new(100f, 3, 90000, true),
            new(2000f, 4, 10000, true)
        ];

        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, 0.0)).IsEqualTo(2);
    }

    [Test]
    public async Task ChooseTrader_PaysNothingOrInItems_IsLeftOut()
    {
        BotPackTrader[] candidates =
        [
            new(1000f, 2, 0, true),
            new(1000f, 3, 50000, false),
            new(2500f, 4, 10000, true)
        ];

        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, 0.0)).IsEqualTo(2);
        // With item payments allowed the nearer, better paying one wins
        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, false, 0.0)).IsEqualTo(1);
    }

    [Test]
    public async Task ChooseTrader_LowRoll_PicksTheOneThatPaysMostForTheWalk()
    {
        BotPackTrader[] candidates =
        [
            new(2500f, 2, 30000, true), // 10 a meter
            new(500f, 3, 20000, true),  // 20 a meter
            new(1500f, 4, 30000, true)  // 15 a meter
        ];

        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, 0.0)).IsEqualTo(1);
        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, 0.5)).IsEqualTo(2);
        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, 0.99)).IsEqualTo(0);
    }

    [Test]
    public async Task ChooseTrader_ManyCandidates_OnlyTheBestFewAreEverPicked()
    {
        var candidates = new List<BotPackTrader>();
        for (var i = 0; i < 10; i++)
            candidates.Add(new BotPackTrader(1000f, 2, 10000 + i * 1000, true));

        var picked = new HashSet<int>();
        for (var roll = 0.0; roll <= 1.0; roll += 0.01)
            picked.Add(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, roll));

        await Assert.That(picked.SetEquals([9, 8, 7])).IsTrue();
    }

    [Test]
    public async Task ChooseTrader_EqualWorth_PicksTheFirstOne()
    {
        BotPackTrader[] candidates = [new(1000f, 2, 10000, true), new(1000f, 3, 10000, true)];

        await Assert.That(BotPackRunner.ChooseTrader(candidates, 1, 300f, 3000f, false, true, 0.0)).IsEqualTo(0);
    }

    [Test]
    public async Task TraderWorth_SamePayment_NearerIsWorthMore()
    {
        var near = BotPackRunner.TraderWorth(new BotPackTrader(500f, 2, 10000, true));
        var far = BotPackRunner.TraderWorth(new BotPackTrader(2500f, 2, 10000, true));

        await Assert.That(near > far).IsTrue();
        await Assert.That(near).IsEqualTo(10.0);
    }

    [Test]
    public async Task BasePrice_ProfitRatioAndRefund_MatchTheServersSum()
    {
        // floor(profit * ratio / 1000) + refund
        await Assert.That(BotPackRunner.BasePrice(40000, 1000, 2500)).IsEqualTo(42500);
        await Assert.That(BotPackRunner.BasePrice(40000, 750, 0)).IsEqualTo(30000);
        await Assert.That(BotPackRunner.BasePrice(0, 1000, 0)).IsEqualTo(0);
        await Assert.That(BotPackRunner.BasePrice(1001, 500, -5)).IsEqualTo(500);
    }

    [Test]
    public async Task ExpectedPayout_GoingRate_AddsInterestOnTop()
    {
        await Assert.That(BotPackRunner.ExpectedPayout(10000, 100)).IsEqualTo(10500);
        await Assert.That(BotPackRunner.ExpectedPayout(10000, 130)).IsEqualTo(13650);
        await Assert.That(BotPackRunner.ExpectedPayout(10000, 70)).IsEqualTo(7350);
        await Assert.That(BotPackRunner.ExpectedPayout(0, 130)).IsEqualTo(0);
    }

    [Test]
    [Arguments(10000L, 5000, false, 5000)]
    [Arguments(5000L, 5000, true, 5000)]
    [Arguments(4999L, 5000, false, 0)]
    [Arguments(4999L, 5000, true, -1)]
    [Arguments(0L, 0, true, 0)]
    [Arguments(100L, -20, true, 0)]
    public async Task PackCharge_MoneyAndCost_GiveWhatTheBotPays(long money, int cost, bool required, int expected)
    {
        await Assert.That(BotPackRunner.PackCharge(money, cost, required)).IsEqualTo(expected);
    }

    [Test]
    public async Task CheckRun_PackGone_IsLostWhateverElse()
    {
        var check = BotPackRunner.CheckRun(false, TimeSpan.FromHours(5), TimeSpan.FromMinutes(40), TimeSpan.FromHours(1), TimeSpan.FromMinutes(4), false);

        await Assert.That(check).IsEqualTo(BotPackRunCheck.Lost);
    }

    [Test]
    public async Task CheckRun_TookTooLong_IsTimedOut()
    {
        var check = BotPackRunner.CheckRun(true, TimeSpan.FromMinutes(41), TimeSpan.FromMinutes(40), TimeSpan.Zero, TimeSpan.FromMinutes(4), true);

        await Assert.That(check).IsEqualTo(BotPackRunCheck.TimedOut);
    }

    [Test]
    public async Task CheckRun_NoProgressOnTheRoad_IsStalled()
    {
        var check = BotPackRunner.CheckRun(true, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(4), false);

        await Assert.That(check).IsEqualTo(BotPackRunCheck.Stalled);
    }

    [Test]
    public async Task CheckRun_NoProgressAtTheTrader_Continues()
    {
        var check = BotPackRunner.CheckRun(true, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(4), true);

        await Assert.That(check).IsEqualTo(BotPackRunCheck.Continue);
    }

    [Test]
    public async Task CheckRun_OnTheWayInTime_Continues()
    {
        var check = BotPackRunner.CheckRun(true, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(40), TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(4), false);

        await Assert.That(check).IsEqualTo(BotPackRunCheck.Continue);
    }

    [Test]
    public async Task IsTradePack_BackpackTypes_OnlyTradePacksCount()
    {
        await Assert.That(BotPackRunner.IsTradePack(new BackpackTemplate { BackpackType = BackpackType.TradePack })).IsTrue();
        await Assert.That(BotPackRunner.IsTradePack(new BackpackTemplate { BackpackType = BackpackType.Glider })).IsFalse();
        await Assert.That(BotPackRunner.IsTradePack(new BackpackTemplate { BackpackType = BackpackType.Fish })).IsFalse();
        await Assert.That(BotPackRunner.IsTradePack(new ItemTemplate())).IsFalse();
        await Assert.That(BotPackRunner.IsTradePack(null)).IsFalse();
    }

    [Test]
    public async Task NewRunner_NothingStarted_IsIdleWithoutDestination()
    {
        var runner = new BotPackRunner(new Bot("Packer", 1, 1));

        await Assert.That(runner.State).IsEqualTo(BotPackRunState.Idle);
        await Assert.That(runner.IsBusy).IsFalse();
        await Assert.That(runner.IsCarrying).IsFalse();
        await Assert.That(runner.Destination.HasValue).IsFalse();
        await Assert.That(runner.DestinationZoneGroupId).IsEqualTo(0u);
        await Assert.That(runner.Status).IsEqualTo("");
    }

    [Test]
    public async Task Reset_IdleRunner_LeavesTheCountOfRunsAlone()
    {
        var before = BotPackRunner.ActiveRuns;
        var runner = new BotPackRunner(new Bot("Packer", 1, 1));

        runner.Reset();
        runner.Reset();

        await Assert.That(BotPackRunner.ActiveRuns).IsEqualTo(before);
        await Assert.That(BotPackRunner.Diagnostics).Contains("started");
    }

    [Test]
    [Arguments(5, 100000, 5000, 5000, 60, 4)]
    [Arguments(5, 11000, 5000, 5000, 60, 2)]
    [Arguments(5, 100000, 5000, 130, 60, 2)]
    [Arguments(5, 100000, 5000, 0, 0, 4)]
    [Arguments(1, 100000, 5000, 5000, 60, 0)]
    [Arguments(5, -10, 5000, 5000, 60, 0)]
    public async Task LoadSize_MoneyOrLaborIsShort_LoadsFewerPacks(int wanted, long money, int cost, int labor, int laborPerPack, int expected)
    {
        await Assert.That(BotPackRunner.LoadSize(wanted, money, cost, labor, laborPerPack)).IsEqualTo(expected);
    }
}
