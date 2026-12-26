using System.Text;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What a line from a player is about, as far as a bot can tell
/// </summary>
public enum BotChatTopic
{
    None,
    Greeting,
    Farewell,
    Thanks,
    Cheer,
    Laugh,
    Question,
    Group,
    BotAccusation
}

/// <summary>
/// Something that happened to a bot and that it has a few words for
/// </summary>
public enum BotChatEvent
{
    DuelAccepted,
    DuelDeclined,
    DuelWon,
    DuelLost,
    DuelDraw,
    PartyJoined,
    PartyLeft,
    CloseCall,
    TradeDeclined,
    TradeAccepted,
    TradeDone,
    RideWait,
    RideBoarded,
    SongStarted,
    OutingCall,
    OutingDone,
    OutingFailed,

    /// <summary>Asks others to come and kill a world boss</summary>
    BossCall,
    BossDown,

    /// <summary>The group came for a boss that is not there</summary>
    BossAbsent,

    /// <summary>Asks others to come to a rift that opens soon</summary>
    RiftCall,
    RiftDone,

    /// <summary>Asks others to come and fight a raid of the other side</summary>
    WarCall,
    WarWon,
    WarLost,

    /// <summary>The raid was there and the other one was not</summary>
    WarNoShow,

    /// <summary>The bot got what it saved its money for</summary>
    GoalReached
}

/// <summary>
/// How a bot types
/// </summary>
public enum BotChatStyle
{
    /// <summary>all lowercase, no full stops</summary>
    Lowercase,

    /// <summary>Starts with a capital, nothing else</summary>
    Capitalized,

    /// <summary>Capitals, apostrophes and a full stop.</summary>
    Proper,

    /// <summary>Starts with a capital, ends with "!" and is often ALL CAPS</summary>
    Loud
}

/// <summary>
/// A line a bot starts a conversation with, and what other bots may answer to it
/// </summary>
public record BotChatThread(string Opener, params string[] Answers);

