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
    FormationSpread,
    Bags,
    Give,
    Sell,
    Equip,
    Use,
    Passive,
    Defensive,
    Aggressive,
    Loot,
    NoLoot,
    Tight,
    Loose,
    Strategy
}

public static class BotChatCommands
{
    public const string HelpText = "I understand: follow, stay, attack, grind, leave, role, tank, heal, dps, close, line, wedge, circle, spread, " +
                                   "passive, defensive, aggressive, loot, noloot, tight, loose, strategy, bags, give, sell, equip, use";

    public const string AddressHelpText = "In party chat start with whom you mean, like Alia stay, alia and bren attack, healers follow, all but Alia stay or all sell";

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
        return Parse(message, out _);
    }

    /// <summary>
    /// Reads a chat line as a command and hands back what came after the first word, such as the name of an item
    /// </summary>
    public static BotChatCommand Parse(string message, out string argument)
    {
        argument = "";
        if (string.IsNullOrWhiteSpace(message))
            return BotChatCommand.None;

        var trimmed = message.Trim();
        var end = trimmed.IndexOfAny([' ', '!', '.', ',', '?']);
        var word = (end < 0 ? trimmed : trimmed[..end]).ToLowerInvariant();
        if (end >= 0)
            argument = trimmed[(end + 1)..].Trim();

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
            "bags" or "bag" or "inventory" or "items" => BotChatCommand.Bags,
            "give" => BotChatCommand.Give,
            "sell" => BotChatCommand.Sell,
            "equip" or "wear" => BotChatCommand.Equip,
            "use" or "cast" => BotChatCommand.Use,
            "passive" => BotChatCommand.Passive,
            "defensive" or "defend" => BotChatCommand.Defensive,
            "aggressive" => BotChatCommand.Aggressive,
            "loot" => BotChatCommand.Loot,
            "noloot" => BotChatCommand.NoLoot,
            "tight" or "near" => BotChatCommand.Tight,
            "loose" or "free" => BotChatCommand.Loose,
            "strategy" or "strat" or "stance" => BotChatCommand.Strategy,
            _ => BotChatCommand.None
        };
    }
}
