namespace AAEmu.Game.Models.Game.Bots;

/// <summary>Somebody in the party a player can speak to</summary>
/// <param name="Name">Name of the character</param>
/// <param name="IsBot">False for players, whose names are known so that nobody else feels spoken to</param>
/// <param name="Role">What the character does in the party</param>
public readonly record struct BotPartyMember(string Name, bool IsBot, BotRole Role);

/// <summary>What a player said in party chat and to whom</summary>
/// <param name="Order">The line without the names</param>
/// <param name="Called">Names of the bots it is meant for, in the order of the party</param>
/// <param name="IsAddressed">False when the leader did not say whom the line is for, it then goes to every bot</param>
/// <param name="Unclear">A short name that fits several members, empty when there is none</param>
public sealed record BotPartyCall(string Order, IReadOnlyList<string> Called, bool IsAddressed, string Unclear = "")
{
    /// <summary>Whether a bot has to follow the order</summary>
    public bool IsFor(string name) => Called.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>One bot speaks for all when an order goes to several of them</summary>
    public bool IsSpeaker(string name) => Called.Count > 0 && Called[0].Equals(name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Works out which bots a line in party chat is for. "Alia stay", "alia and bren attack", "healers follow",
/// "all but Alia stay" and "stay Alia" are all understood.
/// </summary>
public static class BotPartyCallRules
{
    /// <summary>The first letters of a name are enough from this length on</summary>
    private const int ShortestName = 3;

    private static readonly char[] s_marks = [',', ':', ';', '.', '!', '?', '@'];

    /// <summary>Reads a line of party chat</summary>
    /// <param name="message">What the leader said</param>
    /// <param name="members">Everybody else in the party</param>
    public static BotPartyCall Read(string message, IReadOnlyList<BotPartyMember> members)
    {
        var words = (message ?? "").Replace(",", ", ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var everyone = Bots(members, _ => true);

        // Names in front, "Alia stay"
        var first = new Selection(members);
        var count = 0;
        while (count < words.Length && MayBeName(words[count], count, members) && first.Take(words[count]))
            count++;

        // A role in front is only a name for somebody when an order comes after it, "heal" alone is an order itself
        if (count == 0 && words.Length > 1 && IsCommand(words[1]) && first.TakeRole(words[0]))
            count = 1;

        if (count > 0 && count < words.Length && first.IsComplete)
        {
            // A short name only matters when the leader really gave an order
            var order = string.Join(' ', words[count..]);
            return first.Unclear.Length > 0 && IsCommand(order)
                ? new BotPartyCall("", everyone, true, first.Unclear)
                : new BotPartyCall(order, first.Bots, true);
        }

        // Names behind, "stay Alia". Not for orders where a name behind means somebody else, such as "heal Alia".
        if (words.Length > 1 && CanNameBehind(BotChatCommands.Parse(message)))
        {
            var last = new Selection(members);
            if (words[1..].All(word => last.Take(word)) && last.IsComplete)
                return last.Unclear.Length > 0 ? new BotPartyCall("", everyone, true, last.Unclear) : new BotPartyCall(words[0], last.Bots, true);
        }

        return new BotPartyCall(message ?? "", everyone, false);
    }

    /// <summary>Whether somebody in the party can give orders. Every player can, of the bots only one that leads.</summary>
    public static bool MayOrder(bool isLeader, bool isBot) => isLeader || !isBot;

    /// <summary>Whether an order changes or takes so much that the leader has to say whom it is for</summary>
    public static bool NeedsAddress(BotChatCommand command)
    {
        return command is BotChatCommand.RoleTank or BotChatCommand.RoleHealer or BotChatCommand.RoleDamage
            or BotChatCommand.Bags or BotChatCommand.Give or BotChatCommand.Sell or BotChatCommand.Equip or BotChatCommand.Use;
    }

    /// <summary>Whether every bot has something of its own to answer, for the other orders one speaks for all</summary>
    public static bool EveryoneAnswers(BotChatCommand command)
    {
        return command is BotChatCommand.Role or BotChatCommand.Strategy or BotChatCommand.Bags or BotChatCommand.Sell
            or BotChatCommand.Equip or BotChatCommand.Use;
    }

    private static bool CanNameBehind(BotChatCommand command)
    {
        return command is BotChatCommand.Follow or BotChatCommand.Stay or BotChatCommand.Grind or BotChatCommand.Leave or BotChatCommand.Role
            or BotChatCommand.Passive or BotChatCommand.Defensive or BotChatCommand.Aggressive or BotChatCommand.Loot or BotChatCommand.NoLoot
            or BotChatCommand.Tight or BotChatCommand.Loose or BotChatCommand.Strategy or BotChatCommand.Bags or BotChatCommand.Sell;
    }

    private static bool IsCommand(string word) => BotChatCommands.Parse(word) != BotChatCommand.None;

    /// <summary>A word that is an order is only a name when somebody is really called that and it stands first</summary>
    private static bool MayBeName(string word, int index, IReadOnlyList<BotPartyMember> members)
    {
        if (!IsCommand(word))
            return true;

        var name = word.Trim(s_marks);
        return index == 0 && members.Any(member => member.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> Bots(IEnumerable<BotPartyMember> members, Func<BotPartyMember, bool> isMeant)
    {
        return members.Where(member => member.IsBot && isMeant(member)).Select(member => member.Name).ToList();
    }

    /// <summary>The members named so far</summary>
    private sealed class Selection(IReadOnlyList<BotPartyMember> members)
    {
        private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        private bool _isLeavingOut;
        private bool _isWaiting = true;

        /// <summary>True when the words so far name somebody and do not end in the middle, such as after "and"</summary>
        public bool IsComplete => !_isWaiting;

        public string Unclear { get; private set; } = "";

        public List<string> Bots => Bots(members, member => _names.Contains(member.Name));

        /// <summary>Reads one word</summary>
        /// <returns>False when the word names nobody</returns>
        public bool Take(string word)
        {
            var text = word.Trim(s_marks).ToLowerInvariant();
            if (text.Length == 0)
                return false;

            switch (text)
            {
                case "and" or "&" or "+" when !_isWaiting:
                    _isWaiting = true;
                    return true;
                case "but" or "except" or "without" when !_isWaiting && !_isLeavingOut:
                    _isLeavingOut = true;
                    _isWaiting = true;
                    return true;
                case "all" or "everyone" or "everybody" or "bots":
                    return Add(_ => true);
                case "tanks" or "healers" or "damagers":
                    return TakeRole(text);
            }

            if (members.Any(member => member.Name.Equals(text, StringComparison.OrdinalIgnoreCase)))
                return Add(member => member.Name.Equals(text, StringComparison.OrdinalIgnoreCase));
            if (text.Length < ShortestName)
                return false;

            var near = members.Where(member => member.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (near.Count == 0)
                return false;
            if (near.Count > 1)
                Unclear = text;
            return Add(member => near.Contains(member));
        }

        /// <summary>Reads a role such as "healer" as everybody who has it</summary>
        public bool TakeRole(string word)
        {
            BotRole? role = word.Trim(s_marks).ToLowerInvariant() switch
            {
                "tank" or "tanks" => BotRole.Tank,
                "healer" or "healers" => BotRole.Healer,
                "dps" or "damage" or "damagers" => BotRole.Damage,
                _ => null
            };
            return role.HasValue && Add(member => member.Role == role.Value);
        }

        private bool Add(Func<BotPartyMember, bool> isMeant)
        {
            foreach (var member in members.Where(isMeant))
            {
                if (_isLeavingOut)
                    _names.Remove(member.Name);
                else
                    _names.Add(member.Name);
            }

            _isWaiting = false;
            return true;
        }
    }
}