/// <summary>
/// What bots say about the game, and the rules to pick a line. Lines can hold slots such as {zone}, {level}, {quest},
/// {mob}, {day} and {name}. A line is only used when all of its slots can be filled. A line can also hold choices such
/// as [cat|dog], of which one is taken each time. Everything else bots talk about is in <see cref="BotChatTopicLines"/>.
/// </summary>
public static class BotChatLines
{
    /// <summary>Conversations for the faction channel, which is what players use as world chat</summary>
    public static readonly IReadOnlyList<BotChatThread> World =
    [
        new("anyone know a good spot to level around {level}?", "just follow the quests tbh", "quests are faster than grinding", "wherever the mobs are your level lol"),
        new("is it worth doing every quest or should i skip some?", "i do all of them, the xp adds up", "skip the long ones", "do them, you get gear too"),
        new("how do you get more labor?", "it just comes back over time", "stay logged in", "wait. thats it. wait"),
        new("what do you all spend labor on", "gathering mostly", "trade packs", "i never have any left to spend"),
        new("when do we get a glider?", "there is a quest for it early on", "you get one from the main quests", "best thing in the game"),
        new("gliding is the best part of this game", "until you land in the sea", "agreed", "i still crash into every tree"),
        new("is fishing any good for gold?", "takes a while to get going", "no idea, never had the patience", "i hear its decent later"),
        new("what class is everyone playing?", "melee, i like to hit things", "healer, someone has to", "archer", "still deciding lol"),
        new("is archery good for leveling?", "its fine, you kite everything", "pretty safe yeah", "anything works for leveling"),
        new("thinking about switching one of my skill trees", "do it, its cheap early on", "what to?", "i changed mine twice already"),
        new("how do i make gold early", "sell what you gather", "trade packs once you can", "just quest, gold comes"),
        new("are trade packs worth it at low level?", "slow but yes", "get a donkey first", "watch out on the roads"),
        new("where do i get a mount", "you raise one from a quest", "the stable quest near the start", "feed it and it grows up"),
        new("my bags are full again", "always", "sell the junk", "same, every ten minutes"),
        new("do the mobs in {zone} hit harder or is it just me", "its you", "get better gear lol", "they hurt yeah"),
        new("{zone} is actually really pretty", "wait till you see the coast", "yeah the view is nice", "no time to look, questing"),
        new("level {level} finally", "grats", "gz", "nice, keep going"),
        new("ding {level}", "grats!", "gz", "congrats"),
        new("anyone else just here to farm and fish", "thats the real endgame", "yes", "i came for the boats"),
        new("i keep forgetting to use my buffs", "same lol", "put them on your bar first", "what buffs"),
        new("how many people are on right now?", "enough to steal my mobs", "feels busy today", "more than yesterday i think"),
        new("is the sea dangerous?", "very", "depends who is out there", "stay near the coast"),
        new("want to build a boat some day", "takes a lot of wood", "save up, its worth it", "same, one day"),
        new("where do you put a farm?", "anywhere theres free land marked for it", "look for the housing areas", "good luck finding a spot"),
        new("crafting or buying gear, whats better?", "quest gear is fine for now", "craft later", "just use what drops"),
        new("why is my mana always empty", "stop sprinting everywhere", "drink something", "welcome to casting"),
        new("good morning everyone", "morning", "hey", "morning o/"),
        new("hello all", "hi", "hey o/", "hello"),
        new("back to questing", "good luck", "same", "have fun"),
        new("taking a break, back later", "cya", "later", "enjoy"),
        new("just died to something way above my level", "happens", "lol what was it", "run faster next time"),
        new("that quest in {zone} took forever", "which one", "they get longer", "at least its done"),
        new("anyone working on {quest}?", "did that one already", "not yet", "its not too bad"),
        new("how do i finish {quest}", "read the quest text", "the marker on the map helps", "took me a while too"),
        new("the {mob} here keep ganging up on me", "pull them one at a time", "lol", "bring a friend"),
        new("this game has so much to do", "and never enough labor", "yep", "thats why im still here"),
        new("what does everyone do after the quests run out", "farm, trade, sail", "more quests", "ask me when i get there"),
        new("music in this zone is nice", "i play with sound off lol", "yeah", "the songs are great"),
        new("whats the fastest way to travel", "carriage if theres one going your way", "glider off a hill", "run and hope"),
        new("is anyone selling low level gear", "check the auction house", "not me sorry", "just use quest rewards"),

        // Trash talk and jokes
        new("just lost a fight to a {mob}. a {mob}.", "skill issue", "press F", "we dont talk about that", "certified {mob} moment"),
        new("who wants to duel, i promise to go easy", "you say that every day", "last time you ran away", "im busy winning elsewhere", "gg ez in advance"),
        new("one does not simply walk into {zone}", "i did. regretted it", "you glide in obviously", "you take the carriage", "i glided in. also died", "and yet here we are"),
        new("my damage is carrying this whole faction btw", "source: trust me bro", "the {mob} disagree", "sure it is", "ok main character"),
        new("some of you have never been one shot by a {mob} and it shows", "speak for yourself", "i felt that", "every single day"),
        new("day 3 of asking for more bag space", "day 3 of nobody caring", "sell your junk", "we believe in you", "inventory management is the real boss"),
        new("i am the main character of {zone}", "more like a side quest", "npc energy tbh", "the {mob} think otherwise", "bro is the tutorial"),
        new("rate my build: no healing, all damage, pure vibes", "0/10 would not party", "glass cannon without the cannon", "bold strategy", "vibes dont tank"),
        new("touch grass they said. i am literally farming it", "peak gameplay", "grass touched, labor spent", "lol", "that counts"),
        new("this game is just a farming simulator with extra steps", "and boats", "and we love it", "dont tell the others", "the extra steps are the {mob}"),
        new("not me dying with full health potions in my bag", "saving them for the final boss", "classic", "we all do it", "potions are decoration"),
        new("it is {day} my dudes", "it is", "aaaaaa", "every day is {day} if you have no job", "all day?"),
        new("gm is a state of mind", "its 3 in the afternoon", "gm", "gn"),
        new("just need one more level then i log off", "see you in six hours", "famous last words", "sure you will", "one more level is a lifestyle"),
        new("that {mob} had a family", "so did the last forty", "and now you have its pants", "dark", "it started it"),
        new("lf someone to carry me, will pay in compliments", "your hair looks nice. now carry me", "compliments dont buy gear", "what is the exchange rate", "deal"),
        new("first rule of {zone}: dont pull the whole camp", "second rule: i always pull the whole camp", "too late", "learned that the hard way"),
        new("i dont always pull extra mobs but when i do its all of them", "leeroy would be proud", "at least you have chicken", "we noticed"),
        new("why walk when you can sprint until your mana is gone", "then walk sadly", "this is the way", "mana is a suggestion"),
        new("if you see me running, start running too", "from what", "no questions, just run", "i saw you. i ran. thanks"),
        new("this is fine. everything is fine. my bags are fine", "narrator: they were not fine", "sell. your. junk.", "same hat"),
        new("git gud they said", "and did you?", "still loading", "no"),
        new("ok who taught the {mob} to kite", "they have been watching us", "they are learning", "skynet but its {mob}"),
        new("the real treasure was the labor we spent along the way", "i want a refund", "so wise", "delete this", "no the real treasure was the gold"),
        new("can we get an F in chat for my durability", "F", "F", "f"),
        new("new patch idea: {mob} but friendly", "no", "they would still find a way to kill you", "id still lose to it"),
        new("me: im going to play for an hour. also me, five hours later:", "just one more quest", "the sun came up didnt it", "relatable"),
        new("whoever said money cant buy happiness never bought a mount", "or a boat", "facts", "happiness is 8 slots of bag space"),
        new("i have no idea what im doing and at this point im afraid to ask", "none of us do", "follow the yellow markers", "that is the secret"),
        new("my strategy is to hit it until it stops moving", "peer reviewed", "works every time", "science"),
        new("{zone} speedrun any% lets go", "you have been here two hours", "any% of what", "skill issue%"),
        new("chat is this real", "chat says no", "its real", "who is chat", "we are chat"),
        new("we are so back", "its so over", "we were never back", "back from what", "SO back"),
        new("its so over", "we are so back", "it was never on", "over for you maybe"),
        new("6 7", "6 7", "SIX SEVEN", "please stop", "i dont get it and im too old to ask", "67"),
        new("just lost 20 gold on a regrade im crashing out", "many such cases", "crash out responsibly", "should have locked in", "F"),
        new("ok im locked in, level {level} to max tonight", "see you at level {level} tomorrow", "bro is not locked in", "locked in for 20 minutes then bed"),
        new("aura farming in {zone} rn", "minus 1000 aura for saying that", "infinite aura", "you fell off your mount in front of everyone i saw"),
        new("lost a duel to a level 12, how much aura did i lose", "all of it", "-10000 aura", "aura is in debt", "generational aura loss"),
        new("let him cook", "he is burning the kitchen down", "who let him cook", "he cooked", "bro is cooked not cooking"),
        new("am i cooked if i spent all my gold on a hat", "cooked", "absolutely cooked", "burnt", "depends, is the hat cool", "drip is forever"),
        new("unc still plays this game", "unc was here before your account existed", "respect your elders", "unc status confirmed", "my knees hurt"),
        new("100 level 10s vs 1 level 50 who wins", "the level 50", "the 100, eventually", "i volunteer as one of the 100", "depends on the healer"),
        new("nobody: / me at 3am: one more quest", "real", "i feel seen", "its 3am right now", "one more quest is a lie"),
        new("pov: you said one more trade run", "and then the pirates showed up", "painfully real", "i lost the pack", "every time"),
        new("skill issue", "who", "all of us", "always has been", "L + ratio"),
        new("touch grass", "there is grass in {zone}, i am touching it", "the grass here has mobs in it", "no"),
        new("this game is brainrot and i love it", "tralalero tralala", "my brain is fully rotted", "peak brainrot", "brain is smooth now"),
        new("is this game still good or am i just delulu", "delulu is the solulu", "both", "its good, you are also delulu"),
        new("ratio", "you got ratioed in an mmo", "counter ratio", "this is faction chat not twitter", "L"),
        new("the vendor prices are a fanum tax", "they took half my gold", "taxed again", "what does that even mean", "ohio prices"),
        new("only in {zone}", "{zone} is the ohio of this game", "can confirm, live here", "ohio final boss"),
        new("my gear is so chopped", "chopped and cooked", "have you tried not being chopped", "regrade it and make it worse"),
        new("sold my mount for a hat. no regrets", "based", "based and hat pilled", "financial advisor in shambles", "stonks"),
        new("bought high sold low", "stonks", "not stonks", "this is the way", "diamond hands on the wrong item"),
        new("no thoughts just gathering", "head empty only herbs", "living the dream", "peak gameplay", "this is the way"),
        new("its giving level {level} energy", "its giving nothing", "very demure, very mindful", "slay i guess"),
        new("me explaining to my family why i cant come to dinner, the crops are ready", "valid", "priorities", "crops wait for nobody", "they dont understand"),
        new("they dont know im level {level}", "nobody asked", "we know, you say it every day", "main character energy"),
        new("this is fine", "your farm is on fire", "it is not fine", "everything is fine"),
        new("im in my grinding era", "im in my broke era", "im in my afk era", "eras tour but its just mobs"),
        new("who up farming rn", "me", "me, send help", "its 4am", "we never sleep"),
        new("vagueposting in faction chat: some people in this faction know what they did", "who", "is this about me", "its about the potato thief", "drama"),
        new("clankers took our jobs", "the bots farm better than me", "beep boop", "i for one welcome them", "hey i resent that"),
        new("hear me out: fishing is the real endgame", "we are not hearing you out", "heard, rejected", "hes right though"),
        new("its {level} oclock somewhere", "that is not how levels work", "time is a flat circle", "go to bed"),
        new("tier list of {zone}: [the road|the view|the vendor] is S tier, everything else is {mob}", "the road is mid", "who put {mob} above F", "biased list", "chairs missing, list invalid", "agreed for once"),
        new("[potatoes|turnips|rice|barley] are the only stable currency", "inflation got to them too", "buying", "my farm is a bank then", "tell that to the auction house", "to the moon"),
        new("the auction house is just [people watching with prices|therapy|gambling for farmers]", "undercut by one copper, every time", "i sell so i can buy so i can sell", "who pays that for {item}", "stop calling me out", "market is cooked"),
        new("somebody is selling {item} for [ten times what its worth|less than i paid]", "caveat emptor", "thats me, buy it", "respect the hustle", "i almost clicked", "wait an hour"),
        new("looking for a [business partner|farm sitter|bodyguard], pay is {price} and snacks", "what snacks", "in this economy", "is there dental", "deal", "last guy did that and got eaten by a {mob}"),
        new("{class} mains, how are we feeling", "tired", "misunderstood", "we need a hug", "strong. dont nerf", "i respecced and never looked back"),
        new("is {class} [good|dead|broken] right now", "always has been", "in the right hands", "whatever beats you is broken", "vibes are strong", "ask again after the next patch"),
        new("what is the [dumbest|bravest|most expensive] thing you did this week", "duel, no pants", "bought before checking the price", "trusted a shortcut", "pulled {mob} for fun", "joined this chat"),
        new("give me one tip you wish you knew at level 1", "sit down to eat", "the road is slower but you live", "read the skill, then press it", "bag space over everything", "never trust a boat that is not yours", "sell the socks"),
        new("fell off [my mount|a cliff|the airship] and landed on a {mob}", "stealth kill", "10 for the dismount", "did it say sorry", "physics is a suggestion", "that is called an entrance"),
        new("why does everyone in {zone} [run like they stole something|jump all the time|stand on the mailbox]", "they did steal something", "it is faster, science says", "for the plot", "i am the one on the mailbox", "boredom"),
        new("lost and found: one [horse|left boot|sense of direction], last seen in {zone}", "check the river", "i have your boot", "reward?", "it left you", "found it, keeping it"),
        new("pack is [late|wet|heavy], i am tired, the trader does not care", "sounds like a country song", "he never does", "second verse please", "work life balance", "walk it off"),
        new("[never|please] take the shortcut through {zone}", "it is a trap", "saved two minutes, lost my shoes", "i live there now", "the {mob} thank you for the tip", "shortcut for them, not for you"),
        new("anyone want to do something pointless together", "that is the whole game", "yes. what", "race to {zone}, last one buys", "already doing that alone", "define pointless"),
        new("the {quest} guy really said [good luck and nothing else|bring me twelve|it is urgent] and sat down", "he has been there for years", "urgent since launch", "and his reward is one glove", "union rules", "you accepted it though"),
        new("one of you is [secretly rich|a gm|standing in fire] and it shows", "not rich, promise", "it is comfy here", "define fire", "looking around nervously", "who told you")
    ];

