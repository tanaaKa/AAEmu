using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotChatCommandsTests
{
    [Test]
    [Arguments("follow", BotChatCommand.Follow)]
    [Arguments("  Follow me please", BotChatCommand.Follow)]
    [Arguments("COME!", BotChatCommand.Follow)]
    [Arguments("stay", BotChatCommand.Stay)]
    [Arguments("wait.", BotChatCommand.Stay)]
    [Arguments("attack", BotChatCommand.Attack)]
    [Arguments("kill it", BotChatCommand.Attack)]
    [Arguments("grind", BotChatCommand.Grind)]
    [Arguments("hunt", BotChatCommand.Grind)]
    [Arguments("leave", BotChatCommand.Leave)]
    [Arguments("help?", BotChatCommand.Help)]
    public async Task Parse_LineStartingWithCommandWord_GivesThatCommand(string message, BotChatCommand expected)
    {
        await Assert.That(BotChatCommands.Parse(message)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments(null)]
    [Arguments("hello there")]
    [Arguments("should I follow the road")]
    [Arguments("following")]
    public async Task Parse_OrdinaryConversation_IsNotACommand(string message)
    {
        await Assert.That(BotChatCommands.Parse(message)).IsEqualTo(BotChatCommand.None);
    }
}
