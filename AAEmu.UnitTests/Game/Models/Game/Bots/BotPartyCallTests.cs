using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotPartyCallTests
{
    private static readonly BotPartyMember[] s_party =
    [
        new("Alia", true, BotRole.Tank),
        new("Bren", true, BotRole.Healer),
        new("Marok", true, BotRole.Damage),
        new("Marina", true, BotRole.Damage),
        new("Johnny", false, BotRole.Damage)
    ];

    private const string Everyone = "Alia Bren Marok Marina";

    [Test]
    [Arguments("stay", "stay", Everyone, false)]
    [Arguments("follow me please", "follow me please", Everyone, false)]
    [Arguments("all stay", "stay", Everyone, true)]
    [Arguments("Everyone, attack!", "attack!", Everyone, true)]
    [Arguments("Alia stay", "stay", "Alia", true)]
    [Arguments("alia: stay", "stay", "Alia", true)]
    [Arguments("@Alia tank", "tank", "Alia", true)]
    [Arguments("ali follow", "follow", "Alia", true)]
    [Arguments("alia and bren attack", "attack", "Alia Bren", true)]
    [Arguments("Alia,Bren stay", "stay", "Alia Bren", true)]
    [Arguments("alia marok & bren stay", "stay", "Alia Bren Marok", true)]
    [Arguments("healers follow", "follow", "Bren", true)]
    [Arguments("tank attack", "attack", "Alia", true)]
    [Arguments("dps stay", "stay", "Marok Marina", true)]
    [Arguments("tanks and healers stay", "stay", "Alia Bren", true)]
    [Arguments("all but alia stay", "stay", "Bren Marok Marina", true)]
    [Arguments("everyone except healers and alia attack", "attack", "Marok Marina", true)]
    [Arguments("stay Alia", "stay", "Alia", true)]
    [Arguments("stay alia and bren!", "stay", "Alia Bren", true)]
    [Arguments("Bren equip Oak Staff", "equip Oak Staff", "Bren", true)]
    [Arguments("Johnny stay", "stay", "", true)]
    public async Task Read_OrderInPartyChat_GoesToTheRightBots(string message, string order, string called, bool isAddressed)
    {
        var call = BotPartyCallRules.Read(message, s_party);

        await Assert.That(call.Order).IsEqualTo(order);
        await Assert.That(string.Join(' ', call.Called)).IsEqualTo(called);
        await Assert.That(call.IsAddressed).IsEqualTo(isAddressed);
        await Assert.That(call.Unclear).IsEqualTo("");
    }

    [Test]
    [Arguments("mar stay")]
    [Arguments("stay mar")]
    public async Task Read_ShortNameOfSeveral_IsUnclear(string message)
    {
        await Assert.That(BotPartyCallRules.Read(message, s_party).Unclear).IsEqualTo("mar");
    }

    [Test]
    [Arguments("hello there")]
    [Arguments("alia you did great")]
    [Arguments("mar is a funny word")]
    [Arguments("Alia")]
    [Arguments("Alia and")]
    [Arguments("")]
    [Arguments(null)]
    public async Task Read_Conversation_HoldsNoOrder(string message)
    {
        var call = BotPartyCallRules.Read(message, s_party);

        await Assert.That(BotChatCommands.Parse(call.Order)).IsEqualTo(BotChatCommand.None);
        await Assert.That(call.Unclear).IsEqualTo("");
    }

    [Test]
    [Arguments("heal Alia", BotChatCommand.RoleHealer)]
    [Arguments("attack alia", BotChatCommand.Attack)]
    public async Task Read_NameThatMeansSomebodyElse_IsNotWhoTheOrderIsFor(string message, BotChatCommand expected)
    {
        var call = BotPartyCallRules.Read(message, s_party);

        await Assert.That(call.IsAddressed).IsFalse();
        await Assert.That(BotChatCommands.Parse(call.Order)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsSpeaker_OrderToSeveral_OnlyTheFirstAnswers()
    {
        var call = BotPartyCallRules.Read("all follow", s_party);

        await Assert.That(call.IsSpeaker("Alia")).IsTrue();
        await Assert.That(call.IsSpeaker("Bren")).IsFalse();
        await Assert.That(call.IsFor("bren")).IsTrue();
    }

    [Test]
    public async Task Read_BotNamedLikeAnOrder_CanStillBeCalled()
    {
        var call = BotPartyCallRules.Read("Hunt stay", [new BotPartyMember("Hunt", true, BotRole.Damage), new BotPartyMember("Alia", true, BotRole.Tank)]);

        await Assert.That(string.Join(' ', call.Called)).IsEqualTo("Hunt");
        await Assert.That(call.Order).IsEqualTo("stay");
    }

    [Test]
    [Arguments(true, false, true)]
    [Arguments(false, false, true)]
    [Arguments(true, true, true)]
    [Arguments(false, true, false)]
    public async Task MayOrder_EveryPlayer_AndOnlyABotThatLeads(bool isLeader, bool isBot, bool expected)
    {
        await Assert.That(BotPartyCallRules.MayOrder(isLeader, isBot)).IsEqualTo(expected);
    }
}