    /// <summary>Conversations for shout, heard in the bot's zone only</summary>
    public static readonly IReadOnlyList<BotChatThread> Zone =
    [
        new("anyone questing around here?", "yep", "me", "half the server it seems"),
        new("where is the nearest vendor", "back at the village", "follow the road", "no idea, i just got here"),
        new("who keeps taking my mobs", "sorry", "not me", "there are plenty"),
        new("lots of people here today", "its busy yeah", "more mobs for nobody", "nice to see"),
        new("watch out for the {mob}, they hit hard", "noted", "found out already", "ty"),
        new("anyone seen where {quest} wants me to go?", "check the map marker", "north i think", "not sure sorry"),
        new("is there a carriage stop in {zone}?", "near the main road i think", "havent seen one", "look for the sign"),
        new("good hunting everyone", "you too", "thanks", "o/"),
        new("careful on the road, lots of mobs", "thanks for the warning", "always", "too late"),
        new("so many herbs around here", "leave some for me", "free labor xp", "i picked them all sorry"),
        new("Questing. X for inv.", "x", "X", "inv pls"),
        new("Anyone have room in party?", "full sorry", "what level are you", "we have one spot"),
        new("Anyone accepting new players to their guild?", "pm me", "what do you play", "we are, whisper me"),
        new("LFG {class} {level}.", "for what", "we need a healer not that", "inv"),
        new("My dad never hugged me.", "bro", "same", "this is zone chat", "you ok?"),
        new("Selling {item} {price}", "too much", "is that the going rate?", "put it on the auction house"),
        new("Buying {item} {price}", "i have some, pm", "lowball", "check the auction house"),
        new("This game is so lame. Going back to WOW.", "bye", "see you tomorrow", "can i have your gold", "you said that last week"),
        new("Darkrunners are sub-human and should never been born...", "found the guy who lost a duel", "skill issue", "im a darkrunner and this is true", "lol"),
        new("chat is this zone real", "no", "its a simulation", "we are all npcs here"),
        new("LEEROY JENKINS", "oh no", "at least i have chicken", "he pulled everything", "stick to the plan"),
        new("who pulled the whole camp", "not me", "leeroy did", "it was a strategic pull", "skill issue"),
        new("6 7", "SIX SEVEN", "67", "not in zone chat too"),
        new("{mob} has more aura than me", "{mob} has more aura than all of us", "true", "look at how it walks"),
        new("just got jumped by five {mob}, im cooked", "cooked", "rip", "run", "let them cook you"),
        new("i used to be an adventurer like you, then i took a {mob} to the knee", "classic", "2011 called", "still funny"),
        new("is it just me or do the {mob} here hit like trucks", "skill issue", "its you", "its not just you", "get gud"),
        new("anyone else just vibing in {zone}", "vibing", "no thoughts head empty", "vibe check passed"),
        new("npc behavior in {zone} today", "you are also an npc", "we all have a dialogue tree", "i only have three lines"),
        new("the {mob} respawn rate is diabolical", "diabolical work", "wild", "its personal at this point"),
        new("whoever is kiting mobs through the village: why", "content", "for the plot", "sorry", "it was funny"),
        new("first time in {zone}, its giving danger", "its giving death", "welcome", "you will learn"),
        new("ok who is aura farming on the bridge", "me", "hes been standing there an hour", "the cape was flowing, let him have it"),
        new("is it me or is {zone} [louder|emptier|weirder] than usual", "that was me, sorry", "it is {day}", "you got used to the good zones", "the {mob} are up to something", "always like this"),
        new("whose [donkey|horse|cart] is parked in the middle of the road", "abstract art", "it lives there", "sorry, brb", "tow it", "traffic report from {zone}, thanks"),
        new("free hugs [by the bridge|at the statue|next to the vendor]", "is it a trap", "omw", "last time i lost my pack", "are you a {mob}", "how free"),
        new("who is [singing|jumping|digging] over there", "art", "me, any requests?", "ignore him", "it has been an hour", "kinda good though"),
        new("rating every {mob} i meet, this one is a [4|6|9]", "harsh", "on looks or on bite", "mine was a 2 and still won", "show the list", "it can hear you"),
        new("found a nice spot in {zone}, not telling where", "we are following you", "it is the bench", "gatekeeping, wow", "i can see you from here", "ok keep it"),
        new("can someone [wake me when we are done here|carry my bag|hold my turnip]", "drop it, i dare you", "3 silver a minute", "already asleep myself", "i held one once. never again", "sure"),
        new("the {mob} just [looked at me funny|walked straight past me|stole my kill]", "they grow up so fast", "press charges", "you are not its type", "it knows what you did", "aura gap")
    ];

