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
    Help,
    RoleTank,
    RoleHealer,
    RoleDamage,
    Role,
    FormationClose,
    FormationLine,
    FormationWedge,
    FormationCircle,
    FormationSpread
}

public static class BotChatCommands
{
    public const string HelpText = "I understand: follow, stay, attack, grind, leave, role, tank, heal, dps, close, line, wedge, circle, spread";

    /// <summary>The formation a command asks for, when it is one</summary>
    public static BotFormation? FormationOf(BotChatCommand command)
    {
        return command switch
        {
            BotChatCommand.FormationClose => BotFormation.Close,
            BotChatCommand.FormationLine => BotFormation.Line,
            BotChatCommand.FormationWedge => BotFormation.Wedge,
            BotChatCommand.FormationCircle => BotFormation.Circle,
            BotChatCommand.FormationSpread => BotFormation.Spread,
            _ => null
        };
    }

    /// <summary>The role a command asks for, when it is one</summary>
    public static BotRole? RoleOf(BotChatCommand command)
    {
        return command switch
        {
            BotChatCommand.RoleTank => BotRole.Tank,
            BotChatCommand.RoleHealer => BotRole.Healer,
            BotChatCommand.RoleDamage => BotRole.Damage,
            _ => null
        };
    }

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
            "tank" => BotChatCommand.RoleTank,
            "heal" or "healer" => BotChatCommand.RoleHealer,
            "dps" or "damage" => BotChatCommand.RoleDamage,
            "role" or "roles" => BotChatCommand.Role,
            "close" or "stack" => BotChatCommand.FormationClose,
            "line" => BotChatCommand.FormationLine,
            "wedge" => BotChatCommand.FormationWedge,
            "circle" => BotChatCommand.FormationCircle,
            "spread" => BotChatCommand.FormationSpread,
            _ => BotChatCommand.None
        };
    }
}
