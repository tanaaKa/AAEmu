using AAEmu.Game.Models.Game.Chat;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// A bot that could help found an expedition
/// </summary>
public readonly record struct BotExpeditionCandidate(uint Id, int Level, long Money);

/// <summary>
/// A bot expedition as the member planning sees it
/// </summary>
/// <param name="Id">The expedition id</param>
/// <param name="Faction">The faction its members have to be of</param>
/// <param name="Size">How many members it has now</param>
/// <param name="CanInvite">Whether a bot that may invite is online in it</param>
public readonly record struct BotExpeditionSlot(uint Id, uint Faction, int Size, bool CanInvite);

/// <summary>
/// A family with bots in it as the family planning sees it
/// </summary>
/// <param name="Id">The family id</param>
/// <param name="Faction">The faction of its head</param>
/// <param name="Size">How many members it has now</param>
/// <param name="HeadId">The character id of its head when that is a bot that is online, otherwise 0</param>
public readonly record struct BotFamilySlot(uint Id, uint Faction, int Size, uint HeadId);

/// <summary>
/// What changed for a member of an expedition between two looks at it
/// </summary>
public enum BotExpeditionChange
{
    None,
    Joined,
    CameOnline,
    LeveledUp
}

/// <summary>
/// The decisions behind bot expeditions and families, kept free of game objects so they can be tested
/// </summary>
public static class BotExpeditionsRules
{
    /// <summary>What the server allows as an expedition name unless the config says otherwise</summary>
    public const string DefaultNamePattern = "^[a-zA-Zа-яА-Я ]{3,32}$";

    /// <summary>A party holds five, and founding goes through a party</summary>
    public const int MaxPartySize = 5;

    /// <summary>The client shows no more than eight family members</summary>
    public const int MaxFamilySize = 8;

    private const uint UnguildedSalt = 0x45585044;
    private const uint OfficerSalt = 0x4F464643;
    private const uint FamilySalt = 0x46414D4C;
    private const uint SizeSalt = 0x53495A45;

    private static readonly string[] s_adjectives =
    [
        "Crimson", "Silent", "Golden", "Iron", "Midnight", "Wandering", "Lost", "Broken", "Savage", "Gentle", "Lazy", "Hungry",
        "Sleepy", "Ancient", "Burning", "Frozen", "Hollow", "Rusty", "Lucky", "Reckless", "Humble", "Salty", "Drunken", "Emerald",
        "Scarlet", "Silver", "Wicked", "Noble", "Feral", "Jolly", "Grim", "Eternal", "Stormy", "Quiet", "Fallen", "Rising",
        "Honest", "Crooked", "Daring", "Free"
    ];

    private static readonly string[] s_plurals =
    [
        "Wolves", "Ravens", "Lions", "Sailors", "Farmers", "Wanderers", "Outlaws", "Knights", "Merchants", "Dragons", "Foxes",
        "Vagabonds", "Pioneers", "Corsairs", "Rangers", "Sentinels", "Reavers", "Pilgrims", "Traders", "Shepherds", "Hunters",
        "Brewers", "Drifters", "Guardians", "Nomads", "Raiders", "Smugglers", "Yatas", "Donkeys", "Gliders", "Fishermen",
        "Lanterns", "Anchors", "Blades", "Shields", "Owls", "Bears", "Serpents", "Legends", "Strangers"
    ];

    private static readonly string[] s_firsts =
    [
        "Storm", "Moon", "Sun", "Star", "Sea", "Stone", "Thunder", "Shadow", "Dawn", "Dusk", "Frost", "Ember", "Wind", "Tide",
        "Ash", "Thorn", "Iron", "Raven", "Wolf", "Dragon", "Harvest", "Salt", "Oak", "Rune", "Glory", "Honor", "Blood", "Cloud",
        "River", "Sky"
    ];

    private static readonly string[] s_agents =
    [
        "Riders", "Callers", "Chasers", "Breakers", "Seekers", "Keepers", "Walkers", "Singers", "Runners", "Watchers", "Bringers",
        "Weavers", "Dancers", "Hunters", "Wardens", "Company", "Legion", "Order", "Circle", "Brigade", "Fleet", "Caravan",
        "Covenant", "Vanguard", "Syndicate", "Guild", "Clan", "Tavern", "Union", "Crew"
    ];

