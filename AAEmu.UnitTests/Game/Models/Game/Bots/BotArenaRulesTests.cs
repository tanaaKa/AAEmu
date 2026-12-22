using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotArenaRulesTests
{
    [Test]
    public async Task BotsNeeded_PlayerWaitingAlone_FillsTheMatch()
    {
        await Assert.That(BotArenaRules.BotsNeeded(1, 0, 1, 9, false)).IsEqualTo(1);
        await Assert.That(BotArenaRules.BotsNeeded(1, 0, 5, 9, false)).IsEqualTo(9);
        await Assert.That(BotArenaRules.BotsNeeded(2, 3, 5, 9, false)).IsEqualTo(5);
    }

    [Test]
    public async Task BotsNeeded_NoPlayerWaiting_OnlyWhenBotsPlayAlone()
    {
        await Assert.That(BotArenaRules.BotsNeeded(0, 0, 1, 9, false)).IsEqualTo(0);
        await Assert.That(BotArenaRules.BotsNeeded(0, 0, 1, 9, true)).IsEqualTo(2);
    }

    [Test]
    public async Task BotsNeeded_MatchFullOrLimitReached_None()
    {
        await Assert.That(BotArenaRules.BotsNeeded(2, 0, 1, 9, false)).IsEqualTo(0);
        await Assert.That(BotArenaRules.BotsNeeded(1, 9, 10, 9, false)).IsEqualTo(0);
        await Assert.That(BotArenaRules.BotsNeeded(1, 0, 0, 9, false)).IsEqualTo(0);
    }

    [Test]
    public async Task FitsLevel_TooLowOrTooFarFromThePlayer_False()
    {
        await Assert.That(BotArenaRules.FitsLevel(8, 10, 12, 10)).IsFalse();
        await Assert.That(BotArenaRules.FitsLevel(15, 10, 40, 10)).IsFalse();
    }

    [Test]
    public async Task FitsLevel_CloseEnoughOrNoLevelAsked_True()
    {
        await Assert.That(BotArenaRules.FitsLevel(15, 10, 20, 10)).IsTrue();
        await Assert.That(BotArenaRules.FitsLevel(15, 10, 0, 10)).IsTrue();
        await Assert.That(BotArenaRules.FitsLevel(15, 10, 50, 0)).IsTrue();
    }

    [Test]
    public async Task TookTooLong_PastTheLimit_True()
    {
        await Assert.That(BotArenaRules.TookTooLong(TimeSpan.FromMinutes(6), 5)).IsTrue();
        await Assert.That(BotArenaRules.TookTooLong(TimeSpan.FromMinutes(4), 5)).IsFalse();
        await Assert.That(BotArenaRules.TookTooLong(TimeSpan.FromHours(4), 0)).IsFalse();
    }

    [Test]
    public async Task ShouldAssist_AllyAttackedByAPlayerOfItsLevel_Helps()
    {
        await Assert.That(BotPvp.ShouldAssist(true, true, false, 2, 5, 80, 60)).IsTrue();
    }

    [Test]
    public async Task ShouldAssist_OffNobodyAttackedSamePartyTooStrongOrHurt_StaysOut()
    {
        await Assert.That(BotPvp.ShouldAssist(false, true, false, 2, 5, 80, 60)).IsFalse();
        await Assert.That(BotPvp.ShouldAssist(true, false, false, 2, 5, 80, 60)).IsFalse();
        await Assert.That(BotPvp.ShouldAssist(true, true, true, 2, 5, 80, 60)).IsFalse();
        await Assert.That(BotPvp.ShouldAssist(true, true, false, 9, 5, 80, 60)).IsFalse();
        await Assert.That(BotPvp.ShouldAssist(true, true, false, 2, 5, 40, 60)).IsFalse();
    }

    [Test]
    public async Task PickFocus_TakesTheWeakestAndBreaksTiesTheSameWayForEveryone()
    {
        (uint, int)[] attackers = [(30u, 80), (20u, 45), (10u, 45)];
        (uint, int)[] reversed = [(10u, 45), (20u, 45), (30u, 80)];

        await Assert.That(BotPvp.PickFocus(attackers)).IsEqualTo(10u);
        await Assert.That(BotPvp.PickFocus(reversed)).IsEqualTo(10u);
    }

    [Test]
    public async Task PickFocus_Nobody_Zero()
    {
        await Assert.That(BotPvp.PickFocus([])).IsEqualTo(0u);
    }
}
