using AAEmu.Game.Models.Game.TowerDefs;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.TowerDefs;

public class TowerDefRulesTests
{
    [Test]
    [Arguments(11.98f, 12.01f, 12f, true)]
    [Arguments(11.9f, 11.95f, 12f, false)]
    [Arguments(12f, 12.02f, 12f, false)]
    [Arguments(12f, 12f, 12f, false)]
    [Arguments(23.99f, 0.11f, 0.1f, true)]
    [Arguments(23.9f, 0.05f, 0.1f, false)]
    [Arguments(14f, 11.9f, 12f, false)]
    [Arguments(6f, 13f, 12f, true)]
    public async Task HasPassed_ClockMoves_TellsWhetherTheHourWasPassed(float last, float now, float time, bool expected)
    {
        await Assert.That(TowerDefRules.HasPassed(last, now, time)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(11f, 12f, 1f)]
    [Arguments(23f, 1f, 2f)]
    [Arguments(5f, 5f, 0f)]
    public async Task HoursUntil_AlsoOverMidnight_IsNeverNegative(float from, float to, float expected)
    {
        await Assert.That(TowerDefRules.HoursUntil(from, to)).IsEqualTo(expected);
    }

    [Test]
    public async Task FindEventSpawners_SameSpotAsAMonsterOfTheEvent_BelongsToIt()
    {
        (uint, JVector)[] spawners =
        [
            (1, new JVector(100, 100, 5)),   // Called by the event
            (2, new JVector(100.5f, 100, 5)), // On the same spot
            (2, new JVector(130, 100, 5)),   // The same npc a little further
            (3, new JVector(120, 100, 5)),   // Lives there
            (1, new JVector(900, 900, 5))    // Somewhere else
        ];

        var found = TowerDefRules.FindEventSpawners(spawners, new HashSet<uint> { 1 }, [new JVector(105, 100, 50)], 100f);

        await Assert.That(found).IsEquivalentTo(new[] { 0, 1, 2 });
    }

    [Test]
    public async Task IsWaveOver_KillsAndTime_EitherEndsIt()
    {
        await Assert.That(TowerDefRules.IsWaveOver([0, 0], true, 5, 0)).IsTrue();
        await Assert.That(TowerDefRules.IsWaveOver([0, 3], true, 5, 0)).IsFalse();
        await Assert.That(TowerDefRules.IsWaveOver([0, 3], false, 5, 0)).IsTrue();
        await Assert.That(TowerDefRules.IsWaveOver([4, 3], true, 170, 170)).IsTrue();
        await Assert.That(TowerDefRules.IsWaveOver([], true, 100, 0)).IsFalse();
    }

    [Test]
    public async Task PickNext_KindWithTheMostMissing_ComesNext()
    {
        await Assert.That(TowerDefRules.PickNext([(1u, 10, 4), (2u, 9, 2)])).IsEqualTo(2u);
        await Assert.That(TowerDefRules.PickNext([(1u, 3, 3), (2u, 0, 0)])).IsNull();
    }

    [Test]
    public async Task Advance_WavesWithTimeAndKills_GoesThroughThemToTheEnd()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var place = new JVector(1, 2, 3);
        var site = new TowerDefSite(3, "Rift", "", "", 12f, 10, 3600, 1, [place], 1, 1, 50,
            [new TowerDefWave("one", 60, true, [place], new Dictionary<uint, int>()), new TowerDefWave("two", 0, true, [place], new Dictionary<uint, int> { [7] = 1 })]);
        var rift = new TowerDefEvent(site, start);

        await Assert.That(rift.Advance(start.AddSeconds(5))).IsFalse();
        await Assert.That(rift.Advance(start.AddSeconds(10))).IsTrue();
        await Assert.That(rift.Wave.Message).IsEqualTo("one");
        await Assert.That(rift.NextMonster(place, 8, TimeSpan.FromSeconds(2), start.AddSeconds(11))).IsNull();
        await Assert.That(rift.Advance(start.AddSeconds(70))).IsTrue();
        await Assert.That(rift.Goals).IsEquivalentTo(new List<(uint, int)> { (7u, 1) });
        await Assert.That(rift.NextMonster(place, 8, TimeSpan.FromSeconds(2), start.AddSeconds(71))).IsEqualTo(7u);
        await Assert.That(rift.NextMonster(place, 8, TimeSpan.FromSeconds(2), start.AddSeconds(72))).IsNull();
        await Assert.That(rift.Advance(start.AddSeconds(1000))).IsFalse();
        await Assert.That(rift.Advance(start.AddSeconds(3600))).IsTrue();
        await Assert.That(rift.IsOver).IsTrue();
        await Assert.That(rift.IsWon).IsFalse();
    }

    [Test]
    public async Task NextMonster_WaveHasEnoughOfItsOwn_CompanionsFillThePlace()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var place = new JVector(1, 2, 3);
        var site = new TowerDefSite(29, "Machines", "", "", 14f, 0, 2400, 1, [place], 1, 1, 15,
            [new TowerDefWave("one", 30, true, [place], new Dictionary<uint, int>()), new TowerDefWave("two", 0, true, [place], new Dictionary<uint, int> { [7] = 0 })])
        { Companions = [9] };
        var rift = new TowerDefEvent(site, start);

        rift.Advance(start);
        await Assert.That(rift.NextMonster(place, 8, TimeSpan.FromSeconds(2), start.AddSeconds(5))).IsNull();
        rift.Advance(start.AddSeconds(30));
        await Assert.That(rift.NextMonster(place, 8, TimeSpan.FromSeconds(2), start.AddSeconds(31))).IsEqualTo(9u);
        await Assert.That(rift.NextMonster(place, 0, TimeSpan.FromSeconds(2), start.AddSeconds(40))).IsNull();
    }
}