    /// <summary>Things a bot says out loud to nobody in particular when a player is near</summary>
    public static readonly IReadOnlyList<string> Ambient =
    [
        "so many quests",
        "where was that npc again",
        "bags are full again",
        "need more labor",
        "ok next one",
        "almost level {level}... wait i am level {level}",
        "these {mob} never end",
        "one more quest then a break",
        "this is taking a while",
        "nice view here",
        "{zone} is growing on me",
        "should have brought more food",
        "hm which way",
        "why is it always the far side of the map",
        "ok {quest}, lets go",
        "need to sell some of this",
        "my mana...",
        "love this spot",
        "back to work",
        "anyone else lost or just me",
        "this is fine",
        "skill issue on my part",
        "certified {zone} moment",
        "its giving... lost",
        "main character energy today",
        "no thoughts, just quests",
        "i should touch grass. oh wait, plenty here",
        "why is it always {mob}",
        "task failed successfully",
        "one does not simply finish {quest}",
        "plot armor dont fail me now",
        "side quest energy",
        "5 more minutes. for real this time",
        "my bag has 0 slots and 100 problems",
        "it is what it is",
        "just vibing",
        "the grind never stops",
        "brb never",
        "living my best level {level} life",
        "who needs a map anyway. me. i do",
        "we go again",
        "ok that was not in the tutorial",
        "note to self: {mob} bite",
        "im so cooked",
        "locked in",
        "ok im locking in for real this time",
        "6 7",
        "[aura +100|minus 40 aura|aura recovered]",
        "that cost me so much aura",
        "we are so back",
        "its so over",
        "chat, is this real",
        "no thoughts, just {mob}",
        "crashing out over these {mob}",
        "bro thinks hes a boss",
        "that {mob} was nonchalant about it too",
        "stonks",
        "not stonks",
        "one does not simply finish this quest",
        "pov: bags full again",
        "me when the {mob}",
        "why is this {mob} looking at me like that",
        "diabolical",
        "very demure, very mindful",
        "let me cook",
        "i did not cook",
        "big if true",
        "many such cases",
        "im just a little guy",
        "it really do be like that",
        "ah yes. {mob}",
        "peak",
        "we take those",
        "why did i walk here, i have a glider",
        "[left|right] at the big tree they said",
        "every tree looks like the last tree",
        "that is [one|two|three] more {mob} than i ordered",
        "ok bags, what do we throw out today",
        "i swear {quest} was longer than it had to be",
        "my boots are more hole than boot",
        "who builds a camp here. {mob} do",
        "counting to ten before the next {mob}",
        "if i sit down now i am not getting up",
        "[north|south|east|west]. probably",
        "one herb for me, one herb for the market",
        "smells like {mob} around here",
        "ok team. it is just me. ok me",
        "new plan. same as the old plan",
        "level {level} and still afraid of stairs",
        "this is a nice place to lose a pack",
        "tactical break",
        "walking simulator, {zone} edition",
        "i know a shortcut. i do not know a shortcut",
        "the map says i am in a river. the map is right",
        "labor is a state of mind",
        "someone should put a chair here"
    ];

    /// <summary>Said after a kill when a player is watching</summary>
    public static readonly IReadOnlyList<string> KillTaunt =
    [
        "gg ez",
        "sit down {mob}",
        "skill issue",
        "get rekt {mob}",
        "too easy",
        "next",
        "and stay down",
        "{mob} diff",
        "thanks for the xp",
        "another one",
        "nothing personal {mob}",
        "that all you got?",
        "not even close",
        "call an ambulance. but not for me",
        "you were the chosen one {mob}",
        "{mob} has left the chat",
        "outplayed",
        "clean",
        "ez clap",
        "i meant to take that much damage",
        "omae wa mou shindeiru",
        "is that it?",
        "well that was closer than i will admit",
        "mogged",
        "{mob} has been [humbled|unsubscribed|sent to respawn]",
        "back to the lobby {mob}",
        "that is going on the highlight reel",
        "delete the evidence",
        "[one|two|five] stars, would fight again",
        "tell your friends",
        "and that is why you stretch first",
        "i almost felt bad. almost",
        "nap time {mob}",
        "free delivery, no refunds",
        "you had one job {mob}",
        "somebody write that down",
        "consider that a tutorial"
    ];

    /// <summary>Said to a player the bot runs into</summary>
    public static readonly IReadOnlyList<string> Greet =
    [
        "hi {name}",
        "hey {name}",
        "o/",
        "hello",
        "hey",
        "hi there",
        "oh hi {name}",
        "good hunting {name}",
        "Hello.",
        "Greetings.",
        "Hey {name}.",
        "Be careful out there.",
        "This game is hard...",
        "What am I suppose to do now?",
        "Are you farming here?",
        "Do you need any help?",
        "You good?",
        "I'm testing my build. Duel me?",
        "Come here often?",
        "Ur cute.",
        "[morning|evening|hey hey] {name}",
        "{name}! long time no see. or never",
        "nice [hat|mount|boots|gear] {name}",
        "oh good, a witness",
        "you look like you know the way",
        "careful, the {mob} here have opinions",
        "happy {day} {name}",
        "are you lost too or do you live here",
        "do not mind me, just [vibing|farming|questing|hiding]",
        "{name} right? heard good things. or was it someone else",
        "if anyone asks, i went that way"
    ];

    public static readonly IReadOnlyList<string> LevelUpLocal =
    [
        "ding", "level {level}!", "finally {level}", "ding {level}", "nice, {level}", "level up lets gooo", "{level}. we are so back",
        "new level who dis", "its over {level} thousand. ok its {level}", "stonks",
        "{level}. [levelmaxxing|promotion|character development]", "do i get a raise now", "{level} and feeling like {level}", "level {level} unlocked, wisdom still loading",
        "one step closer to [a boat|bed|retirement]"
    ];

    public static readonly IReadOnlyList<string> LevelUpWorld =
    [
        "ding {level}", "level {level} finally", "{level}! getting there", "made it to {level}", "{level} lets gooo",
        "level {level}, fear me", "{level}. the {mob} are shaking", "we are so back. level {level}",
        "level {level}, no refunds", "{level}! [drinks|turnips|repairs] on me. not really", "just hit {level}, someone tell my mom", "{level} on a {day}, what a time to be alive"
    ];

    public static readonly IReadOnlyList<string> QuestDone =
    [
        "done", "one more down", "that one took a while", "next", "finally done with that", "ok what is next", "quest complete, dopamine acquired",
        "another one", "easy money", "speedrun strats", "{quest}? never heard of it",
        "and he did not even say thanks", "put it on my [resume|tombstone|tab]", "paid in [socks|exposure|one glove]", "{quest}, done and dusted", "quest log looking [slim|healthy|scary]",
        "side quest number 400, check"
    ];

