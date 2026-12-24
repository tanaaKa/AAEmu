using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.NPChar;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotBossTests
{
    [Test]
    [Arguments(NpcGradeType.BossC, 20, 3625f, true, true)]
    [Arguments(NpcGradeType.BossA, 100, 28800f, true, true)]
    [Arguments(NpcGradeType.Elite, 20, 3625f, true, false)]
    [Arguments(NpcGradeType.BossS, 100, 28800f, true, false)]
    [Arguments(NpcGradeType.BossA, 0, 28800f, true, false)]
    [Arguments(NpcGradeType.BossA, 100, 10f, true, false)]
    [Arguments(NpcGradeType.BossA, 100, 28800f, false, false)]
    public async Task IsWorldBoss_GradeHonorAndRespawn_TellBossesFromEvents(NpcGradeType grade, int honor, float respawn, bool isAlwaysThere, bool expected)
    {
        await Assert.That(BotBossRules.IsWorldBoss(grade, honor, respawn, isAlwaysThere)).IsEqualTo(expected);
    }

    [Test]
    public async Task GroupSize_StrongerBoss_TakesMoreBots()
    {
        var weak = BotBossRules.GroupSize(NpcGradeType.BossC, 30);
        var medium = BotBossRules.GroupSize(NpcGradeType.BossB, 30);
        var strong = BotBossRules.GroupSize(NpcGradeType.BossA, 30);
        var strongest = BotBossRules.GroupSize(NpcGradeType.BossA, 50);

        await Assert.That(weak.Size).IsLessThanOrEqualTo(BotGroups.PartySize);
        await Assert.That(medium.Size).IsGreaterThan(weak.Size);
        await Assert.That(strong.Size).IsGreaterThan(medium.Size);
        await Assert.That(strongest.Size).IsGreaterThan(strong.Size);
        await Assert.That(strong.MinSize).IsLessThan(strong.Size);
    }

    [Test]
    [Arguments(10, 11, 18)]
    [Arguments(50, 50, 58)]
    public async Task Levels_OfABoss_FitTheBotsThatCome(int bossLevel, int min, int max)
    {
        await Assert.That(BotBossRules.MinLevel(bossLevel)).IsEqualTo(min);
        await Assert.That(BotBossRules.MaxLevel(bossLevel)).IsEqualTo(max);
    }

    [Test]
    [Arguments(10f, 100f, 40f)]
    [Arguments(50f, 100f, 0f)]
    [Arguments(120f, 30f, 0f)]
    [Arguments(500f, 0f, 0f)]
    public async Task PointBefore_WayAroundACorner_IsThatFarBeforeItsEnd(float distance, float x, float y)
    {
        var point = BotBossRules.PointBefore(new JVector(0, 0, 0), [new JVector(100, 0, 0), new JVector(100, 50, 0)], distance);

        await Assert.That(MathF.Abs(point.X - x)).IsLessThan(0.01f);
        await Assert.That(MathF.Abs(point.Y - y)).IsLessThan(0.01f);
    }
}
