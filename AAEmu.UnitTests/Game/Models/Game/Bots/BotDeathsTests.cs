using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotDeathsTests
{
    private static readonly DateTime s_now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task CountRecent_OldDeaths_AreNotCounted()
    {
        var deaths = new List<DateTime> { s_now.AddMinutes(-30), s_now.AddMinutes(-9), s_now.AddMinutes(-1), s_now };

        await Assert.That(BotDeaths.CountRecent(deaths, s_now, 10)).IsEqualTo(3);
    }

    [Test]
    public async Task Judge_FewDeaths_GoesBack()
    {
        await Assert.That(BotDeaths.Judge(2, 3, 300f, 60f)).IsEqualTo(BotDeathVerdict.GoBack);
    }

    [Test]
    public async Task Judge_ManyDeathsFarFromRevivePoint_LiesLow()
    {
        await Assert.That(BotDeaths.Judge(3, 3, 300f, 60f)).IsEqualTo(BotDeathVerdict.LieLow);
    }

    [Test]
    public async Task Judge_ManyDeathsAtRevivePoint_Relocates()
    {
        await Assert.That(BotDeaths.Judge(4, 3, 20f, 60f)).IsEqualTo(BotDeathVerdict.Relocate);
    }

    [Test]
    public async Task Judge_CheckTurnedOff_AlwaysGoesBack()
    {
        await Assert.That(BotDeaths.Judge(50, 0, 5f, 60f)).IsEqualTo(BotDeathVerdict.GoBack);
    }

    [Test]
    public async Task IsStray_MobFarFromItsPlace_IsAStray()
    {
        await Assert.That(BotDeaths.IsStray(120f, 60f)).IsTrue();
        await Assert.That(BotDeaths.IsStray(40f, 60f)).IsFalse();
        await Assert.That(BotDeaths.IsStray(500f, 0f)).IsFalse();
    }
}
