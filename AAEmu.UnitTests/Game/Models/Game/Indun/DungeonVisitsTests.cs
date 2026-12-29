using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Indun;

namespace AAEmu.UnitTests.Game.Models.Game.Indun;

public class DungeonVisitsTests
{
    [Test]
    public async Task Count_BeforeTheFirstFight_ChargesNobody()
    {
        var visits = new DungeonVisits();

        await Assert.That(visits.Count(1)).IsFalse();
        await Assert.That(visits.Count(1)).IsFalse();
        await Assert.That(visits.HasCounted(1)).IsFalse();
    }

    [Test]
    public async Task Count_AfterTheFirstFight_ChargesEachPlayerOnce()
    {
        var visits = new DungeonVisits();
        visits.Begin();

        await Assert.That(visits.Count(1)).IsTrue();
        await Assert.That(visits.Count(1)).IsFalse();
        await Assert.That(visits.Count(2)).IsTrue();
        await Assert.That(visits.HasCounted(1)).IsTrue();
        await Assert.That(visits.HasCounted(3)).IsFalse();
    }

    [Test]
    public async Task Begin_ManyHitsAtOnce_IsTrueOnce()
    {
        var visits = new DungeonVisits();
        var begun = 0;

        Parallel.For(0, 1000, _ =>
        {
            if (visits.Begin())
                Interlocked.Increment(ref begun);
        });

        await Assert.That(begun).IsEqualTo(1);
    }

    [Test]
    public async Task CheckEntryAttemptCount_OnlyRecordedEntriesUseUpTheLimit()
    {
        var manager = new IndunManager(Mock.Of<ITickManager>().Object, Mock.Of<IWorldManager>().Object, Mock.Of<IZoneManager>().Object, Mock.Of<ITeamManager>().Object);
        var zone = new IndunZone { ZoneGroupId = 47, EnterCount = 3 };

        for (var i = 0; i < 10; i++)
            await Assert.That(manager.CheckEntryAttemptCount(1, 47, zone)).IsTrue();

        manager.AddEntry(1, 47);
        manager.AddEntry(1, 47);
        await Assert.That(manager.CheckEntryAttemptCount(1, 47, zone)).IsTrue();

        manager.AddEntry(1, 47);
        await Assert.That(manager.CheckEntryAttemptCount(1, 47, zone)).IsFalse();
        await Assert.That(manager.CheckEntryAttemptCount(2, 47, zone)).IsTrue();
        await Assert.That(manager.CheckEntryAttemptCount(1, 46, zone)).IsTrue();
    }
}