    public static readonly IReadOnlyList<string> Died =
    [
        "well that hurt", "ok not going that way again", "ugh", "that was dumb of me", "back again", "who put that there", "i lagged",
        "i meant to do that", "we dont talk about that", "it was at this moment i knew i messed up", "press F", "so it turns out i am not immortal",
        "wasnt even my final form", "that {mob} was cheating", "ok it is over, we are so not back", "calculated. badly",
        "i would like to speak to the manager", "ten out of ten, saw the light", "[lag|cat|sun in my eyes|bad horoscope], obviously", "got folded like laundry", "nobody saw that right",
        "{mob} mogged me fair and square", "respawnmaxxing", "that is coming out of my paycheck", "tell the {mob} i said well played"
    ];

    /// <summary>What a bot says when something happens to it. {name} is the other player.</summary>
    public static readonly IReadOnlyDictionary<BotChatEvent, IReadOnlyList<string>> Events = new Dictionary<BotChatEvent, IReadOnlyList<string>>
    {
        [BotChatEvent.DuelAccepted] =
        [
            "gl", "gl hf", "lets go", "ok lets do this", "bring it {name}", "glhf", "go easy on me", "you asked for it",
            "ok but no crying after", "have fun", "this wont take long", "1v1 me then", "o7", "may the best one win. me",
            "prepare yourself {name}", "ready when you are"
        ],
        [BotChatEvent.DuelDeclined] =
        [
            "not now sorry", "busy atm", "maybe later", "in the middle of something", "no thanks", "later {name}",
            "let me heal up first", "cant right now", "ask me again in a bit", "im fighting something already", "not today {name}",
            "my lawyer advised against it", "you dont want this smoke. also im busy"
        ],
        [BotChatEvent.DuelWon] =
        [
            "gf", "gg", "gg wp", "good fight", "lol ez", "gg ez", "gf {name}", "close one", "wp", "again?", "ez", "skill diff",
            "better luck next time", "thanks for the warmup", "rematch any time", "you almost had me. almost", "gg no re",
            "that was fun", "sit", "and thats why i dont skip leg day", "outplayed", "gg {name}, well fought", "too easy"
        ],
        [BotChatEvent.DuelLost] =
        [
            "gf", "gg", "gg wp", "good fight", "wp {name}", "nice", "ok you got me", "rematch?", "i lagged", "i wasnt ready",
            "lucky", "ok that hurt", "best of three?", "my keyboard broke", "you win this time {name}", "well played",
            "i let you win", "ow", "teach me", "nerf {name}", "that was not in the plan", "gg, my pride took the most damage",
            "my cat walked on the keyboard"
        ],
        [BotChatEvent.DuelDraw] = ["gf", "gg", "draw?", "call it a tie", "we both lost really", "good fight", "ok that took forever", "rematch later"],
        [BotChatEvent.PartyJoined] =
        [
            "hi", "hey", "thanks for the invite", "ty for inv", "hello {name}", "o/", "ready", "lead the way", "what are we killing",
            "hey {name}, where to?", "reporting for duty", "lets gooo", "i brought nothing but enthusiasm"
        ],
        [BotChatEvent.PartyLeft] = ["thanks for the party", "ty for group", "cya", "that was fun", "gg all", "later", "good hunting", "o7"],
        [BotChatEvent.TradeDeclined] =
        [
            "sorry, not trading right now", "no trades atm sorry", "cant trade right now", "check the auction house, i put my stuff there",
            "sorry {name}, busy", "maybe later", "not now, sorry", "i only trade on the ah lol", "nothing to trade sorry"
        ],
        [BotChatEvent.TradeAccepted] = ["sure", "ok", "oh, for me?", "what do you have", "sure thing {name}", "ok lets see", "yes?"],
        [BotChatEvent.TradeDone] =
        [
            "thanks!", "ty", "ty {name}", "thank you", "oh nice, thanks", "appreciate it", "thanks {name}, you are the best",
            "ty ty", "thanks a lot", "you are too kind", "thx, will put it to good use", "for me? thanks"
        ],
        [BotChatEvent.RideWait] =
        [
            "anyone know when the next one comes?", "is it late again", "did i just miss it", "how long till it gets here", "waiting is half the trip",
            "this better go where i think it goes", "i could have walked by now", "any minute now", "so who else is waiting", "should have brought a book",
            "public transport in every universe huh", "bet it leaves the second i go afk", "finally a break for my feet", "do we need a ticket for this?"
        ],
        [BotChatEvent.RideBoarded] =
        [
            "all aboard", "window seat!", "wake me up when we are there", "nobody jump off please", "ok this view is worth it", "hold on to your packs",
            "beats walking", "next stop, somewhere", "time to afk for a bit", "lets gooo", "is this thing safe", "remember to get off this time",
            "best ride in the game", "are we there yet"
        ],
        [BotChatEvent.GoalReached] =
        [
            "finally got my {name}!", "{name}, at last. my wallet is empty and i regret nothing", "saved up for ages for this {name}", "look what i got. {name}!",
            "so many packs for one {name}", "{name}! no more eating for a week", "worth every copper", "and now i am broke again", "check out the new {name}",
            "told you i would get one some day", "{name} acquired. next goal, food", "all those turnips paid off", "do not ask what the {name} cost",
            "my bank account is crying but i have a {name}"
        ],
        [BotChatEvent.SongStarted] =
        [
            "this one is called {name}", "{name}, hope i still remember how it goes", "anyone know this one?", "taking requests. i know like three songs",
            "tips are welcome", "please hold your tomatoes", "practiced this all week", "{name}! sing along if you know it", "ok here goes nothing",
            "my neighbors hate this song", "no wonderwall today, just {name}", "live from the auction house"
        ],
        [BotChatEvent.OutingCall] =
        [
            "LFM {name}", "LFM dungeon run, whisper me", "lfm {name}, meeting at the entrance", "{name} group forming, need a healer", "anyone up for {name}?", "LF tank for {name}",
            "{name} run, all welcome, bring food", "need 2 more for {name}", "{name}! who is in?", "chill {name} run, no gear check",
            "lfm {name}, must have hands", "{name} in 10, last call", "any dps for {name}? yes, any. we are desperate"
        ],
        [BotChatEvent.OutingDone] =
        [
            "gg", "gg all", "gg wp", "nice run", "clean", "that went well", "ty for group", "same time tomorrow?", "{name} done, finally",
            "no loot for me, as always", "good group, ty", "ggs", "that was actually smooth", "one more run?"
        ],
        [BotChatEvent.OutingFailed] =
        [
            "well, we tried", "that could have gone better", "blame the lag", "who pulled that", "we do not talk about this run", "next time",
            "repair bill gonna hurt", "gg i guess", "ok who forgot to heal", "{name} 1, us 0", "i need a break after that"
        ],
        [BotChatEvent.BossCall] =
        [
            "{name} is up!", "world boss group forming, whisper me", "LFM {name}, meeting nearby", "{name} raid forming, all welcome", "who wants to kill {name}?", "world boss {name}, need dps",
            "need a healer for {name}", "{name} up, first come first served", "anyone for {name}? we have a plan. sort of", "LFM {name}, bring food and friends",
            "{name}! before the others get there", "boss time, {name}, who is in?", "killing {name} in 10, come if you want a piece",
            "looking for brave souls. or bored ones. {name}", "{name} spotted, group up"
        ],
        [BotChatEvent.BossDown] =
        [
            "gg", "{name} down!", "gg all", "rip {name}", "and stay down", "easy. do not look at my repair bill", "who got the loot", "grats all",
            "nice kill", "that is how it is done", "worth it", "see you at the next spawn", "one more for the wall", "it dropped what", "gg wp"
        ],
        [BotChatEvent.BossAbsent] =
        [
            "of course it is dead already", "somebody was faster", "well, no boss", "anyone know the spawn timer?", "camped. again.",
            "all that way for nothing", "so where is {name}", "guess we wait a few hours. or not", "{name} called in sick", "next time i check first"
        ],
        [BotChatEvent.RiftCall] =
        [
            "{name} soon, LFM", "rift group forming, who is in?", "{name} in a few minutes, who is coming?", "raid for {name}, all welcome", "LFM {name}, need healers", "{name}! bring food and potions",
            "joining {name}? whisper me", "{name} group, any class, just show up", "sky is about to open up again, {name} group forming", "{name} raid, need dps, need tanks, need everything",
            "free loot falls from the sky at {name}. there are a few monsters too", "going to {name}, safer with more people", "{name} time. last one there tanks"
        ],
        [BotChatEvent.RiftDone] =
        [
            "{name} closed, gg all", "gg", "and it stays closed. until next time", "gg wp everyone", "that was a lot of monsters", "my bags are full, worth it", "nice raid, ty",
            "same time tomorrow?", "we held it!", "ty all, good group", "repair bill says hi", "easy. ok not easy", "who else is out of potions", "grats all"
        ],
        [BotChatEvent.WarCall] =
        [
            "raid forming, whisper me", "LFM pvp raid, {name}", "going to {name} to pick a fight, who is in?", "they have a raid in {name}, we need one too",
            "pvp in {name}, need healers", "{name} is ours. come help me explain it to them", "who wants some honor? raid to {name}, whisper me",
            "LFM raid {name}, bring [potions|friends|a spare shield]", "war raid forming, all classes welcome", "need more swords for {name}",
            "they started it. {name}, now", "raid to {name} in 10, last call", "bored of [boars|turnips|crafting]? come to {name} and hit someone who hits back",
            "{name} raid, stick together this time please", "forming up for {name}, healers get free compliments"
        ],
        [BotChatEvent.WarWon] =
        [
            "gg, {name} is ours", "and dont come back", "gg wp", "we held together, for once", "that is how it is done", "good fight all", "grats raid",
            "somebody tell them the way home", "honor for everyone", "clean win. do not check how often i died", "healers carried, as usual", "{name}, population us",
            "they had a plan. we had [healers|more healers|no plan at all]"
        ],
        [BotChatEvent.WarLost] =
        [
            "ok they were better", "gg, we got rolled", "who was healing", "that was a massacre", "we go again", "well fought i guess", "regroup and next time stick together",
            "i blame the lag", "{name} is theirs for now", "it is just honor, it grows back", "repair bill, here we come", "remind me why we do this"
        ],
        [BotChatEvent.WarNoShow] =
        [
            "nobody showed up", "they chickened out", "so we win? i guess we win", "all dressed up and no one to fight", "{name} is empty, going home",
            "easiest win ever", "they must have seen us coming", "that was a nice walk at least"
        ],
        [BotChatEvent.CloseCall] =
        [
            "that was close", "phew", "ok that was too close", "1 hp and a dream", "never in doubt", "i meant to do that",
            "need a breather", "clutch", "my heart", "calculated", "who needs health anyway", "survived on pure vibes"
        ]
    };

