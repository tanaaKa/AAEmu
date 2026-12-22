using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotOrderRulesTests
{
    private static readonly string[] s_names = ["Iron Sword", "Iron Sword of the Bear", "Healing Potion", ""];

    [Test]
    public async Task FindByName_ExactNameWinsOverALongerOne()
    {
        string[] names = ["Iron Sword of the Bear", "Iron Sword"];

        await Assert.That(BotOrderRules.FindByName(names, "iron sword")).IsEqualTo(1);
    }

    [Test]
    public async Task FindByName_PartOfAName_FindsTheFirstThatContainsIt()
    {
        await Assert.That(BotOrderRules.FindByName(s_names, "potion")).IsEqualTo(2);
        await Assert.That(BotOrderRules.FindByName(s_names, " SWORD ")).IsEqualTo(0);
    }

    [Test]
    public async Task FindByName_NothingFitsOrNothingAsked_None()
    {
        await Assert.That(BotOrderRules.FindByName(s_names, "axe")).IsEqualTo(-1);
        await Assert.That(BotOrderRules.FindByName(s_names, "  ")).IsEqualTo(-1);
    }

    [Test]
    public async Task TryParseMoney_GoldSilverCopper_AddsUp()
    {
        var ok = BotOrderRules.TryParseMoney("money 2g 50s 7c", out var copper);

        await Assert.That(ok).IsTrue();
        await Assert.That(copper).IsEqualTo(25007L);
    }

    [Test]
    public async Task TryParseMoney_NumberWithoutALetter_IsGold()
    {
        BotOrderRules.TryParseMoney("gold 3", out var copper);

        await Assert.That(copper).IsEqualTo(30000L);
    }

    [Test]
    public async Task TryParseMoney_AnItemNameOrNonsense_IsNotMoney()
    {
        await Assert.That(BotOrderRules.TryParseMoney("Gold Ore", out _)).IsFalse();
        await Assert.That(BotOrderRules.TryParseMoney("money", out _)).IsFalse();
        await Assert.That(BotOrderRules.TryParseMoney("money -5", out _)).IsFalse();
        await Assert.That(BotOrderRules.TryParseMoney("Healing Potion", out _)).IsFalse();
    }

    [Test]
    public async Task FormatMoney_LeavesOutEmptyLeadingUnits()
    {
        await Assert.That(BotOrderRules.FormatMoney(25007)).IsEqualTo("2g 50s 7c");
        await Assert.That(BotOrderRules.FormatMoney(350)).IsEqualTo("3s 50c");
        await Assert.That(BotOrderRules.FormatMoney(9)).IsEqualTo("9c");
    }

    [Test]
    public async Task DescribeBag_AddsUpStacksOfTheSameItem()
    {
        (string, int)[] stacks = [("Healing Potion", 3), ("Iron Sword", 1), ("Healing Potion", 2)];

        var lines = BotOrderRules.DescribeBag(stacks, 120, 3);

        await Assert.That(lines.Count).IsEqualTo(1);
        await Assert.That(lines[0]).IsEqualTo("I have 1s 20c, Healing Potion x5, Iron Sword");
    }

    [Test]
    public async Task DescribeBag_FullBag_StopsAtTheLineLimit()
    {
        var stacks = Enumerable.Range(0, 150).Select(i => ($"A Rather Long Item Name Number {i:000}", 1)).ToList();

        var lines = BotOrderRules.DescribeBag(stacks, 0, 3);

        await Assert.That(lines.Count).IsEqualTo(3);
        await Assert.That(lines[2].EndsWith(", and more")).IsTrue();
    }

    [Test]
    public async Task MayFight_OnItsOwn_Always()
    {
        await Assert.That(BotOrderRules.MayFight(false, BotStance.Passive, true, 500f, 20f)).IsTrue();
    }

    [Test]
    public async Task MayFight_Passive_Never()
    {
        await Assert.That(BotOrderRules.MayFight(true, BotStance.Passive, false, 2f, 20f)).IsFalse();
    }

    [Test]
    public async Task MayFight_ToldToStayNear_OnlyNearTheLeader()
    {
        await Assert.That(BotOrderRules.MayFight(true, BotStance.Assist, true, 12f, 20f)).IsTrue();
        await Assert.That(BotOrderRules.MayFight(true, BotStance.Defensive, true, 35f, 20f)).IsFalse();
        await Assert.That(BotOrderRules.MayFight(true, BotStance.Assist, false, 35f, 20f)).IsTrue();
    }

    [Test]
    public async Task Parse_OrderWithAName_HandsBackTheName()
    {
        var command = BotChatCommands.Parse("give Healing Potion", out var argument);

        await Assert.That(command).IsEqualTo(BotChatCommand.Give);
        await Assert.That(argument).IsEqualTo("Healing Potion");
    }

    [Test]
    public async Task Parse_NewOrderWords_AreUnderstood()
    {
        await Assert.That(BotChatCommands.Parse("bags")).IsEqualTo(BotChatCommand.Bags);
        await Assert.That(BotChatCommands.Parse("Passive!")).IsEqualTo(BotChatCommand.Passive);
        await Assert.That(BotChatCommands.Parse("noloot")).IsEqualTo(BotChatCommand.NoLoot);
        await Assert.That(BotChatCommands.Parse("cast Mend")).IsEqualTo(BotChatCommand.Use);
    }
}
