namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Something in an expedition or family that a bot has a few words for
/// </summary>
public enum BotExpeditionEvent
{
    /// <summary>The bot itself came online and says hello</summary>
    Hello,

    /// <summary>Someone else came online</summary>
    WelcomeBack,

    /// <summary>Someone new joined</summary>
    Welcome,

    /// <summary>Someone gained a level</summary>
    Grats,

    /// <summary>The bot itself just joined after a player's invite</summary>
    JoinedThanks,

    /// <summary>The bot turned an expedition invite down, whispered to the player</summary>
    InviteDeclined,

    /// <summary>The bot invites a player standing next to it, said out loud</summary>
    RecruitPitch,

    /// <summary>The bot itself just joined a player's family</summary>
    FamilyJoined,

    /// <summary>The bot turned a family invite down, whispered to the player</summary>
    FamilyDeclined
}

/// <summary>
/// What bots say in expedition and family chat. Lines can hold the slots {name} (who it is about), {level}
/// and {guild} (the expedition's name); a line is only used when all of its slots can be filled.
/// Typing styles are added when a line is sent, the same way as for all other bot chat.
/// </summary>
public static class BotExpeditionsLines
{
    /// <summary>The slots a line may use</summary>
    public static readonly IReadOnlyList<string> KnownSlots = ["name", "level", "guild"];

    public static readonly IReadOnlyDictionary<BotExpeditionEvent, IReadOnlyList<string>> Events = new Dictionary<BotExpeditionEvent, IReadOnlyList<string>>
    {
        [BotExpeditionEvent.Hello] =
        [
            "hi all", "hey guild", "hello o/", "evening everyone", "morning", "hi hi", "back again", "o/", "hey everyone", "sup guild",
            "hello {guild}", "im on, what did i miss"
        ],
        [BotExpeditionEvent.WelcomeBack] =
        [
            "wb", "wb {name}", "hey {name}", "welcome back", "hi {name} o/", "o/ {name}", "wb!", "hey hey", "hello {name}", "there you are {name}",
            "{name}! hi"
        ],
        [BotExpeditionEvent.Welcome] =
        [
            "welcome {name}", "welcome!", "hi {name}, welcome", "welcome to {guild}", "welcome aboard {name}", "hey {name}, glad you joined",
            "o/ welcome", "new blood, welcome {name}", "welcome welcome", "hi {name}"
        ],
        [BotExpeditionEvent.Grats] =
        [
            "grats", "gz", "grats {name}", "gz {name}", "congrats!", "grats!", "nice one {name}", "ding! grats", "gratz", "level {level} already? grats",
            "gz gz", "keep it up {name}"
        ],
        [BotExpeditionEvent.JoinedThanks] =
        [
            "hi all, thanks for the invite", "hello everyone", "thanks for having me", "hey, new here o/", "hi {guild}", "glad to be here",
            "hello, thanks {name}"
        ],
        [BotExpeditionEvent.InviteDeclined] =
        [
            "thanks but im fine on my own for now", "no thanks, not looking for a guild atm", "appreciate it but ill pass", "maybe later, thanks",
            "im good, thanks though", "not right now sorry"
        ],
        [BotExpeditionEvent.RecruitPitch] =
        [
            "hey {name}, {guild} is recruiting if you want in, sent you an invite", "{name} want to join {guild}? invite sent",
            "we are looking for people in {guild}, sent you an invite {name}", "hi {name}, no guild yet? join us if you like"
        ],
        [BotExpeditionEvent.FamilyJoined] =
        [
            "hello family", "thanks {name}", "hi all o/", "family now, no take backs", "glad to be part of it"
        ],
        [BotExpeditionEvent.FamilyDeclined] =
        [
            "we barely know each other lol", "thanks but no", "a family is a big step, maybe later", "ill pass, sorry", "not looking for a family atm"
        ]
    };