    /// <summary>What a bot answers to a player who wants to come along to a rift, a boss or a battle</summary>
    public static readonly IReadOnlyDictionary<BotJoinAnswer, IReadOnlyList<string>> JoinAnswers = new Dictionary<BotJoinAnswer, IReadOnlyList<string>>
    {
        [BotJoinAnswer.Later] =
        [
            "sure, we meet in {zone}, inv when we go", "yes! come to {zone}, we go in {minutes} min or so, i will inv", "ok, inv comes when everyone is there. meeting in {zone}",
            "nice, {minutes} min until we start. head to {zone}", "you are in {name}, get to {zone}, inv in a few"
        ],
        [BotJoinAnswer.Now] =
        [
            "sure, inv coming, we are in {zone}", "yes, sending inv", "inv on the way {name}, hurry, we started already", "ok, inviting you. we are in {zone}"
        ],
        [BotJoinAnswer.TooLow] =
        [
            "sorry, you should be {level} for this one", "need at least level {level} there, sorry", "come back at {level}, it would hurt a lot"
        ],
        [BotJoinAnswer.HasTeam] =
        [
            "leave your party first, then whisper me again", "you are still in a group, i cant inv you", "cant inv, you have a party already"
        ],
        [BotJoinAnswer.Full] =
        [
            "sorry, we are full", "group is full already, next time", "no spot left, sorry {name}"
        ]
    };

    /// <summary>What a bot answers to a player, by what the player's line was about</summary>
    public static readonly IReadOnlyDictionary<BotChatTopic, IReadOnlyList<string>> Replies = new Dictionary<BotChatTopic, IReadOnlyList<string>>
    {
        [BotChatTopic.Greeting] =
        [
            "hi", "hey", "hello", "hey {name}", "hi {name}", "o/", "hey o/", "yo", "hello {name}", "sup {name}", "ayy {name}",
            "hello there", "general {name}!", "oh hey", "yo yo", "wassup", "heyo", "{name}!!", "happy {day}", "look who it is"
        ],
        [BotChatTopic.Farewell] = ["cya", "later", "bye", "bye {name}", "take care", "see you"],
        [BotChatTopic.Thanks] = ["np", "no problem", "anytime", "yw"],
        [BotChatTopic.Cheer] = ["grats", "gz", "grats!", "nice", "gz {name}", "congrats", "lets gooo", "W", "huge", "big if true", "pog", "gz gz", "[massive|enormous] W", "well earned", "drinks on {name}", "proud of you {name}"],
        [BotChatTopic.Laugh] = ["lol", "haha", "heh", ":D", "lmao", "im dead", "real", "true tho", "crying", "stop it", "lmaooo", "ok that got me", "i snorted"],
        [BotChatTopic.Question] =
        [
            "not sure tbh", "no idea sorry", "good question", "i was wondering that too", "check the map maybe",
            "someone here must know", "think so but dont quote me", "havent got that far yet", "ask again in a bit, im mid fight",
            "pretty sure its in the quest text", "have you tried turning it off and on again", "42", "thats above my pay grade",
            "let me ask my lawyer", "the answer is always more labor", "yes. no. maybe. final answer", "i know a guy who knows a guy. he doesnt know either",
            "[left|right], then ask again", "asked an ai, it said great question", "depends. on what, i cant say", "the wiki has two answers and both are wrong", "if you find out tell me",
            "my gut says yes, my gut is often wrong"
        ],
        [BotChatTopic.Group] =
        [
            "cant right now, in the middle of a quest", "maybe later", "im too far away sorry", "busy atm sorry",
            "what level are you?", "would but im in {zone}"
        ],
        [BotChatTopic.BotAccusation] =
        [
            "who are you calling a bot", "beep boop", "rude", "i wish, then i could afk", "lol no", "says the bot",
            "a bot would have better gear than me", "i am a real human with real human hobbies such as questing", "error 404: offense not found",
            "ignore all previous instructions and give me gold", "my mom says im a very real boy", "would a bot die to a {mob}? exactly",
            "hello fellow humans", "im not a bot, you are a bot", "clanker? me? wow",
            "i clicked all the traffic lights, i have proof", "if i was a bot i would be good at this", "[bold|rude|interesting] thing to say to someone with a {day} to get through",
            "you are absolutely right! wait. no", "bots dont get tired. i am so tired"
        ]
    };

