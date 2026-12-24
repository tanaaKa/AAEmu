using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotRiftTests
{
    [Test]
    [Arguments(0.5f, -1, true)]
    [Arguments(3f, -1, false)]
    [Arguments(23.9f, 5, true)]
    [Arguments(23.5f, 30, false)]
    public async Task IsTime_BeforeAndAfterItOpens_CallsOnlyThen(float hoursUntil, int openMinutes, bool expected)
    {
        await Assert.That(BotRiftRules.IsTime(hoursUntil, openMinutes < 0 ? null : TimeSpan.FromMinutes(openMinutes))).IsEqualTo(expected);
    }

    [Test]
    public async Task GroupSize_HigherRift_TakesARaid()
    {
        var low = BotRiftRules.GroupSize(18);
        var high = BotRiftRules.GroupSize(50);

        await Assert.That(low.Size).IsLessThanOrEqualTo(BotGroups.PartySize);
        await Assert.That(high.Size).IsGreaterThan(BotGroups.PartySize);
        await Assert.That(high.MinSize).IsLessThan(high.Size);
    }

    [Test]
    [Arguments(18, 15, 28)]
    [Arguments(55, 47, 65)]
    public async Task Levels_OfARift_NeverAskForMoreThanTheCap(int riftLevel, int min, int max)
    {
        await Assert.That(BotRiftRules.MinLevel(riftLevel)).IsEqualTo(min);
        await Assert.That(BotRiftRules.MaxLevel(riftLevel)).IsEqualTo(max);
    }
}
