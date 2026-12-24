using AAEmu.Game.Models.Game.World.Zones;

namespace AAEmu.UnitTests.Game.Models.Game.World.Zones;

public class ZoneConflictTests
{
    [Test]
    public async Task CountsKills_ZoneWithThresholds_IsTrue()
    {
        var conflict = new ZoneConflict(null);
        await Assert.That(conflict.CountsKills).IsFalse();

        conflict.NumKills[4] = 250;
        await Assert.That(conflict.CountsKills).IsTrue();
    }

    [Test]
    public async Task AddZoneKill_BelowTheFirstThreshold_IsAddedUp()
    {
        var conflict = new ZoneConflict(null);
        for (var i = 0; i < 5; i++)
            conflict.NumKills[i] = 70 + i * 40;

        conflict.AddZoneKill(5);
        conflict.AddZoneKill();

        await Assert.That(conflict.KillCount).IsEqualTo(6u);
        await Assert.That(conflict.CurrentZoneState).IsEqualTo(ZoneConflictType.Tension);
    }

    [Test]
    public async Task AddZoneKill_ZoneThatChangesByTime_IgnoresIt()
    {
        var conflict = new ZoneConflict(null);

        conflict.AddZoneKill(5);

        await Assert.That(conflict.KillCount).IsEqualTo(0u);
    }
}
