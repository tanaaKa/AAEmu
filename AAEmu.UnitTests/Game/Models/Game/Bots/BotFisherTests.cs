using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotFisherTests
{
    [Test]
    public async Task IsRod_KnownRodOrTheConfiguredOne_IsTrue()
    {
        await Assert.That(BotFishingRules.IsRod(27308, 27308)).IsTrue();
        await Assert.That(BotFishingRules.IsRod(27311, 27308)).IsTrue();
        await Assert.That(BotFishingRules.IsRod(555, 555)).IsTrue();
    }

    [Test]
    public async Task IsRod_OtherItemOrNone_IsFalse()
    {
        await Assert.That(BotFishingRules.IsRod(27142, 27308)).IsFalse();
        await Assert.That(BotFishingRules.IsRod(0, 0)).IsFalse();
    }

    [Test]
    public async Task Fishes_TurnedOffOrLevelTooLow_IsFalse()
    {
        await Assert.That(BotFishingRules.Fishes(false, 30, 5, "Anyone", 100)).IsFalse();
        await Assert.That(BotFishingRules.Fishes(true, 4, 5, "Anyone", 100)).IsFalse();
    }

    [Test]
    public async Task Fishes_PercentOfBots_FollowsThePercent()
    {
        await Assert.That(BotFishingRules.Fishes(true, 30, 5, "Anyone", 100)).IsTrue();
        await Assert.That(BotFishingRules.Fishes(true, 30, 5, "Anyone", 0)).IsFalse();
    }

    [Test]
    public async Task PickAlongLine_ShoreAhead_StandsOnTheLastDrySpotAndCastsInRange()
    {
        // Samples 4 m apart: dry up to 8 m, water from 12 m on
        bool[] deep = [false, false, false, true, true, true, true, true];

        var found = BotFishingRules.PickAlongLine(deep, 4f, 8f, 30f, out var stand, out var cast);

        await Assert.That(found).IsTrue();
        await Assert.That(stand).IsEqualTo(2);
        await Assert.That(cast).IsEqualTo(5);
    }

    [Test]
    public async Task PickAlongLine_PuddleTooSmallToCastInto_FindsNothing()
    {
        bool[] deep = [false, false, true, false, false, false, false, false];

        await Assert.That(BotFishingRules.PickAlongLine(deep, 4f, 8f, 30f, out _, out _)).IsFalse();
    }

    [Test]
    public async Task PickAlongLine_NoWaterOrStandingInIt_FindsNothing()
    {
        await Assert.That(BotFishingRules.PickAlongLine([false, false, false, false], 4f, 8f, 30f, out _, out _)).IsFalse();
        await Assert.That(BotFishingRules.PickAlongLine([true, true, true, true, true], 4f, 8f, 30f, out _, out _)).IsFalse();
    }
}
