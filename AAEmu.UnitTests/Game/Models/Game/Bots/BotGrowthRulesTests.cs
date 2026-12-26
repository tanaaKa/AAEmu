using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Skills;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotGrowthRulesTests
{
    private static readonly uint[] s_titles = [11, 22, 33];
    private static readonly string[] s_petWords = ["wolfhound", " wolf "];

    [Test]
    public async Task Lot_SameBotAndPurpose_SameNumberWithinRange()
    {
        var first = BotGrowthRules.Lot("Zelona", 3);

        await Assert.That(BotGrowthRules.Lot("zelona", 3)).IsEqualTo(first);
        await Assert.That(first).IsBetween(0, 99);
    }

    [Test]
    public async Task PickTitle_NoneEarned_None()
    {
        await Assert.That(BotGrowthRules.PickTitle([], "Zelona", 100)).IsEqualTo(0u);
    }

    [Test]
    public async Task PickTitle_NobodyShows_None()
    {
        await Assert.That(BotGrowthRules.PickTitle(s_titles, "Zelona", 0)).IsEqualTo(0u);
    }

    [Test]
    public async Task PickTitle_EverybodyShows_AnEarnedOneAndAlwaysTheSame()
    {
        var picked = BotGrowthRules.PickTitle(s_titles, "Zelona", 100);

        await Assert.That(s_titles.Contains(picked)).IsTrue();
        await Assert.That(BotGrowthRules.PickTitle(s_titles, "Zelona", 100)).IsEqualTo(picked);
    }

    [Test]
    public async Task SwapChance_FivePercentADayLookedAtEveryTenMinutes_SmallShare()
    {
        var chance = BotGrowthRules.SwapChance(5f, 10);

        await Assert.That(chance).IsBetween(0.0003, 0.0004);
    }

    [Test]
    public async Task SwapChance_TurnedOff_Zero()
    {
        await Assert.That(BotGrowthRules.SwapChance(0f, 10)).IsEqualTo(0d);
    }

    [Test]
    public async Task PickSwap_ThreeTrees_FirstStaysAndNewOneIsNotHeld()
    {
        for (var roll = 0; roll < 20; roll++)
        {
            var picked = BotGrowthRules.PickSwap(AbilityType.Fight, AbilityType.Adamant, AbilityType.Will, roll, roll * 3,
                out var leaving, out var coming);

            await Assert.That(picked).IsTrue();
            await Assert.That(leaving is AbilityType.Adamant or AbilityType.Will).IsTrue();
            await Assert.That(coming is AbilityType.Fight or AbilityType.Adamant or AbilityType.Will or AbilityType.None or AbilityType.General).IsFalse();
        }
    }

    [Test]
    public async Task PickSwap_OnlyOneTree_NoSwap()
    {
        var picked = BotGrowthRules.PickSwap(AbilityType.Fight, AbilityType.None, AbilityType.None, 1, 1, out _, out _);

        await Assert.That(picked).IsFalse();
    }

    [Test]
    public async Task MayRegrade_LowGradeThatCannotBreak_Yes()
    {
        await Assert.That(BotGrowthRules.MayRegrade(2, 4, 0, false)).IsTrue();
    }

    [Test]
    public async Task MayRegrade_AtTheTopGrade_No()
    {
        await Assert.That(BotGrowthRules.MayRegrade(4, 4, 0, false)).IsFalse();
    }

    [Test]
    public async Task MayRegrade_CouldBreak_OnlyWhenRiskIsAllowed()
    {
        await Assert.That(BotGrowthRules.MayRegrade(2, 9, 500, false)).IsFalse();
        await Assert.That(BotGrowthRules.MayRegrade(2, 9, 500, true)).IsTrue();
    }

    [Test]
    public async Task MaySocket_StopsAtTheConfiguredCountAndAtFullSockets()
    {
        await Assert.That(BotGrowthRules.MaySocket(0, 7, 1)).IsTrue();
        await Assert.That(BotGrowthRules.MaySocket(1, 7, 1)).IsFalse();
        await Assert.That(BotGrowthRules.MaySocket(2, 2, 5)).IsFalse();
    }

    [Test]
    public async Task KeepsPet_BelowTheLevelOrTurnedOff_No()
    {
        await Assert.That(BotPetRules.KeepsPet(true, "Zelona", 100, 5, 10)).IsFalse();
        await Assert.That(BotPetRules.KeepsPet(false, "Zelona", 100, 30, 10)).IsFalse();
        await Assert.That(BotPetRules.KeepsPet(true, "Zelona", 100, 30, 10)).IsTrue();
        await Assert.That(BotPetRules.KeepsPet(true, "Zelona", 0, 30, 10)).IsFalse();
    }

    [Test]
    public async Task IsPetName_MatchesAWordWhateverTheCase()
    {
        await Assert.That(BotPetRules.IsPetName("Black Wolfhound Pup", s_petWords)).IsTrue();
        await Assert.That(BotPetRules.IsPetName("Snowlion Cub", s_petWords)).IsFalse();
        await Assert.That(BotPetRules.IsPetName("", s_petWords)).IsFalse();
    }

    [Test]
    public async Task Step_FarAway_MovesTheWholeStepTowardsThePlace()
    {
        var step = BotPetRules.Step(0f, 0f, 10f, 0f, 2f, 3f);

        await Assert.That(step.HasValue).IsTrue();
        await Assert.That(step!.Value.X).IsEqualTo(2f);
        await Assert.That(step.Value.Y).IsEqualTo(0f);
    }

    [Test]
    public async Task Step_AlmostThere_StopsAtTheStopRange()
    {
        var step = BotPetRules.Step(0f, 0f, 4f, 0f, 2f, 3f);

        await Assert.That(step!.Value.X).IsEqualTo(1f);
    }

    [Test]
    public async Task Step_CloseEnough_StaysPut()
    {
        await Assert.That(BotPetRules.Step(0f, 0f, 2f, 0f, 2f, 3f).HasValue).IsFalse();
    }

    [Test]
    public async Task MusicBuffOf_OnlyLutesAndFlutesArePlayed()
    {
        await Assert.That(BotErrands.MusicBuffOf(ItemCategory.Lute)).IsEqualTo((uint)BuffConstants.LutePlay);
        await Assert.That(BotErrands.MusicBuffOf(ItemCategory.Flute)).IsEqualTo((uint)BuffConstants.FlutePlay);
        await Assert.That(BotErrands.MusicBuffOf(ItemCategory.Drum)).IsEqualTo(0u);
    }

    [Test]
    [Arguments(100, false)]
    [Arguments(39, true)]
    [Arguments(40, false)]
    [Arguments(0, false)]
    public async Task NeedsPotion_DifferentHealth_OnlyHurtLivingPets(int health, bool expected)
    {
        await Assert.That(BotPetRules.NeedsPotion(health, 40)).IsEqualTo(expected);
    }

    [Test]
    public async Task NeedsFood_PetAsExperiencedAsItsOwner_IsNotFed()
    {
        await Assert.That(BotPetRules.NeedsFood(10, 30, false)).IsTrue();
        await Assert.That(BotPetRules.NeedsFood(30, 30, false)).IsFalse();
        await Assert.That(BotPetRules.NeedsFood(10, 30, true)).IsFalse();
    }
}