    /// <summary>Small talk that a bot starts in expedition chat, and what other members may answer</summary>
    public static readonly IReadOnlyList<BotChatThread> SmallTalk =
    [
        new("anyone up for some questing later", "sure, ping me", "maybe after this level", "im in"),
        new("how is everyone doing", "good, grinding", "tired lol", "cant complain"),
        new("what level is everyone", "getting there", "lower than i would like", "[one|two|three] more than last week", "do not ask"),
        new("we should do a guild trade run some time", "yes please", "i dont even have a cart", "count me in"),
        new("does anyone have a farm yet", "not yet", "saving for one", "i wish"),
        new("who has spare labor", "nobody ever", "lol", "all gone on gathering"),
        new("quiet in here today", "everyone is busy leveling", "shh im concentrating", "hi"),
        new("i keep running out of bag space", "same", "sell the junk", "story of my life"),
        new("anyone need help with anything", "all good here, thanks", "nah but thanks", "maybe later"),
        new("this guild needs a boat", "and someone who can steer it", "one day", "start saving"),
        new("what is everyone working on", "quests", "gathering mostly", "trying not to die"),
        new("just hit level {level}", "grats", "gz", "nice"),
        new("be right back", "ok", "hurry back", "k"),
        new("good luck out there everyone", "you too", "thanks", "o7"),
        new("where is everyone leveling", "following the quests", "wherever the mobs are", "all over the place"),
        new("{guild} best guild", "obviously", "no bias at all", "o7"),
        new("i need a better weapon", "quest rewards are fine for now", "check the auction house", "dont we all"),
        new("anyone else lose track of time in this game", "every day", "what time is it even", "yes"),
        new("do we have a guild meeting spot", "the nearest tavern", "wherever the quests are", "lol no"),
        new("remind me to repair my gear", "repair your gear", "too late probably", "lol")
    ];

    /// <summary>Small talk that a bot starts in family chat, and what the rest of the family may answer</summary>
    public static readonly IReadOnlyList<BotChatThread> FamilyTalk =
    [
        new("how is the family doing", "all good", "busy but fine", "hungry"),
        new("who is watering the crops today", "not it", "i did it yesterday", "what crops"),
        new("family dinner when", "after this quest", "soon", "always after one more quest"),
        new("anyone need anything from town", "im fine thanks", "bring snacks", "no thanks"),
        new("stay safe out there", "you too", "always", "no promises"),
        new("where is everyone", "questing", "same place as always", "lost, as usual"),
        new("good to see you all on", "you too", "hi family", "o/")
    ];

    /// <summary>What bots answer when a player says something in expedition or family chat</summary>
    public static readonly IReadOnlyDictionary<BotChatTopic, IReadOnlyList<string>> Replies = new Dictionary<BotChatTopic, IReadOnlyList<string>>
    {
        [BotChatTopic.Greeting] = ["hi {name}", "hey", "hello o/", "o/", "hey {name}", "hi hi", "sup {name}", "heya"],
        [BotChatTopic.Farewell] = ["cya {name}", "bye", "gn {name}", "later o/", "take care", "see you tomorrow"],
        [BotChatTopic.Thanks] = ["np", "anytime", "no problem {name}", "sure thing", "thats what the guild is for"],
        [BotChatTopic.Cheer] = ["grats {name}", "gz", "grats!", "nice one", "congrats {name}", "gz gz"],
        [BotChatTopic.Laugh] = ["lol", "haha", "hehe", "xd"],
        [BotChatTopic.Question] = ["no idea sorry", "not sure {name}", "good question", "ask again later, in a fight", "i think so? not sure"],
        [BotChatTopic.Group] = ["i can come in a bit", "sure, invite me", "busy right now, maybe later", "where to"],
        [BotChatTopic.BotAccusation] = ["lol", "who, me?", "beep boop", "rude", "we are all bots on this blessed day"]
    };

    /// <summary>Family titles a bot hands out when it invites another bot</summary>
    public static readonly IReadOnlyList<string> Titles =
    [
        "Brother", "Sister", "Cousin", "Uncle", "Aunt", "Friend", "Partner", "Twin", "Nephew", "Niece", "Rival", "Neighbor"
    ];

    /// <summary>
    /// Picks a line for something that happened
    /// </summary>
    /// <param name="name">Who it is about, null when nobody in particular</param>
    /// <param name="guild">The expedition's name, null in a family</param>
    /// <returns>The finished text, or null when no line fits</returns>
    public static string Pick(BotExpeditionEvent what, string name, int level, string guild, Random random)
    {
        return Events.TryGetValue(what, out var lines) ? BotChatLines.Pick(lines, Slots(name, level, guild), random) : null;
    }

    /// <summary>
    /// The values a line can mention. A value that is missing is left out, lines that need it are then skipped.
    /// </summary>
    public static Dictionary<string, string> Slots(string name, int level, string guild)
    {
        var slots = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(name))
            slots["name"] = name;
        if (level > 0)
            slots["level"] = level.ToString();
        if (!string.IsNullOrWhiteSpace(guild))
            slots["guild"] = guild;
        return slots;
    }
}
