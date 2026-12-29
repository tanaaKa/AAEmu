using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotPopulationRulesTests
{
    private static readonly BotSpawnCandidate[] s_places =
    [
        new(1, 5, 100f, 0f, 0f),
        new(2, 18, 5000f, 0f, 0f),
        new(3, 19, 900f, 0f, 0f),
        new(4, 30, 10f, 0f, 0f)
    ];

    private static readonly Race[] s_races = [Race.Nuian, Race.Hariharan, Race.Elf, Race.Ferre, Race.Dwarf, Race.Warborn];

    [Test]
    public async Task PickRaces_ManySmallBatches_EveryRaceGetsTheSame()
    {
        var bots = new List<Race>();
        for (var batch = 0; batch < 100; batch++)
            bots.AddRange(BotPopulationRules.PickRaces(s_races, bots, 3));

        foreach (var race in s_races)
            await Assert.That(bots.Count(bot => bot == race)).IsEqualTo(50);
    }

    [Test]
    public async Task PickRaces_OneSideMissing_NewBotsGoThere()
    {
        var bots = Enumerable.Range(0, 999).Select(i => i % 3 == 0 ? Race.Nuian : i % 3 == 1 ? Race.Elf : Race.Dwarf).ToList();

        var picked = BotPopulationRules.PickRaces(s_races, bots, 999);

        await Assert.That(picked.Count(race => race == Race.Hariharan)).IsEqualTo(333);
        await Assert.That(picked.Count(race => race == Race.Ferre)).IsEqualTo(333);
        await Assert.That(picked.Count(race => race == Race.Warborn)).IsEqualTo(333);
    }

    [Test]
    public async Task PickRaces_OneRaceAskedFor_OnlyThatRace()
    {
        var picked = BotPopulationRules.PickRaces([Race.Ferre], [Race.Nuian, Race.Ferre], 4);

        await Assert.That(picked).IsEquivalentTo(new[] { Race.Ferre, Race.Ferre, Race.Ferre, Race.Ferre });
    }

    [Test]
    public async Task Reserve_GrowsWithLevel()
    {
        await Assert.That(BotPopulationRules.Reserve(10, 2000)).IsEqualTo(20000L);
        await Assert.That(BotPopulationRules.Reserve(-1, 2000)).IsEqualTo(0L);
    }

    [Test]
    public async Task ForWhims_OnlyWhatIsBeyondTheSavings()
    {
        await Assert.That(BotPopulationRules.ForWhims(25000, 20000)).IsEqualTo(5000L);
        await Assert.That(BotPopulationRules.ForWhims(15000, 20000)).IsEqualTo(0L);
    }

    [Test]
    public async Task ForGear_AShareOfTheMoney()
    {
        await Assert.That(BotPopulationRules.ForGear(10000, 50)).IsEqualTo(5000L);
        await Assert.That(BotPopulationRules.ForGear(10000, 250)).IsEqualTo(10000L);
        await Assert.That(BotPopulationRules.ForGear(-5, 50)).IsEqualTo(0L);
    }

    [Test]
    public async Task AreaLevel_FirstMob_IsItsLevel()
    {
        await Assert.That(BotPopulationRules.AreaLevel(0f, 0, 12)).IsEqualTo(12f);
    }

    [Test]
    public async Task AreaLevel_LaterMobs_MoveTheAverage()
    {
        await Assert.That(BotPopulationRules.AreaLevel(10f, 1, 20)).IsEqualTo(15f);
    }

    [Test]
    public async Task AreaLevel_ManyMobs_FollowsTheNewPlace()
    {
        var level = 5f;
        for (var i = 0; i < 40; i++)
            level = BotPopulationRules.AreaLevel(level, 20 + i, 20);

        await Assert.That(level).IsGreaterThan(19.5f);
    }

    [Test]
    public async Task Outleveled_WellAboveTheMobs_True()
    {
        await Assert.That(BotPopulationRules.Outleveled(20, 15.5f, 6, 6, 4)).IsTrue();
    }

    [Test]
    public async Task Outleveled_TooFewMobsOrSmallGapOrOff_False()
    {
        await Assert.That(BotPopulationRules.Outleveled(20, 15.5f, 5, 6, 4)).IsFalse();
        await Assert.That(BotPopulationRules.Outleveled(20, 17f, 10, 6, 4)).IsFalse();
        await Assert.That(BotPopulationRules.Outleveled(20, 1f, 10, 6, 0)).IsFalse();
    }

    [Test]
    public async Task RefreshDelay_StaysInTheRangeWhicheverWayRound()
    {
        await Assert.That(BotPopulationRules.RefreshDelay(6, 24, 0)).IsEqualTo(TimeSpan.FromHours(6));
        await Assert.That(BotPopulationRules.RefreshDelay(24, 6, 1)).IsEqualTo(TimeSpan.FromHours(24));
        await Assert.That(BotPopulationRules.RefreshDelay(0, 0, 0.5)).IsGreaterThan(TimeSpan.Zero);
    }

    [Test]
    public async Task RefreshChanges_HigherLevelOrGear_True()
    {
        await Assert.That(BotPopulationRules.RefreshChanges(10, 14, false)).IsTrue();
        await Assert.That(BotPopulationRules.RefreshChanges(10, 10, true)).IsTrue();
        await Assert.That(BotPopulationRules.RefreshChanges(10, 10, false)).IsFalse();
    }

    [Test]
    public async Task PickNearestSpawn_TakesTheNearestPlaceOfTheLevel()
    {
        await Assert.That(BotLeveler.PickNearestSpawn(s_places, 20, 3, 10, 0f, 0f)).IsEqualTo(2);
    }

    [Test]
    public async Task PickNearestSpawn_NeverBelowWhereTheBotIsNow()
    {
        await Assert.That(BotLeveler.PickNearestSpawn(s_places, 20, 3, 18, 0f, 0f)).IsEqualTo(2);
        await Assert.That(BotLeveler.PickNearestSpawn(s_places, 20, 3, 19, 0f, 0f)).IsEqualTo(-1);
    }

    [Test]
    public async Task PickNearestSpawn_NothingOfTheLevel_None()
    {
        await Assert.That(BotLeveler.PickNearestSpawn(s_places, 12, 3, 5, 0f, 0f)).IsEqualTo(-1);
    }
}
