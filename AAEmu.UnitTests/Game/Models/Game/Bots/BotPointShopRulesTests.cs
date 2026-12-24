using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotPointShopRulesTests
{
    private static readonly int[] s_allPriced = [300, 3000, 50];
    private static readonly int[] s_someFree = [300, 0, 50];

    [Test]
    public async Task TakesPoints_EverythingHasAPointPrice_Yes()
    {
        await Assert.That(BotPointShopRules.TakesPoints(s_allPriced)).IsTrue();
    }

    [Test]
    public async Task TakesPoints_SomethingHasNone_No()
    {
        await Assert.That(BotPointShopRules.TakesPoints(s_someFree)).IsFalse();
        await Assert.That(BotPointShopRules.TakesPoints([])).IsFalse();
    }

    [Test]
    public async Task NextHonorWish_CanPayForGear_Gear()
    {
        await Assert.That(BotPointShopRules.NextHonorWish(3000, 3000, true, 300, true)).IsEqualTo(BotPointWish.Gear);
    }

    [Test]
    public async Task NextHonorWish_CannotPayForGearYet_SavesUp()
    {
        await Assert.That(BotPointShopRules.NextHonorWish(2900, 3000, true, 300, true)).IsEqualTo(BotPointWish.None);
        await Assert.That(BotPointShopRules.NextHonorWish(2900, 3000, false, 300, true)).IsEqualTo(BotPointWish.Experience);
    }

    [Test]
    public async Task NextHonorWish_AtTheLevelCap_NoExperience()
    {
        await Assert.That(BotPointShopRules.NextHonorWish(900, 0, true, 300, true)).IsEqualTo(BotPointWish.Experience);
        await Assert.That(BotPointShopRules.NextHonorWish(900, 0, true, 300, false)).IsEqualTo(BotPointWish.None);
    }

    [Test]
    public async Task Count_LimitedByPointsAndByWhatItHas()
    {
        await Assert.That(BotPointShopRules.Count(1000, 300, 0, 5)).IsEqualTo(3);
        await Assert.That(BotPointShopRules.Count(9000, 300, 2, 5)).IsEqualTo(3);
        await Assert.That(BotPointShopRules.Count(9000, 300, 5, 5)).IsEqualTo(0);
        await Assert.That(BotPointShopRules.Count(200, 300, 0, 5)).IsEqualTo(0);
        await Assert.That(BotPointShopRules.Count(200, 0, 0, 5)).IsEqualTo(0);
    }

    [Test]
    public async Task IsBetterDeal_MoreExperienceForEachPoint_Wins()
    {
        // The stone gives 40 experience for each point of honor and the potion 33
        await Assert.That(BotPointShopRules.IsBetterDeal(200000, 5000, 10000, 300)).IsTrue();
        await Assert.That(BotPointShopRules.IsBetterDeal(10000, 300, 200000, 5000)).IsFalse();
        await Assert.That(BotPointShopRules.IsBetterDeal(10000, 300, 0, 0)).IsTrue();
        await Assert.That(BotPointShopRules.IsBetterDeal(0, 300, 0, 0)).IsFalse();
    }
}
