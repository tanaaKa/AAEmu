using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Skills.SkillControllers;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotAnglerTests
{
    [Test]
    [Arguments(1020u, 21135u)]
    [Arguments(1021u, 21194u)]
    [Arguments(1022u, 21196u)]
    [Arguments(1023u, 21195u)]
    [Arguments(1030u, 21290u)]
    [Arguments(999u, 0u)]
    public async Task Answer_WhatTheFishDoes_GivesTheSkillAgainstIt(uint tag, uint expected)
    {
        await Assert.That(BotAnglerRules.Answer(has => has == tag)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(21693u, 27313u)]
    [Arguments(21744u, 27314u)]
    [Arguments(1u, 0u)]
    public async Task BaitFor_SkillOfTheSchool_GivesTheBait(uint skill, uint expected)
    {
        await Assert.That(BotAnglerRules.BaitFor(skill)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsAngler_ManyNames_GivesAboutTheShare()
    {
        var anglers = Enumerable.Range(0, 1000).Count(i => BotAnglerRules.IsAngler(true, 40, 30, "Bot" + i, 30));

        await Assert.That(anglers).IsBetween(220, 380);
        await Assert.That(BotAnglerRules.IsAngler(false, 40, 30, "Anna", 100)).IsFalse();
        await Assert.That(BotAnglerRules.IsAngler(true, 20, 30, "Anna", 100)).IsFalse();
        await Assert.That(BotAnglerRules.IsAngler(true, 30, 30, "Anna", 100)).IsTrue();
    }

    [Test]
    [Arguments(5f, 30f, 5f)]
    [Arguments(5f, 10f, 2f)]
    [Arguments(5f, 6f, 0f)]
    public async Task PullDistance_FishOnTheLine_NeverComesTooClose(float distance, float gap, float expected)
    {
        await Assert.That(DashSkillController.PullDistance(distance, gap)).IsEqualTo(expected);
    }
}
