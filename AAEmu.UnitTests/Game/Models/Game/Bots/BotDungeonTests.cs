using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotDungeonTests
{
    [Test]
    [Arguments(3f, 4f, 0f, 5f, 2f, true)]
    [Arguments(3f, 4f, 1.9f, 5f, 2f, true)]
    [Arguments(3f, 4f, -6f, 5f, 2f, false)]
    [Arguments(30f, 4f, 0f, 5f, 2f, false)]
    public async Task IsNear_AnotherFloor_IsNotNear(float x, float y, float z, float range, float height, bool expected)
    {
        await Assert.That(BotDungeonRules.IsNear(new JVector(0, 0, 0), new JVector(x, y, z), range, height)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(0, "1,2", 60, true)]
    [Arguments(0, "", 60, true)]
    [Arguments(0, "1,2", 59, false)]
    [Arguments(1, "1,2", 600, false)]
    [Arguments(0, "1,9", 600, false)]
    public async Task IsLeftover_OnlyBotsMayGoBackIn_IsRemovedAfterAMinute(int inside, string mayEnter, int seconds, bool expected)
    {
        var ids = mayEnter.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse);
        var bots = new HashSet<uint> { 1, 2, 3 };

        await Assert.That(BotDungeonRules.IsLeftover(inside, ids, bots, TimeSpan.FromSeconds(seconds))).IsEqualTo(expected);
    }

    [Test]
    public async Task Weight_AnotherFloor_CountsAsFurtherAway()
    {
        var here = new JVector(100, 100, 50);
        var sameFloor = BotDungeonRun.Weight(here, new JVector(130, 140, 50));
        var above = BotDungeonRun.Weight(here, new JVector(130, 100, 70));

        await Assert.That(sameFloor).IsEqualTo(50f).Within(0.01f);
        await Assert.That(above).IsGreaterThan(sameFloor);
    }

    [Test]
    public async Task Places_EveryDungeon_FitsWhatTheGameAllows()
    {
        foreach (var place in BotDungeonPlaces.All)
        {
            await Assert.That(place.MinLevel).IsLessThan(place.MaxLevel);
            await Assert.That(place.MinSize).IsGreaterThanOrEqualTo(2);
            await Assert.That(place.Size).IsGreaterThanOrEqualTo(place.MinSize).And.IsLessThanOrEqualTo(5);
            await Assert.That(place.MaxGap).IsGreaterThan(0f);
        }

        await Assert.That(BotDungeonPlaces.All.Select(place => place.ZoneGroupId).Distinct().Count()).IsEqualTo(BotDungeonPlaces.All.Count);
        await Assert.That(BotDungeonPlaces.All.Select(place => place.ZoneId).Distinct().Count()).IsEqualTo(BotDungeonPlaces.All.Count);
    }
}