    private static readonly string[] s_places =
    [
        "Solzreed", "Gweonid", "Lilyut", "Dewstone", "Marianople", "Tigerspine", "Mahadevi", "Arcum", "Falcorth", "Villanelle",
        "Ynystere", "Halcyona", "Cinderstone", "Sanddeep", "Rookborne", "Windscour", "Perinoor", "Hellswamp", "Aubre", "Karkasse"
    ];

    /// <summary>
    /// Makes up an expedition name of two words, such as "Crimson Wolves", "Storm Riders", "Solzreed Rangers" or "The Wanderers".
    /// Only letters and one space, so it passes the server's default name rule.
    /// </summary>
    public static string GenerateName(Random random)
    {
        var kind = random.Next(100);
        if (kind < 40)
            return $"{Pick(s_adjectives, random)} {Pick(s_plurals, random)}";
        if (kind < 75)
            return $"{Pick(s_firsts, random)} {Pick(s_agents, random)}";
        if (kind < 90)
            return $"{Pick(s_places, random)} {(random.Next(2) == 0 ? Pick(s_plurals, random) : Pick(s_agents, random))}";
        return $"The {Pick(s_plurals, random)}";
    }

    /// <summary>
    /// Makes up a name that no expedition has yet and that the server accepts
    /// </summary>
    /// <param name="taken">Names in use</param>
    /// <param name="allowed">The server's name rule, null for no extra rule</param>
    /// <returns>Null when no free name came up, which only happens when nearly every name is taken or the rule refuses them all</returns>
    public static string NextName(Random random, IReadOnlyCollection<string> taken, Func<string, bool> allowed = null)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var name = GenerateName(random);
            if (taken != null && taken.Contains(name, StringComparer.OrdinalIgnoreCase))
                continue;
            if (allowed != null && !allowed(name))
                continue;
            return name;
        }

        return null;
    }

    private static string Pick(string[] words, Random random) => words[random.Next(words.Length)];

    /// <summary>
    /// A number that is always the same for the same id and looks random across ids. Lets a bot keep its role
    /// over a server restart without anything being stored.
    /// </summary>
    public static uint Mix(uint id, uint salt)
    {
        var x = unchecked(id * 2654435761u + salt);
        x ^= x >> 16;
        x = unchecked(x * 0x85EBCA6Bu);
        x ^= x >> 13;
        x = unchecked(x * 0xC2B2AE35u);
        x ^= x >> 16;
        return x;
    }

    private static bool InShare(uint id, uint salt, int percent) => percent > 0 && Mix(id, salt) % 100 < percent;

    /// <summary>
    /// Whether a bot is one of those that never join a bot expedition by themselves
    /// </summary>
    public static bool StaysUnguilded(uint characterId, int unguildedPercent) => InShare(characterId, UnguildedSalt, unguildedPercent);

    /// <summary>
    /// Whether a bot is one of those its expedition's owner makes an officer
    /// </summary>
    public static bool IsOfficer(uint characterId, int officerPercent) => InShare(characterId, OfficerSalt, officerPercent);

    /// <summary>
    /// Whether a bot is one of those that look for a family
    /// </summary>
    public static bool WantsFamily(uint characterId, int familyPercent) => InShare(characterId, FamilySalt, familyPercent);

    /// <summary>
    /// The size an expedition or family is filled up to. Each has its own between the two limits, and keeps it.
    /// </summary>
    public static int TargetSize(uint groupId, int min, int max)
    {
        min = Math.Max(1, min);
        max = Math.Max(min, max);
        return min + (int)(Mix(groupId, SizeSalt) % (uint)(max - min + 1));
    }

    /// <summary>
    /// Whether an expedition is one the bots run. That is one a bot owns, or one whose owner is gone and that has
    /// nobody but bots left in it.
    /// </summary>
    public static bool IsBotExpedition(bool ownerIsBot, bool ownerIsMember, int botMembers, int members)
    {
        return ownerIsBot || (!ownerIsMember && members > 0 && botMembers == members);
    }

    /// <summary>
    /// How many bot expeditions a faction should have: the configured number, but no more than there are bots to
    /// bring each to its smallest size, and none while there are not even enough bots for the founding party.
    /// </summary>
    /// <param name="guildableBots">Bots of the faction that are in a bot expedition or would join one</param>
    public static int WantedExpeditions(int configured, int guildableBots, int sizeMin, int partySize)
    {
        if (configured <= 0 || guildableBots < Math.Max(2, partySize))
            return 0;

        return Math.Clamp(guildableBots / Math.Max(1, sizeMin), 1, configured);
    }

    /// <summary>
    /// Picks the bots that found an expedition together. The server wants a party of a given size in which
    /// everyone has the level for it, and the founder pays, so the richest one founds.
    /// </summary>
    /// <returns>The founder first, then the rest of the party. Empty when there are too few bots or the party would be larger than a party can be.</returns>
    public static List<uint> PickFounders(IReadOnlyList<BotExpeditionCandidate> candidates, int partySize, int minLevel)
    {
        // The server refuses a founder who is not in a party, so two is the least
        partySize = Math.Max(2, partySize);
        if (partySize > MaxPartySize)
            return [];

        var fit = candidates.Where(candidate => candidate.Level >= minLevel).ToList();
        if (fit.Count < partySize)
            return [];

        var founder = fit.OrderByDescending(candidate => candidate.Money).ThenBy(candidate => candidate.Id).First();
        var result = new List<uint> { founder.Id };
        result.AddRange(fit.Where(candidate => candidate.Id != founder.Id).Take(partySize - 1).Select(candidate => candidate.Id));
        return result;
    }

    /// <summary>
    /// Decides which bots without an expedition join which bot expedition. A bot only joins one of its own
    /// faction that has room and somebody online to invite it, the emptiest one first. The share of bots that
    /// stay on their own is left out.
    /// </summary>
    /// <param name="unguilded">Online bots without an expedition: character id and faction</param>
    /// <param name="max">How many joins to plan at most</param>
    public static List<(uint BotId, uint ExpeditionId)> AssignMembers(IReadOnlyList<(uint Id, uint Faction)> unguilded,
        IReadOnlyList<BotExpeditionSlot> expeditions, int sizeMin, int sizeMax, int unguildedPercent, int max)
    {
        var result = new List<(uint, uint)>();
        if (max <= 0 || expeditions.Count == 0)
            return result;

        var sizes = expeditions.Select(expedition => expedition.Size).ToArray();
        var targets = expeditions.Select(expedition => TargetSize(expedition.Id, sizeMin, sizeMax)).ToArray();

        foreach (var (id, faction) in unguilded)
        {
            if (result.Count >= max)
                break;
            if (faction == 0 || StaysUnguilded(id, unguildedPercent))
                continue;

            var best = -1;
            for (var i = 0; i < expeditions.Count; i++)
            {
                if (expeditions[i].Faction != faction || !expeditions[i].CanInvite || sizes[i] >= targets[i])
                    continue;

                // Compares how full the two are without dividing
                if (best < 0 || (long)sizes[i] * targets[best] < (long)sizes[best] * targets[i])
                    best = i;
            }

            if (best < 0)
                continue;

            sizes[best]++;
            result.Add((id, expeditions[best].Id));
        }

        return result;
    }

    /// <summary>
    /// The role a bot officer gets: the lowest one that may invite, apart from the owner's
    /// </summary>
    /// <returns>0 when no role below the owner's may invite, there are no officers then</returns>
    public static byte OfficerRole(IEnumerable<(byte Role, bool Invite)> policies)
    {
        byte best = 0;
        foreach (var (role, invite) in policies)
        {
            if (!invite || role is 0 or byte.MaxValue)
                continue;
            if (best == 0 || role < best)
                best = role;
        }

        return best;
    }

    /// <summary>
    /// Whether a bot takes a player's invite to an expedition. A bot without one mostly does. A bot that has one
    /// never does: the server does not let anyone be in two, and does not check that itself when an invite is answered.
    /// </summary>
    /// <param name="fromBot">Invites between bots are planned and answered elsewhere</param>
    /// <param name="roll">A number from 0 to 99</param>
    public static bool ShouldAcceptExpeditionInvite(bool enabled, bool fromBot, bool sameFaction, bool inExpedition, int acceptPercent, int roll)
    {
        if (!enabled || fromBot || !sameFaction || inExpedition)
            return false;

        return roll < acceptPercent;
    }

    /// <summary>
    /// Whether a bot takes a player's invite to a family. People join the family of someone they know, so a bot
    /// mostly accepts its party leader or someone from its expedition and mostly turns a stranger down.
    /// </summary>
    /// <param name="familySize">How many are in the inviter's family now</param>
    /// <param name="roll">A number from 0 to 99</param>
    public static bool ShouldAcceptFamilyInvite(bool enabled, bool fromBot, bool sameFaction, bool inFamily, bool known, int familySize,
        int acceptPercent, int knownPercent, int roll)
    {
        if (!enabled || fromBot || !sameFaction || inFamily || familySize >= MaxFamilySize)
            return false;

        return roll < (known ? knownPercent : acceptPercent);
    }

    /// <summary>
    /// Whether a bot invites a player standing near it to its expedition
    /// </summary>
    /// <param name="minutesSinceAsked">How long ago any bot invited this player, a huge number for never</param>
    /// <param name="roll">A number from 0 to 99</param>
    public static bool ShouldRecruit(bool enabled, bool canInvite, bool targetIsBot, bool targetInExpedition, bool sameFaction,
        float distance, float radius, double minutesSinceAsked, int cooldownMinutes, int chancePercent, int roll)
    {
        if (!enabled || !canInvite || targetIsBot || targetInExpedition || !sameFaction)
            return false;
        if (distance > radius || minutesSinceAsked < cooldownMinutes)
            return false;

        return roll < chancePercent;
    }

    /// <summary>
    /// Decides the next family invite among bots. A family whose head is online and that is below its size gets
    /// another member first; otherwise two bots of one faction that want a family start one.
    /// </summary>
    /// <param name="candidates">Online bots without a family that want one: character id and faction</param>
    /// <returns>Who invites whom, or null when there is nothing to do</returns>
    public static (uint Inviter, uint Invited)? PlanFamily(IReadOnlyList<BotFamilySlot> families, IReadOnlyList<(uint Id, uint Faction)> candidates,
        int sizeMin, int sizeMax)
    {
        sizeMin = Math.Clamp(sizeMin, 2, MaxFamilySize);
        sizeMax = Math.Clamp(sizeMax, sizeMin, MaxFamilySize);

        foreach (var family in families)
        {
            if (family.HeadId == 0 || family.Size >= TargetSize(family.Id, sizeMin, sizeMax))
                continue;

            foreach (var (id, faction) in candidates)
            {
                if (faction == family.Faction && faction != 0 && id != family.HeadId)
                    return (family.HeadId, id);
            }
        }

        for (var i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].Faction == 0)
                continue;

            for (var j = i + 1; j < candidates.Count; j++)
            {
                if (candidates[j].Faction == candidates[i].Faction && candidates[j].Id != candidates[i].Id)
                    return (candidates[i].Id, candidates[j].Id);
            }
        }

        return null;
    }

    /// <summary>
    /// What happened to an expedition member since the last look
    /// </summary>
    /// <param name="known">Whether the member was in the expedition at the last look</param>
    public static BotExpeditionChange Change(bool known, bool wasOnline, int oldLevel, bool isOnline, int level)
    {
        if (!known)
            return BotExpeditionChange.Joined;
        if (!isOnline)
            return BotExpeditionChange.None;
        if (!wasOnline)
            return BotExpeditionChange.CameOnline;

        return level > oldLevel ? BotExpeditionChange.LeveledUp : BotExpeditionChange.None;
    }

    /// <summary>
    /// How many bots answer a player's line in expedition or family chat
    /// </summary>
    /// <param name="listeners">Bots in the channel that are online</param>
    /// <param name="roll">A number from 0 to 99, decides whether anyone answers</param>
    /// <param name="secondRoll">A number from 0 to 99, decides whether a second bot joins in</param>
    public static int ReplyCount(BotChatTopic topic, int replyPercent, int listeners, int roll, int secondRoll)
    {
        if (topic == BotChatTopic.None || listeners <= 0 || roll >= replyPercent)
            return 0;

        // A hello or a "ding" gets more than one answer in a guild, the rest gets one
        var chatty = topic is BotChatTopic.Greeting or BotChatTopic.Cheer or BotChatTopic.Farewell;
        return chatty && listeners > 1 && secondRoll < 40 ? 2 : 1;
    }

    /// <summary>
    /// Whether a chat channel is one of the two this feature talks in
    /// </summary>
    public static bool IsGroupChat(ChatType type) => type is ChatType.Clan or ChatType.Family;
}
