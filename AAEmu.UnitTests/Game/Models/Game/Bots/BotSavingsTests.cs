using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotSavingsTests
{
    [Test]
    [Arguments(100000, 10000, 500000, 60, 54000)]
    [Arguments(5000, 10000, 500000, 60, 0)]
    [Arguments(900000, 10000, 100000, 60, 100000)]
    [Arguments(100000, 0, 500000, 0, 0)]
    public async Task SetAside_DifferentPurses_KeepsAShareUpToThePrice(long money, long reserve, long price, int percent, long expected)
    {
        await Assert.That(BotSavingsRules.SetAside(money, reserve, price, percent)).IsEqualTo(expected);
    }

    [Test]
    public async Task CanAfford_ReserveWouldBeTouched_Waits()
    {
        await Assert.That(BotSavingsRules.CanAfford(109999, 10000, 100000)).IsFalse();
        await Assert.That(BotSavingsRules.CanAfford(110000, 10000, 100000)).IsTrue();
    }

    [Test]
    [Arguments(60000, 10000, 100000, 50)]
    [Arguments(0, 10000, 100000, 0)]
    [Arguments(900000, 10000, 100000, 100)]
    [Arguments(0, 0, 0, 100)]
    public async Task Progress_DifferentPurses_StaysBetweenNothingAndAll(long money, long reserve, long price, int expected)
    {
        await Assert.That(BotSavingsRules.Progress(money, reserve, price)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("Dappled Lilyut Horse", true)]
    [Arguments("Bloodclaw Ursun", true)]
    [Arguments("Ursun Pet Whistle", false)]
    [Arguments("Bjorne Mirage", false)]
    [Arguments("Carrot", false)]
    [Arguments("", false)]
    public async Task IsMountName_DifferentItems_FindsAnimalsToRide(string name, bool expected)
    {
        await Assert.That(BotSavingsRules.IsMountName(name, ["lilyut horse", "bjorne", "ursun", "boar"])).IsEqualTo(expected);
    }

    [Test]
    public async Task BetterGlider_SeveralOffered_TakesTheBestItCanFly()
    {
        GliderCandidate[] gliders = [new(1, "Plain", 1, 10, -1, 1000), new(2, "Good", 1, 30, -1, 50000), new(3, "Best", 1, 50, -1, 90000), new(4, "Gift", 1, 40, -1, 0)];

        await Assert.That(BotSavingsRules.BetterGlider(gliders, 45, 10, 7)?.Id).IsEqualTo(2u);
        await Assert.That(BotSavingsRules.BetterGlider(gliders, 45, 30, 7)).IsNull();
        await Assert.That(BotSavingsRules.BetterGlider(gliders, 55, 30, 7)?.Id).IsEqualTo(3u);
    }
}
