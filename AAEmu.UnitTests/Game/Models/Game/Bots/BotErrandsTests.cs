using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotErrandsTests
{
    [Test]
    public async Task Due_BagFillingUp_IsSellBeforeAnythingElse()
    {
        var due = BotErrands.Due(true, 4, 10, true, true, 3, 99, 30, true);

        await Assert.That(due).IsEqualTo(BotErrandKind.Sell);
    }

    [Test]
    public async Task Due_BagFillingUpButSellingIsOff_IsNotSell()
    {
        var due = BotErrands.Due(false, 4, 10, true, false, 0, 0, 30, false);

        await Assert.That(due).IsEqualTo(BotErrandKind.None);
    }

    [Test]
    public async Task Due_RoomInTheBagAndNothingElse_IsNone()
    {
        var due = BotErrands.Due(true, 10, 10, true, false, 5, 99, 30, false);

        await Assert.That(due).IsEqualTo(BotErrandKind.None);
    }

    [Test]
    public async Task Due_MailWaiting_IsMailBeforeAuction()
    {
        var due = BotErrands.Due(true, 30, 10, true, true, 1, 2, 30, true);

        await Assert.That(due).IsEqualTo(BotErrandKind.Mail);
    }

    [Test]
    public async Task Due_NoKnownMailButLongSinceTheLastVisit_IsMail()
    {
        var due = BotErrands.Due(true, 30, 10, true, true, 0, 31, 30, false);

        await Assert.That(due).IsEqualTo(BotErrandKind.Mail);
    }

    [Test]
    public async Task Due_NoKnownMailAndARecentVisit_IsAuctionWhenATurnIsDue()
    {
        await Assert.That(BotErrands.Due(true, 30, 10, true, true, 0, 5, 30, true)).IsEqualTo(BotErrandKind.Auction);
        await Assert.That(BotErrands.Due(true, 30, 10, true, true, 0, 5, 30, false)).IsEqualTo(BotErrandKind.None);
    }

    [Test]
    public async Task Due_AuctionHouseIsOff_IsNeitherMailNorAuction()
    {
        var due = BotErrands.Due(true, 30, 10, false, true, 4, 99, 30, true);

        await Assert.That(due).IsEqualTo(BotErrandKind.None);
    }

    [Test]
    public async Task SellBelowFreeSlots_AnySetting_IsTwiceTheMinimumLikeTheOutfitter()
    {
        await Assert.That(BotErrands.SellBelowFreeSlots(5)).IsEqualTo(10);
        await Assert.That(BotErrands.SellBelowFreeSlots(-3)).IsEqualTo(0);
    }

    [Test]
    [Arguments(BotErrandKind.Sell, BotTravelPurpose.Merchant)]
    [Arguments(BotErrandKind.Mail, BotTravelPurpose.Mail)]
    [Arguments(BotErrandKind.Auction, BotTravelPurpose.Auction)]
    [Arguments(BotErrandKind.None, BotTravelPurpose.None)]
    public async Task PlaceOf_EachErrand_HasItsKindOfPlace(BotErrandKind kind, BotTravelPurpose expected)
    {
        await Assert.That(BotErrands.PlaceOf(kind)).IsEqualTo(expected);
    }

    [Test]
    public async Task Finished_BusinessDone_LeavesAfterTheShortestStay()
    {
        await Assert.That(BotErrands.Finished(false, 1, 3, 45)).IsEqualTo((false, true));
        await Assert.That(BotErrands.Finished(false, 3, 3, 45)).IsEqualTo((true, true));
    }

    [Test]
    public async Task Finished_BusinessStillWaiting_StaysUntilTheLongestStayAndThenGivesUp()
    {
        await Assert.That(BotErrands.Finished(true, 30, 3, 45)).IsEqualTo((false, false));
        await Assert.That(BotErrands.Finished(true, 45, 3, 45)).IsEqualTo((true, false));
    }

    [Test]
    public async Task PickIdle_RollsAgainstTheSettings_StandsOrEmotesOrGoesOn()
    {
        await Assert.That(BotErrands.PickIdle(true, 50, 50, true, 49, 49)).IsEqualTo(BotTownIdle.Emote);
        await Assert.That(BotErrands.PickIdle(true, 50, 50, true, 49, 50)).IsEqualTo(BotTownIdle.Stand);
        await Assert.That(BotErrands.PickIdle(true, 50, 50, true, 50, 0)).IsEqualTo(BotTownIdle.None);
        await Assert.That(BotErrands.PickIdle(false, 100, 100, true, 0, 0)).IsEqualTo(BotTownIdle.None);
    }

    [Test]
    public async Task PickIdle_NoEmotesInTheGameData_OnlyStands()
    {
        await Assert.That(BotErrands.PickIdle(true, 100, 100, false, 0, 0)).IsEqualTo(BotTownIdle.Stand);
    }

    [Test]
    public async Task IdleSeconds_SettingsTheWrongWayRound_StaysBetweenThem()
    {
        var random = new Random(3);
        for (var i = 0; i < 100; i++)
        {
            var seconds = BotErrands.IdleSeconds(25, 5, random);

            await Assert.That(seconds >= 5 && seconds <= 25).IsTrue();
        }

        await Assert.That(BotErrands.IdleSeconds(0, 0, random)).IsEqualTo(1);
    }

    [Test]
    public async Task State_NothingStarted_BotIsNotBusy()
    {
        var errands = new BotErrands(new Bot("Errand", 1, 1_900_000_001));

        await Assert.That(errands.IsBusy).IsFalse();
        await Assert.That(errands.IsSelling).IsFalse();
        await Assert.That(errands.Status).IsEqualTo("");
        await Assert.That(errands.Traveller.IsTravelling).IsFalse();
    }
}
