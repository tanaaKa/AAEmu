using AAEmu.Game.Models.Game.DoodadObj.Templates;

namespace AAEmu.UnitTests.Game.Models.Game.DoodadObj;

public class ManagedRespawnTests
{
    [Test]
    [Arguments(false, 50)]
    [Arguments(true, 0)]
    public async Task TryGetManagedRespawnDelay_NotManagedOrNoChance_DoesNotComeBack(bool managed, int percent)
    {
        var template = new DoodadTemplate { MgmtSpawn = managed, Percent = percent, MinTime = 30000, MaxTime = 60000 };

        await Assert.That(template.TryGetManagedRespawnDelay(new Random(1), out _)).IsFalse();
    }

    [Test]
    public async Task TryGetManagedRespawnDelay_FullChance_StaysBetweenMinAndMaxTime()
    {
        var template = new DoodadTemplate { MgmtSpawn = true, Percent = 100, MinTime = 30000, MaxTime = 60000 };
        var random = new Random(1);

        for (var i = 0; i < 1000; i++)
        {
            await Assert.That(template.TryGetManagedRespawnDelay(random, out var delay)).IsTrue();
            await Assert.That(delay).IsBetween(30000, 60000);
        }
    }

    [Test]
    public async Task TryGetManagedRespawnDelay_HalfChance_TakesTwiceAsLongOnAverage()
    {
        var template = new DoodadTemplate { MgmtSpawn = true, Percent = 50, MinTime = 30000, MaxTime = 60000 };
        var random = new Random(1);
        var total = 0L;

        for (var i = 0; i < 20000; i++)
        {
            template.TryGetManagedRespawnDelay(random, out var delay);
            total += delay;
        }

        await Assert.That(total / 20000.0).IsBetween(87000.0, 93000.0);
    }

    [Test]
    public async Task TryGetManagedRespawnDelay_VeryLongTimes_NeverBecomesNegative()
    {
        var template = new DoodadTemplate { MgmtSpawn = true, Percent = 1, MinTime = 86400000, MaxTime = 88800000 };
        var random = new Random(1);

        for (var i = 0; i < 1000; i++)
        {
            template.TryGetManagedRespawnDelay(random, out var delay);
            await Assert.That(delay).IsGreaterThanOrEqualTo(86400000);
        }
    }
}
