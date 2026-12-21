namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What a chat line from a party leader asks a bot to do
/// </summary>
public enum BotChatCommand
{
    None,
    Follow,
    Stay,
    Attack,
    Grind,
    Leave,
    Help
}

public static class BotChatCommands
{
    public const string HelpText = "I understand: follow, stay, attack, grind, leave";

    /// <summary>
    /// Reads a chat line as a command. Only the first word counts and case does not matter,
    /// so ordinary conversation that happens to contain a command word later on is ignored.
    /// </summary>
    public static BotChatCommand Parse(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return BotChatCommand.None;

        var trimmed = message.Trim();
        var end = trimmed.IndexOfAny([' ', '!', '.', ',', '?']);
        var word = (end < 0 ? trimmed : trimmed[..end]).ToLowerInvariant();

        return word switch
        {
            "follow" or "come" => BotChatCommand.Follow,
            "stay" or "stop" or "wait" => BotChatCommand.Stay,
            "attack" or "kill" or "assist" => BotChatCommand.Attack,
            "grind" or "hunt" => BotChatCommand.Grind,
            "leave" or "dismiss" or "bye" => BotChatCommand.Leave,
            "help" or "commands" => BotChatCommand.Help,
            _ => BotChatCommand.None
        };
    }
}