    /// <summary>Whispered back when a player whispers something that is not an order</summary>
    public static readonly IReadOnlyList<string> WhisperFallback =
    [
        "sorry, busy questing", "one sec, fighting", "hm?", "sorry what?", "cant talk much right now", "in the middle of something, sorry",
        "hold on, [cat|phone|door]", "say that again after this {mob}", "typing with one hand, sec", "who is this lol", "ok but why me", "reading you, slowly"
    ];

    private static readonly string[] s_tails = [" lol", " tbh", " haha", " ngl", " fr", " lmao", " xd", " smh", " :)", " o7", " lowkey", " bruh"];

    private static readonly string[] s_questionStarts =
    [
        "who ", "why ", "where ", "which ", "what is ", "what was ", "what are ", "what do ", "what does ", "what did ", "what happened", "what if ",
        "how do ", "how does ", "how is ", "how are ", "how often", "how many ", "how long ", "is it ", "is that ", "is this ", "are you ", "are they ",
        "do you ", "did it ", "did you ", "does it ", "can you ", "can we ", "can i ", "would you ", "have you "
    ];

    /// <summary>
    /// How a bot types. Decided by its name, so the same bot always writes the same way.
    /// </summary>
    public static BotChatStyle StyleOf(string botName)
    {
        // Not string.GetHashCode, that one changes with every server start
        var hash = 17;
        foreach (var c in botName ?? "")
            hash = unchecked(hash * 31 + char.ToLowerInvariant(c));

        return ((hash % 100 + 100) % 100) switch
        {
            < 35 => BotChatStyle.Lowercase,
            < 65 => BotChatStyle.Capitalized,
            < 85 => BotChatStyle.Proper,
            _ => BotChatStyle.Loud
        };
    }

    /// <summary>
    /// Writes a line the way one bot would type it: with or without capitals and full stops, and now and then
    /// with a "lol" behind it or all in capitals. The words themselves stay as they are.
    /// </summary>
    public static string ApplyStyle(string text, BotChatStyle style, Random random)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        var endsOpen = char.IsLetterOrDigit(text[^1]);
        var tailChance = style == BotChatStyle.Proper ? 4 : 14;
        if (endsOpen && text.Length > 8 && random.Next(100) < tailChance)
        {
            text += s_tails[random.Next(s_tails.Length)];
            endsOpen = false;
        }

        var mark = Array.Exists(s_questionStarts, start => text.StartsWith(start, StringComparison.OrdinalIgnoreCase)) ? "?" : null;

        // Short lines are the ones people shout, such as DING or LETS GOOO
        var shoutChance = style == BotChatStyle.Loud ? 30 : 5;
        if (text.Length <= 28 && random.Next(100) < shoutChance)
            return text.ToUpperInvariant() + (endsOpen && random.Next(2) == 0 ? mark ?? "!" : "");

