using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Skills;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotPartyTests
{
    [Test]
    public async Task PickRole_Vitalism_IsHealerEvenWithDefense()
    {
        await Assert.That(BotPartyRules.PickRole([AbilityType.Love, AbilityType.Adamant, AbilityType.None])).IsEqualTo(BotRole.Healer);
        await Assert.That(BotPartyRules.PickRole([AbilityType.Magic, AbilityType.Adamant, AbilityType.Love])).IsEqualTo(BotRole.Healer);
    }

    [Test]
    public async Task PickRole_FighterWithVitalism_IsNoHealer()
    {
        await Assert.That(BotPartyRules.PickRole([AbilityType.Adamant, AbilityType.Love, AbilityType.None])).IsEqualTo(BotRole.Tank);
        await Assert.That(BotPartyRules.PickRole([AbilityType.Wild, AbilityType.Love, AbilityType.Vocation])).IsEqualTo(BotRole.Damage);
    }

    [Test]
    public async Task PickRole_MageWithDefense_IsNoTank()
    {
        await Assert.That(BotPartyRules.PickRole([AbilityType.Magic, AbilityType.Adamant, AbilityType.None])).IsEqualTo(BotRole.Damage);
    }

    [Test]
    public async Task PickRole_Defense_IsTank()
    {
        await Assert.That(BotPartyRules.PickRole([AbilityType.Fight, AbilityType.Adamant, AbilityType.None])).IsEqualTo(BotRole.Tank);
    }

    [Test]
    public async Task PickRole_OtherTrees_IsDamage()
    {
        await Assert.That(BotPartyRules.PickRole([AbilityType.Magic, AbilityType.None, AbilityType.None])).IsEqualTo(BotRole.Damage);
    }

    [Test]
    public async Task TryParseFormation_NameInAnyCase_IsRead()
    {
        await Assert.That(BotPartyRules.TryParseFormation("circle", out var formation)).IsTrue();
        await Assert.That(formation).IsEqualTo(BotFormation.Circle);
    }

    [Test]
    public async Task TryParseFormation_NumberOrNonsense_IsRefused()
    {
        await Assert.That(BotPartyRules.TryParseFormation("2", out _)).IsFalse();
        await Assert.That(BotPartyRules.TryParseFormation("pile", out _)).IsFalse();
        await Assert.That(BotPartyRules.TryParseFormation(null, out _)).IsFalse();
    }

    [Test]
    public async Task FormationOffset_Close_IsOnTheLeader()
    {
        await Assert.That(BotPartyRules.FormationOffset(BotFormation.Close, 1, 3, 2.5f)).IsEqualTo((0f, 0f));
    }

    [Test]
    public async Task FormationOffset_Line_IsCenteredBehindTheLeader()
    {
        var left = BotPartyRules.FormationOffset(BotFormation.Line, 0, 3, 2f);
        var middle = BotPartyRules.FormationOffset(BotFormation.Line, 1, 3, 2f);
        var right = BotPartyRules.FormationOffset(BotFormation.Line, 2, 3, 2f);

        await Assert.That(left).IsEqualTo((-2f, 2f));
        await Assert.That(middle).IsEqualTo((0f, 2f));
        await Assert.That(right).IsEqualTo((2f, 2f));
    }

    [Test]
    public async Task FormationOffset_Wedge_AlternatesSidesAndFallsBack()
    {
        var first = BotPartyRules.FormationOffset(BotFormation.Wedge, 0, 4, 2f);
        var second = BotPartyRules.FormationOffset(BotFormation.Wedge, 1, 4, 2f);
        var third = BotPartyRules.FormationOffset(BotFormation.Wedge, 2, 4, 2f);

        await Assert.That(first.Right).IsLessThan(0f);
        await Assert.That(second.Right).IsGreaterThan(0f);
        await Assert.That(first.Back).IsEqualTo(second.Back);
        await Assert.That(third.Back).IsGreaterThan(first.Back);
    }

    [Test]
    public async Task FormationOffset_Spread_IsWiderThanWedge()
    {
        var wedge = BotPartyRules.FormationOffset(BotFormation.Wedge, 1, 2, 2f);
        var spread = BotPartyRules.FormationOffset(BotFormation.Spread, 1, 2, 2f);

        await Assert.That(spread.Right).IsGreaterThan(wedge.Right);
    }

    [Test]
    public async Task FormationOffset_Circle_KeepsEveryoneAtTheSameDistance()
    {
        var a = BotPartyRules.FormationOffset(BotFormation.Circle, 0, 4, 2f);
        var b = BotPartyRules.FormationOffset(BotFormation.Circle, 1, 4, 2f);

        var distanceA = MathF.Sqrt(a.Right * a.Right + a.Back * a.Back);
        var distanceB = MathF.Sqrt(b.Right * b.Right + b.Back * b.Back);
        await Assert.That(MathF.Abs(distanceA - distanceB)).IsLessThan(0.001f);
        await Assert.That(distanceA).IsGreaterThan(2f);
    }

    [Test]
    public async Task HealThreshold_Healer_HealsEarlierThanTheOthers()
    {
        await Assert.That(BotPartyRules.HealThreshold(BotRole.Healer, 65)).IsEqualTo(65);
        await Assert.That(BotPartyRules.HealThreshold(BotRole.Damage, 65)).IsEqualTo(45);
        await Assert.That(BotPartyRules.HealThreshold(BotRole.Tank, 20)).IsEqualTo(10);
    }

    [Test]
    public async Task HealThreshold_AfterAFight_OnlyTheHealerHealsMore()
    {
        await Assert.That(BotPartyRules.HealThreshold(BotRole.Healer, 65, false)).IsEqualTo(90);
        await Assert.That(BotPartyRules.HealThreshold(BotRole.Damage, 65, false)).IsEqualTo(45);
    }

    [Test]
    public async Task PickMembers_LeaderDealsDamage_BringsAHealerAndATankFirst()
    {
        BotRole[] candidates = [BotRole.Damage, BotRole.Damage, BotRole.Tank, BotRole.Healer, BotRole.Healer];

        await Assert.That(BotPartyRules.PickMembers(BotRole.Damage, candidates, 3)).IsEquivalentTo([3, 2, 0]);
        await Assert.That(BotPartyRules.PickMembers(BotRole.Damage, candidates, 1)).IsEquivalentTo([3]);
    }

    [Test]
    public async Task PickMembers_LeaderIsTheHealer_TakesNoSecondOneWhileOthersAreThere()
    {
        BotRole[] candidates = [BotRole.Healer, BotRole.Damage, BotRole.Tank];

        await Assert.That(BotPartyRules.PickMembers(BotRole.Healer, candidates, 2)).IsEquivalentTo([2, 1]);
        await Assert.That(BotPartyRules.PickMembers(BotRole.Healer, candidates, 5).Count).IsEqualTo(3);
    }

    [Test]
    [Arguments(BotRole.Healer, 44, true)]
    [Arguments(BotRole.Healer, 45, false)]
    [Arguments(BotRole.Damage, 5, false)]
    [Arguments(BotRole.Tank, 5, false)]
    public async Task SavesMana_HealerRunsLow_KeepsTheRestForHeals(BotRole role, int manaPercent, bool expected)
    {
        await Assert.That(BotPartyRules.SavesMana(role, manaPercent, 45)).IsEqualTo(expected);
    }

    [Test]
    public async Task ShouldWaitForTank_UntouchedMobWithTankInParty_Waits()
    {
        await Assert.That(BotPartyRules.ShouldWaitForTank(true, BotRole.Damage, true, false)).IsTrue();
    }

    [Test]
    public async Task ShouldWaitForTank_TankItselfOrMobAlreadyFighting_DoesNotWait()
    {
        await Assert.That(BotPartyRules.ShouldWaitForTank(true, BotRole.Tank, true, false)).IsFalse();
        await Assert.That(BotPartyRules.ShouldWaitForTank(true, BotRole.Healer, true, true)).IsFalse();
        await Assert.That(BotPartyRules.ShouldWaitForTank(true, BotRole.Damage, false, false)).IsFalse();
        await Assert.That(BotPartyRules.ShouldWaitForTank(false, BotRole.Damage, true, false)).IsFalse();
    }

    [Test]
    public async Task NeedsTaunt_MobOnPartyMember_TankTaunts()
    {
        await Assert.That(BotPartyRules.NeedsTaunt(true, BotRole.Tank, false, true)).IsTrue();
        await Assert.That(BotPartyRules.NeedsTaunt(true, BotRole.Tank, true, false)).IsFalse();
        await Assert.That(BotPartyRules.NeedsTaunt(true, BotRole.Damage, false, true)).IsFalse();
        await Assert.That(BotPartyRules.NeedsTaunt(false, BotRole.Tank, false, true)).IsFalse();
    }

    [Test]
    [Arguments(BotRole.Tank, 90, false, false)]
    [Arguments(BotRole.Tank, 20, false, true)]
    [Arguments(BotRole.Damage, 90, true, false)]
    [Arguments(BotRole.Healer, 90, false, true)]
    public async Task NeedsTaunt_SecondTank_KeepsItsTauntUntilItIsNeeded(BotRole victim, int health, bool isTaunted, bool expected)
    {
        await Assert.That(BotPartyRules.NeedsTaunt(true, BotRole.Tank, false, true, victim, health, isTaunted)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(BotRole.Damage, 950, 1000, 50, true)]
    [Arguments(BotRole.Damage, 800, 1000, 50, false)]
    [Arguments(BotRole.Damage, 950, 1000, 5, false)]
    [Arguments(BotRole.Damage, 950, 0, 50, false)]
    [Arguments(BotRole.Healer, 950, 1000, 50, false)]
    public async Task HoldsBack_AboutToOvertakeTheTank_Waits(BotRole role, int aggro, int tankAggro, int mobHealth, bool expected)
    {
        await Assert.That(BotPartyRules.HoldsBack(role, aggro, tankAggro, mobHealth)).IsEqualTo(expected);
    }

    [Test]
    public async Task WantedGroups_ShareOfOnlineBots_IsDividedBySize()
    {
        await Assert.That(BotPartyRules.WantedGroups(200, 15, 3)).IsEqualTo(10);
        await Assert.That(BotPartyRules.WantedGroups(10, 15, 3)).IsEqualTo(0);
        await Assert.That(BotPartyRules.WantedGroups(200, 0, 3)).IsEqualTo(0);
    }

    [Test]
    public async Task FitsGroup_LevelFactionAndDistance_AllHaveToFit()
    {
        await Assert.That(BotPartyRules.FitsGroup(20, 22, 3, 50f, 100f, true)).IsTrue();
        await Assert.That(BotPartyRules.FitsGroup(20, 25, 3, 50f, 100f, true)).IsFalse();
        await Assert.That(BotPartyRules.FitsGroup(20, 20, 3, 150f, 100f, true)).IsFalse();
        await Assert.That(BotPartyRules.FitsGroup(20, 20, 3, 50f, 100f, false)).IsFalse();
    }

    [Test]
    public async Task Parse_RoleAndFormationWords_AreCommands()
    {
        await Assert.That(BotChatCommands.Parse("tank")).IsEqualTo(BotChatCommand.RoleTank);
        await Assert.That(BotChatCommands.Parse("Heal please")).IsEqualTo(BotChatCommand.RoleHealer);
        await Assert.That(BotChatCommands.Parse("spread!")).IsEqualTo(BotChatCommand.FormationSpread);
        await Assert.That(BotChatCommands.FormationOf(BotChatCommand.FormationCircle)).IsEqualTo(BotFormation.Circle);
        await Assert.That(BotChatCommands.RoleOf(BotChatCommand.RoleDamage)).IsEqualTo(BotRole.Damage);
        await Assert.That(BotChatCommands.FormationOf(BotChatCommand.Follow)).IsNull();
    }
}
