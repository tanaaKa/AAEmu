using AAEmu.Game.Core.Managers;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotLoadTests
{
    [Test]
    public async Task NextActivity_LoopsOverBudget_SlowsBotsDown()
    {
        await Assert.That(BotManager.NextActivity(100, 0.9, 60, 35, 10)).IsEqualTo(85);
    }

    [Test]
    public async Task NextActivity_LoopsHaveRoom_SpeedsBotsUpToNormalAtMost()
    {
        await Assert.That(BotManager.NextActivity(50, 0.1, 60, 35, 10)).IsEqualTo(53);
        await Assert.That(BotManager.NextActivity(99, 0.1, 60, 35, 10)).IsEqualTo(100);
    }

    [Test]
    public async Task NextActivity_BetweenTheMarks_StaysWhereItIs()
    {
        await Assert.That(BotManager.NextActivity(70, 0.5, 60, 35, 10)).IsEqualTo(70);
    }

    [Test]
    public async Task NextActivity_AlreadyAtTheFloor_GoesNoLower()
    {
        await Assert.That(BotManager.NextActivity(10, 2.0, 60, 35, 10)).IsEqualTo(10);
    }

    [Test]
    [Arguments(5, 100.0, 25, 5)]
    [Arguments(5, 50.0, 25, 10)]
    [Arguments(5, 10.0, 25, 25)]
    [Arguments(1, 10.0, 25, 1)]
    [Arguments(2, 25.0, 20, 8)]
    public async Task Stretch_LowerActivity_MakesTheGapLongerUpToTheLimit(int normal, double activity, int max, int expected)
    {
        await Assert.That(BotManager.Stretch(normal, activity, max)).IsEqualTo(expected);
    }
}