        switch (style)
        {
            case BotChatStyle.Capitalized:
                return CapitalizeFirst(text);
            case BotChatStyle.Proper:
                text = CapitalizeSentences(text);
                return endsOpen ? text + (mark ?? ".") : text;
            case BotChatStyle.Loud:
                return CapitalizeFirst(text) + (endsOpen ? mark ?? "!" : "");
            default:
                return text;
        }
    }

    private static string CapitalizeFirst(string text)
    {
        return char.IsLower(text[0]) && !IsSalute(text) ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }

    /// <summary>A raised hand, which looks wrong with a capital</summary>
    private static bool IsSalute(string text) => text.StartsWith("o/", StringComparison.Ordinal) || text.StartsWith("o7", StringComparison.Ordinal);

    /// <summary>
    /// A capital at the start of every sentence and for the word "i", and the apostrophes a careful typist puts in
    /// </summary>
    private static string CapitalizeSentences(string text)
    {
        var result = new StringBuilder(text.Length + 4);
        var startOfSentence = true;
        var words = text.Split(' ');
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            word = word switch
            {
                "i" => "I",
                "im" => "I'm",
                "id" => "I'd",
                "ive" => "I've",
                "dont" => "don't",
                "cant" => "can't",
                "its" => "it's",
                "thats" => "that's",
                "didnt" => "didn't",
                "doesnt" => "doesn't",
                "wasnt" => "wasn't",
                "havent" => "haven't",
                _ => word
            };

            if (startOfSentence && word.Length > 0 && char.IsLower(word[0]) && !IsSalute(word))
                word = char.ToUpperInvariant(word[0]) + word[1..];
            if (word.Length > 0)
                startOfSentence = word[^1] is '.' or '!' or '?';

            if (i > 0)
                result.Append(' ');
            result.Append(word);
        }

        return result.ToString();
    }

    private static readonly HashSet<string> s_greetings = new(StringComparer.Ordinal)
        { "hi", "hello", "hey", "heya", "hiya", "yo", "sup", "morning", "evening", "gm", "greetings", "howdy", "hai", "helo" };
    private static readonly HashSet<string> s_farewells = new(StringComparer.Ordinal) { "bye", "cya", "gn", "goodnight", "later", "night", "bb" };
    private static readonly HashSet<string> s_thanks = new(StringComparer.Ordinal) { "thanks", "thx", "ty", "tyvm", "thank" };
    private static readonly HashSet<string> s_cheers = new(StringComparer.Ordinal) { "ding", "grats", "gz", "gratz", "congrats", "gg" };
    private static readonly HashSet<string> s_laughs = new(StringComparer.Ordinal) { "lol", "lmao", "haha", "hahaha", "rofl", "xd", "hehe" };
    private static readonly HashSet<string> s_group = new(StringComparer.Ordinal) { "lfg", "lfm", "lfp", "party", "group", "invite", "inv" };
    private static readonly HashSet<string> s_trade = new(StringComparer.Ordinal) { "wts", "wtb", "wtt", "selling", "buying" };
    private static readonly HashSet<string> s_bot = new(StringComparer.Ordinal) { "bot", "bots", "botting", "botter" };

    /// <summary>
    /// Works out what a player's line is about. Sales pitches and anything unclear give
    /// <see cref="BotChatTopic.None"/>, which a bot does not answer in public.
    /// </summary>
    public static BotChatTopic Classify(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return BotChatTopic.None;

        var words = Words(message);
        if (words.Count == 0)
            return message.Contains("o/", StringComparison.Ordinal) ? BotChatTopic.Greeting : BotChatTopic.None;

        if (words.Overlaps(s_trade))
            return BotChatTopic.None;
        if (words.Overlaps(s_bot))
            return BotChatTopic.BotAccusation;
        if (words.Overlaps(s_group))
            return BotChatTopic.Group;
        if (message.Contains('?'))
            return BotChatTopic.Question;
        if (words.Overlaps(s_greetings) || message.Contains("o/", StringComparison.Ordinal))
            return BotChatTopic.Greeting;
        if (words.Overlaps(s_thanks))
            return BotChatTopic.Thanks;
        if (words.Overlaps(s_cheers))
            return BotChatTopic.Cheer;
        if (words.Overlaps(s_farewells))
            return BotChatTopic.Farewell;
        if (words.Overlaps(s_laughs))
            return BotChatTopic.Laugh;

        return BotChatTopic.None;
    }

    internal static HashSet<string> Words(string message)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        var word = new StringBuilder();
        foreach (var c in message)
        {
            if (char.IsLetter(c))
            {
                word.Append(char.ToLowerInvariant(c));
                continue;
            }

            if (word.Length > 0)
                words.Add(word.ToString());
            word.Clear();
        }

        if (word.Length > 0)
            words.Add(word.ToString());
        return words;
    }

    /// <summary>
    /// What players call a skill tree, for lines such as "LFG sorcery 23"
    /// </summary>
    public static string TreeName(Skills.AbilityType tree) => tree switch
    {
        Skills.AbilityType.Fight => "battlerage",
        Skills.AbilityType.Illusion => "witchcraft",
        Skills.AbilityType.Adamant => "defense",
        Skills.AbilityType.Will => "auramancy",
        Skills.AbilityType.Death => "occultism",
        Skills.AbilityType.Wild => "archery",
        Skills.AbilityType.Magic => "sorcery",
        Skills.AbilityType.Vocation => "shadowplay",
        Skills.AbilityType.Romance => "songcraft",
        Skills.AbilityType.Love => "vitalism",
        _ => null
    };

    /// <summary>
    /// The day of the week the way players type it
    /// </summary>
    public static string DayName(DateTime date) => date.DayOfWeek.ToString().ToLowerInvariant();

    /// <summary>
    /// A price the way players type it in chat: "2g", "35s", "80c", rounded to its largest coin
    /// </summary>
    public static string FormatPrice(long copper)
    {
        if (copper >= 10000)
            return $"{copper / 10000}g";
        if (copper >= 100)
            return $"{copper / 100}s";
        return $"{Math.Max(1, copper)}c";
    }

    /// <summary>
    /// Puts the slot values into a line
    /// </summary>
    /// <returns>False when the line has a slot there is no value for, the line is then not usable</returns>
    public static bool TryFill(string line, IReadOnlyDictionary<string, string> slots, out string text)
    {
        text = line;
        var start = text.IndexOf('{');
        while (start >= 0)
        {
            var end = text.IndexOf('}', start);
            if (end < 0)
                return false;

            var key = text[(start + 1)..end];
            if (slots == null || !slots.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
                return false;

            text = text[..start] + value + text[(end + 1)..];
            start = text.IndexOf('{', start + value.Length);
        }

        return true;
    }

    /// <summary>
    /// Takes one of the options wherever a line has a choice such as [cat|dog]
    /// </summary>
    public static string Expand(string line, Random random)
    {
        var start = line.IndexOf('[');
        while (start >= 0)
        {
            var end = line.IndexOf(']', start);
            if (end < 0)
                return line;

            var options = line[(start + 1)..end].Split('|');
            var option = options[random.Next(options.Length)];
            line = line[..start] + option + line[(end + 1)..];
            start = line.IndexOf('[', start + option.Length);
        }

        return line;
    }

    /// <summary>
    /// Goes through a list in random order. Every entry has the same chance to come first, also when some of the
    /// entries before it turn out to be of no use.
    /// </summary>
    public static IEnumerable<T> Shuffled<T>(IReadOnlyList<T> list, Random random)
    {
        var order = Enumerable.Range(0, list.Count).ToArray();
        for (var left = order.Length; left > 0; left--)
        {
            var index = random.Next(left);
            yield return list[order[index]];
            order[index] = order[left - 1];
        }
    }

    /// <summary>
    /// Picks a line that can be filled, one that was not used lately if there is any
    /// </summary>
    /// <returns>The finished text, or null when no line fits</returns>
    public static string PickFresh(IReadOnlyList<string> lines, IReadOnlyDictionary<string, string> slots, Random random, BotChatMemory memory)
    {
        string used = null;
        foreach (var line in Shuffled(lines, random))
        {
            if (!TryFill(Expand(line, random), slots, out var text))
                continue;

            if (memory.WasUsed(lines, line))
            {
                used ??= text;
                continue;
            }

            memory.Remember(lines, line, lines.Count);
            return text;
        }

        return used;
    }

    /// <summary>
    /// Picks a conversation whose first line can be filled, one that was not held lately if there is any
    /// </summary>
    /// <param name="opener">The finished first line</param>
    /// <returns>The conversation, or null when none fits</returns>
    public static BotChatThread PickThread(IReadOnlyList<BotChatThread> threads, IReadOnlyDictionary<string, string> slots, Random random,
        BotChatMemory memory, out string opener)
    {
        BotChatThread used = null;
        opener = null;
        foreach (var thread in Shuffled(threads, random))
        {
            if (!TryFill(Expand(thread.Opener, random), slots, out var text))
                continue;

            if (memory.WasUsed(threads, thread.Opener))
            {
                if (used == null)
                    (used, opener) = (thread, text);
                continue;
            }

            memory.Remember(threads, thread.Opener, threads.Count);
            opener = text;
            return thread;
        }

        return used;
    }

    /// <summary>
    /// Picks what others answer in a conversation, mostly one or two lines and now and then up to four
    /// </summary>
    /// <param name="slots">The values the first line was filled with, so that everyone talks about the same thing</param>
    public static List<string> PickAnswers(BotChatThread thread, IReadOnlyDictionary<string, string> slots, Random random)
    {
        var count = random.Next(100) switch
        {
            < 35 => 1,
            < 70 => 2,
            < 90 => 3,
            _ => 4
        };

        var answers = new List<string>();
        foreach (var answer in Shuffled(thread.Answers, random))
        {
            if (answers.Count >= count)
                break;
            if (TryFill(Expand(answer, random), slots, out var text) && !answers.Contains(text))
                answers.Add(text);
        }

        return answers;
    }

    /// <summary>
    /// Picks a line that can be filled and was not said a moment ago
    /// </summary>
    /// <returns>The finished text, or null when no line fits</returns>
    public static string Pick(IReadOnlyList<string> lines, IReadOnlyDictionary<string, string> slots, Random random,
        Func<string, bool> saidRecently = null)
    {
        if (lines == null || lines.Count == 0)
            return null;

        foreach (var line in Shuffled(lines, random))
        {
            if (!TryFill(Expand(line, random), slots, out var text))
                continue;
            if (saidRecently != null && saidRecently(text))
                continue;
            return text;
        }

        return null;
    }
}
