using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotCombatRulesTests
{
    [Test]
    public async Task PreferArea_EnoughEnemiesInReach_AreaFirst()
    {
        await Assert.That(BotCombatRules.PreferArea(2, 2)).IsTrue();
        await Assert.That(BotCombatRules.PreferArea(1, 2)).IsFalse();
    }

    [Test]
    public async Task PreferArea_SwitchedOff_NeverAreaFirst()
    {
        await Assert.That(BotCombatRules.PreferArea(5, 0)).IsFalse();
    }

    [Test]
    [Arguments(100, 0f, 100f, 700f)]
    [Arguments(1000, 0f, 100f, 1000f)]
    [Arguments(1000, 0f, 80f, 800f)]
    [Arguments(1000, 2000f, 100f, 2000f)]
    public async Task PauseAfter_AnySkill_IsNeverShorterThanAPlayers(int sharedCooldownMs, float castMs, float speedPercent, float expected)
    {
        await Assert.That(BotCombatRules.PauseAfter(sharedCooldownMs, castMs, speedPercent)).IsEqualTo(expected);
    }

    [Test]
    public async Task HoldArea_BystanderInReach_Holds()
    {
        await Assert.That(BotCombatRules.HoldArea(true, 1)).IsTrue();
        await Assert.That(BotCombatRules.HoldArea(true, 0)).IsFalse();
        await Assert.That(BotCombatRules.HoldArea(false, 3)).IsFalse();
    }

    [Test]
    public async Task PullScore_LoneMobFurtherAway_BeatsNearGroup()
    {
        var lone = BotCombatRules.PullScore(30f, 0, 20f);
        var grouped = BotCombatRules.PullScore(15f, 1, 20f);

        await Assert.That(lone).IsLessThan(grouped);
    }

    [Test]
    public async Task TooManyAdds_AloneAndCrowded_LeavesIt()
    {
        await Assert.That(BotCombatRules.TooManyAdds(3, 2, false)).IsTrue();
        await Assert.That(BotCombatRules.TooManyAdds(2, 2, false)).IsFalse();
    }

    [Test]
    public async Task TooManyAdds_InParty_TakesIt()
    {
        await Assert.That(BotCombatRules.TooManyAdds(5, 2, true)).IsFalse();
    }

    [Test]
    public async Task PullStep_NoAddsOrNoRangedSkill_FightsAsUsual()
    {
        await Assert.That(BotCombatRules.PullStep(0, false, 20f, 3f, 25f)).IsEqualTo(BotPullStep.None);
        await Assert.That(BotCombatRules.PullStep(2, false, 20f, 3f, 5f)).IsEqualTo(BotPullStep.None);
    }

    [Test]
    public async Task PullStep_TargetNotFightingYet_Approaches()
    {
        await Assert.That(BotCombatRules.PullStep(1, false, 30f, 3f, 25f)).IsEqualTo(BotPullStep.Approach);
    }

    [Test]
    public async Task PullStep_TargetOnItsWay_Holds()
    {
        await Assert.That(BotCombatRules.PullStep(1, true, 15f, 3f, 25f)).IsEqualTo(BotPullStep.Hold);
    }

    [Test]
    public async Task PullStep_TargetArrived_FightsAsUsual()
    {
        await Assert.That(BotCombatRules.PullStep(1, true, 3.5f, 3f, 25f)).IsEqualTo(BotPullStep.None);
    }

    [Test]
    public async Task WantsPotion_OnlyInAFightThatGoesBadly()
    {
        await Assert.That(BotConsumables.WantsPotion(true, true, 20, 35)).IsTrue();
        await Assert.That(BotConsumables.WantsPotion(true, false, 20, 35)).IsFalse();
        await Assert.That(BotConsumables.WantsPotion(true, true, 50, 35)).IsFalse();
        await Assert.That(BotConsumables.WantsPotion(false, true, 20, 35)).IsFalse();
    }

    [Test]
    public async Task WantsMeal_OnlyBetweenFightsAndNotTwice()
    {
        await Assert.That(BotConsumables.WantsMeal(true, false, 40, 60, false)).IsTrue();
        await Assert.That(BotConsumables.WantsMeal(true, true, 40, 60, false)).IsFalse();
        await Assert.That(BotConsumables.WantsMeal(true, false, 40, 60, true)).IsFalse();
        await Assert.That(BotConsumables.WantsMeal(true, false, 80, 60, false)).IsFalse();
    }

    [Test]
    public async Task BuyCount_EnoughMoney_FillsTheStock()
    {
        await Assert.That(BotConsumables.BuyCount(4, 10, 10000, 50, 20)).IsEqualTo(6);
    }

    [Test]
    public async Task BuyCount_LittleMoney_BuysWhatTheShareAllows()
    {
        await Assert.That(BotConsumables.BuyCount(0, 10, 1000, 50, 20)).IsEqualTo(4);
    }

    [Test]
    public async Task BuyCount_StockedOrFreeOrBroke_BuysNothing()
    {
        await Assert.That(BotConsumables.BuyCount(10, 10, 10000, 50, 20)).IsEqualTo(0);
        await Assert.That(BotConsumables.BuyCount(0, 10, 10000, 0, 20)).IsEqualTo(0);
        await Assert.That(BotConsumables.BuyCount(0, 10, 0, 50, 20)).IsEqualTo(0);
    }

    [Test]
    public async Task KindOf_InstantEffectsWinOverSlowOnes()
    {
        await Assert.That(BotConsumables.KindOf(true, false, true, false)).IsEqualTo(BotConsumableKind.HealthPotion);
        await Assert.That(BotConsumables.KindOf(false, true, false, true)).IsEqualTo(BotConsumableKind.ManaPotion);
        await Assert.That(BotConsumables.KindOf(false, false, true, true)).IsEqualTo(BotConsumableKind.Food);
        await Assert.That(BotConsumables.KindOf(false, false, false, true)).IsEqualTo(BotConsumableKind.Drink);
        await Assert.That(BotConsumables.KindOf(false, false, false, false)).IsEqualTo(BotConsumableKind.None);
    }
}
