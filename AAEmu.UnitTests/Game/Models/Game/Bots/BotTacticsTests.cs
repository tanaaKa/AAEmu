using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotTacticsTests
{
    private static readonly uint[] s_listed = [501u, 502u];

    [Test]
    public async Task ShouldRoll_UpgradeAgainstPlayer_Rolls()
    {
        await Assert.That(BotTacticsRules.ShouldRoll(true, true, false)).IsTrue();
    }

    [Test]
    public async Task ShouldRoll_NoUpgradeAgainstPlayer_Passes()
    {
        await Assert.That(BotTacticsRules.ShouldRoll(false, true, false)).IsFalse();
    }

    [Test]
    public async Task ShouldRoll_OnlyBotsOrGreedOn_Rolls()
    {
        await Assert.That(BotTacticsRules.ShouldRoll(false, false, false)).IsTrue();
        await Assert.That(BotTacticsRules.ShouldRoll(false, true, true)).IsTrue();
    }

    [Test]
    public async Task MayLoot_MasterLooterSet_OnlyTheMasterLoots()
    {
        await Assert.That(BotTacticsRules.MayLoot(true, false)).IsFalse();
        await Assert.That(BotTacticsRules.MayLoot(true, true)).IsTrue();
        await Assert.That(BotTacticsRules.MayLoot(false, false)).IsTrue();
    }

    [Test]
    public async Task ShouldInterrupt_LongCastWithoutRule_IsInterrupted()
    {
        await Assert.That(BotTacticsRules.ShouldInterrupt(true, 2500, 1500, 7u, null)).IsTrue();
        await Assert.That(BotTacticsRules.ShouldInterrupt(true, 800, 1500, 7u, null)).IsFalse();
        await Assert.That(BotTacticsRules.ShouldInterrupt(false, 2500, 1500, 7u, null)).IsFalse();
    }

    [Test]
    public async Task ShouldInterrupt_BossRule_OnlyItsSkillsCount()
    {
        await Assert.That(BotTacticsRules.ShouldInterrupt(true, 500, 1500, 501u, s_listed)).IsTrue();
        await Assert.That(BotTacticsRules.ShouldInterrupt(true, 4000, 1500, 7u, s_listed)).IsFalse();
    }

    [Test]
    public async Task ShouldDodge_AreaCastAroundCaster_EveryoneButTheTankMoves()
    {
        await Assert.That(BotTacticsRules.ShouldDodge(true, BotRole.Damage, true, 2000, 1500, 7u, null)).IsTrue();
        await Assert.That(BotTacticsRules.ShouldDodge(true, BotRole.Healer, true, 2000, 1500, 7u, null)).IsTrue();
        await Assert.That(BotTacticsRules.ShouldDodge(true, BotRole.Tank, true, 2000, 1500, 7u, null)).IsFalse();
    }

    [Test]
    public async Task ShouldDodge_AimedOrShortCast_NobodyMoves()
    {
        await Assert.That(BotTacticsRules.ShouldDodge(true, BotRole.Damage, false, 2000, 1500, 7u, null)).IsFalse();
        await Assert.That(BotTacticsRules.ShouldDodge(true, BotRole.Damage, true, 500, 1500, 7u, null)).IsFalse();
        await Assert.That(BotTacticsRules.ShouldDodge(false, BotRole.Damage, true, 2000, 1500, 7u, null)).IsFalse();
    }

    [Test]
    public async Task ShouldDodge_BossRule_OnlyItsSkillsCount()
    {
        await Assert.That(BotTacticsRules.ShouldDodge(true, BotRole.Damage, false, 300, 1500, 502u, s_listed)).IsTrue();
        await Assert.That(BotTacticsRules.ShouldDodge(true, BotRole.Damage, true, 3000, 1500, 7u, s_listed)).IsFalse();
    }

    [Test]
    public async Task DodgePoint_BotNextToEnemy_IsStraightAwayAtTheDistance()
    {
        var point = BotTacticsRules.DodgePoint(new JVector(12f, 10f, 5f), new JVector(10f, 10f, 5f), 14f);

        await Assert.That(MathF.Abs(point.X - 24f)).IsLessThan(0.001f);
        await Assert.That(MathF.Abs(point.Y - 10f)).IsLessThan(0.001f);
    }

    [Test]
    public async Task DodgePoint_BotOnTopOfEnemy_StillGivesAPlace()
    {
        var point = BotTacticsRules.DodgePoint(new JVector(10f, 10f, 5f), new JVector(10f, 10f, 5f), 14f);

        await Assert.That(MathF.Abs(point.X - 24f)).IsLessThan(0.001f);
    }

    [Test]
    public async Task SafeDodgePoint_MobStraightBehind_GoesToTheSide()
    {
        var self = new JVector(12f, 10f, 5f);
        var enemy = new JVector(10f, 10f, 5f);
        JVector[] dangers = [new JVector(26f, 10f, 5f)];

        var point = BotTacticsRules.SafeDodgePoint(self, enemy, 14f, dangers, 12f);

        await Assert.That(point.HasValue).IsTrue();
        await Assert.That(BotBuildRules.LeadsToDanger(self, point.Value, dangers, 12f)).IsFalse();
        await Assert.That(MathF.Abs(point.Value.Y - 10f)).IsGreaterThan(5f);
    }

    [Test]
    public async Task SafeDodgePoint_NobodyElseAround_IsStraightAway()
    {
        var point = BotTacticsRules.SafeDodgePoint(new JVector(12f, 10f, 5f), new JVector(10f, 10f, 5f), 14f, [], 12f);

        await Assert.That(MathF.Abs(point.Value.X - 24f)).IsLessThan(0.001f);
    }

    [Test]
    public async Task IsInterrupt_StunsAndSilences_AreKnownByName()
    {
        await Assert.That(BotRotations.IsInterrupt("Shield Slam")).IsTrue();
        await Assert.That(BotRotations.IsInterrupt("stillness")).IsTrue();
        await Assert.That(BotRotations.IsInterrupt("Triple Slash")).IsFalse();
    }
}
