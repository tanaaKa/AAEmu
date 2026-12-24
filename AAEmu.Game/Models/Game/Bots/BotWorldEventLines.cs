namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Something that happens in the world and that bots pass on in chat
/// </summary>
public enum BotWorldEvent
{
    /// <summary>A rift opens in a few minutes</summary>
    RiftSoon,
    RiftOpen,

    /// <summary>A rift got to its second wave or a later one</summary>
    RiftWave,

    /// <summary>All waves of a rift were beaten</summary>
    RiftWon,

    /// <summary>A rift ran out of time</summary>
    RiftClosed,

    /// <summary>Kills between players bring a zone closer to a conflict</summary>
    ZoneTrouble,

    /// <summary>The minutes before a zone goes to war</summary>
    ZoneConflict,
    ZoneWar,
    ZonePeace,
    BossDown,

    /// <summary>A world boss that was killed stands there again</summary>
    BossBack,

    /// <summary>The bot itself was killed by someone of the other side</summary>
    PvpDeath,

    /// <summary>Several players died in one zone</summary>
    PvpFight,

    /// <summary>Someone of the other side killed several of ours</summary>
    PvpEnemy,

    /// <summary>Someone of our side killed several of theirs</summary>
    PvpHero
}

/// <summary>
/// What bots say about rifts, wars, world bosses and fights between players. The tables in <see cref="News"/> and
/// <see cref="Here"/> are only used while it really happens. {event} is the rift or the boss, {zone} the place, {minutes} how
/// long until it opens or how long a war lasts, {wave} the wave, {level} the level of the monsters, {hero} who did the killing
/// and {kills} how many. {crimson} and {ghast} are only there for a rift of that name.
/// </summary>
public static class BotWorldEventLines
{
    /// <summary>Told to the whole faction</summary>
    public static readonly IReadOnlyDictionary<BotWorldEvent, IReadOnlyList<BotChatThread>> News = new Dictionary<BotWorldEvent, IReadOnlyList<BotChatThread>>
    {
        [BotWorldEvent.RiftSoon] =
        [
            new("{event} in about {minutes} minutes, {zone}", "omw", "save me a spot", "i will be late, start dying without me", "do we have a healer", "my bags are already full, coming anyway"),
            new("reminder, {event} soon in {zone}. bring [potions|food|a healer|friends]", "i have two of those", "i bring moral support", "potions are {price} now, thanks", "bringing snacks", "remind me again in {minutes} minutes"),
            new("anyone going to {event} or is it just me again", "just you", "half the faction is going", "i go for the company", "monsters are level {level}, so yes and no", "wait for me"),
            new("sell your junk before {event}, you will want the bag space", "i am the junk", "already did, still full", "good call", "bold of you to assume i get loot"),
            new("{minutes} minutes until {event}, that is [one coffee|half a sandwich|two songs]", "or a nap", "do not start a sandwich now", "bring me one", "i need longer just to find my horse"),
            new("do i have time for one more quest before {event}", "no", "you have {minutes} minutes, so no", "the quest waits, the loot does not", "famous last words"),
            new("{crimson} soon. repair first, cry later", "crying first, thanks", "my repair bill is older than you", "see you at the red sky", "somebody bring a tank this time"),
            new("{crimson} in {minutes}, who is [tanking|healing|leading]", "not it", "whoever dies first is not tanking", "i can point at things", "the donkey", "i lead from behind"),
            new("{ghast} soon. who schedules ghosts on a {day}", "ghosts do not have weekends", "sleep is for the dead, and they are not sleeping either", "bring a light", "nope nope nope. ok, coming"),
            new("everyone to {zone}, {event} is about to start", "everyone is two people", "on my way", "which way is {zone}", "carriage is late, typical", "last one there tanks")
        ],
        [BotWorldEvent.RiftOpen] =
        [
            new("{event} just started in {zone}, go go go", "going going going", "on my way", "five minutes, my horse is hungry", "already here, where is everybody", "wait, today?"),
            new("{event} is on in {zone}, monsters are level {level}", "perfect", "way too high for me, have fun", "level is just a number. a painful one", "do they drop anything good", "coming"),
            new("everybody who said they would come to {event}, it is time", "i said maybe", "my mount died", "omw, five minutes", "define come", "i am in spirit"),
            new("{event}, {zone}. you know what to do", "panic?", "loot?", "stand behind the tank", "i do not, please explain", "die near the healer, got it"),
            new("how many are at {event} already", "never enough", "three people and a donkey", "me. please hurry", "enough to die slowly", "more than last time"),
            new("free [loot|cardio|stress] in {zone}, sponsored by {event}", "my favorite sponsor", "terms and conditions apply", "nothing is free, my armor just broke", "sold"),
            new("any group at {event} still looking for one", "always", "can you heal", "just show up and hit things", "they take anyone. they took me", "ask in {zone}"),
            new("{crimson} is open, the sky over {zone} is [red|angry|ketchup] again", "red sky at night, healers fright", "pretty though", "who left that on", "that is my cue", "every single day with this"),
            new("why is the sky red. oh. {crimson}", "every day you are surprised", "run toward it", "i thought my screen broke", "climate change", "it matches my health bar"),
            new("{crimson} time. see you all [in {zone}|at the respawn point|in the repair queue]", "in that order", "saved you a seat", "bring gold for repairs", "i call the good shrine", "o7"),
            new("{ghast} is open in {zone}, who you gonna call", "not me", "a healer", "my mom", "that movie holds up", "i already ran"),
            new("{ghast} started. i am not scared, i am [tactically far away|just cold|busy]", "sure", "same place as last time then", "the ghosts smell excuses", "come hold my hand")
        ],
        [BotWorldEvent.RiftWave] =
        [
            new("{event} is at wave {wave}", "still time to join?", "who is alive", "my repair bill is at wave {wave} too", "nice", "how many are there"),
            new("wave {wave} at {event}, send [healers|potions|anybody|snacks]", "sending thoughts", "omw", "i am a healer, hide me", "best i can do is a turnip"),
            new("we got to wave {wave} in {zone} and nobody knows how", "raw talent", "raw luck", "do not jinx it", "the tank has not blinked in ten minutes"),
            new("{event} wave {wave}, it is not too late to come", "it is a little late", "what did i miss", "three deaths, all mine", "coming, keep some alive"),
            new("wave {wave}. they just keep [falling out of the sky|coming|multiplying]", "so does my hair", "free delivery", "same energy as my inbox", "someone close the window"),
            new("{event} update, wave {wave}, morale is [fine|questionable|a word]", "morale never got here", "beatings continue", "loot will fix it", "define fine")
        ],
        [BotWorldEvent.RiftWon] =
        [
            new("{event} in {zone} is done, every wave down", "gg", "gz all", "who got the loot", "we are so back", "i helped. from here. mentally"),
            new("we beat {event}. actually beat it", "screenshot or it did not happen", "gg everyone", "drinks on the tank", "carried by the healers as usual", "same again tomorrow"),
            new("{zone} is safe again, {event} got sent home", "until tomorrow", "nice work", "my farm thanks you", "safe is a strong word", "o7 to the fallen, it was me, i fell"),
            new("gg at {event}, [nobody|almost nobody|only the tank] died", "i died four times", "that is not how i remember it", "define died", "gg"),
            new("{event} cleared. my bags are full and my armor is dust", "worth it", "selling dust", "that is the job", "name a better evening")
        ],
        [BotWorldEvent.RiftClosed] =
        [
            new("{event} is over and we did not finish it", "we get it next time", "blame the lag", "needed more people", "who went afk", "the clock was the real boss"),
            new("ran out of time at {event} in {zone}", "so close", "it was not close", "ten more people and we have it", "we were three people and a dream", "tomorrow then"),
            new("{event} closed. [the monsters just left|they packed up and went home|nobody won, nobody learned]", "union hours", "honestly fair", "they have families", "i was just getting there"),
            new("next time can more than [five|six|seven] of you come to {event}", "i was there in spirit", "i was asleep", "my carriage was late", "what time is it even", "ok promise"),
            new("{event} 1, us 0", "best of three", "we lost on time, not on skill", "it was also skill", "rematch soon")
        ],
        [BotWorldEvent.ZoneTrouble] =
        [
            new("{zone} is heating up, people are getting killed there", "people as in us?", "as is tradition", "good to know, going around", "good to know, going in"),
            new("something is starting in {zone}", "somebody always starts something", "popcorn", "is it worth the trip", "a few more kills and it goes to war"),
            new("careful around {zone}, the reds are out", "how many", "when are they not", "my pack is right there", "thanks", "i am coming with friends"),
            new("tension in {zone}, you could cut it with a [greatsword|butter knife|trade pack]", "bring all three", "poetic", "that is just the {mob}", "here we go again"),
            new("bet {zone} goes to war before the hour is over", "taking that bet", "i will make sure of it", "no bet, i can see it from here", "loser carries the packs")
        ],
        [BotWorldEvent.ZoneConflict] =
        [
            new("conflict in {zone}, war in {minutes} minutes", "finish your quests", "packing my things", "sharpening my things", "who is going in", "get the packs out of there"),
            new("if you are farming in {zone}, you have {minutes} minutes to leave", "i live here", "my turnips can not walk", "leaving", "make me", "thanks for the warning"),
            new("{zone} is about to pop, who wants honor", "me", "how many are they", "i want honor, i do not want to die for it", "forming up", "after dinner"),
            new("{minutes} minutes until {zone} goes full chaos", "it was calm before?", "finally", "moving my donkey", "i was just about to go there, great"),
            new("last call to get your packs through {zone}", "running", "sprinting", "too late, i am the pack now", "there goes my evening")
        ],
        [BotWorldEvent.ZoneWar] =
        [
            new("{zone} is at war", "on my way", "leaving", "again?", "for how long", "{minutes} minutes of this"),
            new("war in {zone} for the next {minutes} minutes, honor for everybody", "honor for them, mostly", "lets go", "i am more of a peace person", "who leads", "one death and there goes my honor"),
            new("anyone forming a raid for {zone}", "always", "whisper me", "can i come at level {level}", "yes, bring a healer", "we go in ten, so in forty"),
            new("friendly reminder that dying in {zone} costs honor now", "so does living there", "can not lose what you do not have", "big brain", "not if i never go"),
            new("do not take the road through {zone} right now", "i am on the road through {zone} right now", "good time for a pack run, got it", "what about the back road", "rip that guy with the donkey"),
            new("war never changes. {zone} does, every [two hours|other hour|few hours]", "at least it is on schedule", "good one", "set your clock by it", "deep"),
            new("{zone} at war and i am here [picking flowers|selling hats|feeding a goat]", "someone has to", "support role", "the goat matters", "come get your honor", "you win"),
            new("somebody tell the people questing in {zone}", "they will find out", "they found out", "i am people questing in {zone}", "too late, i see horses"),
            new("open season in {zone}. aim for the [healer|one with the pack|big hat]", "every time", "hey, i am the healer", "leave my hat out of this", "they do the same to us"),
            new("who is winning in {zone}", "the repair vendor", "whoever has more healers", "not me", "nobody wins, but we win more", "come and tip the scale")
        ],
        [BotWorldEvent.ZonePeace] =
        [
            new("peace in {zone} for {minutes} minutes", "pack time", "trust nobody anyway", "boring", "finally, my crops", "enjoy it while it lasts"),
            new("the war in {zone} is over, you can come out now", "is it a trap", "five more minutes", "who won", "nobody tells the farmers anything"),
            new("{zone} calmed down, good time to [farm|move your packs|pick up my body]", "on it", "leave some ore", "whose shoes are these", "thanks for the tip"),
            new("so are we friends with the reds in {zone} now", "no", "for {minutes} minutes", "one waved at me, i ran", "never", "one of them has nice boots, i would talk"),
            new("peace treaty in {zone}, signed by [nobody|a goat|the vendor]", "legally binding", "i was not asked", "good enough for me", "the goat drives a hard bargain")
        ],
        [BotWorldEvent.BossDown] =
        [
            new("{event} just died in {zone}", "who got it", "and nobody called me", "gz to whoever", "camped again", "what did it drop"),
            new("{hero} got the last hit on {event}", "gz {hero}", "the last hit is the easy one", "respect", "and who did the first thousand", "{hero} for president"),
            new("rip {event}, {zone} will not be the same", "back in a few hours", "it had a good run", "press F", "F", "it owed me a sword"),
            new("{event} is down, see you at the next spawn", "setting an alarm", "i am the one who oversleeps", "same people, same argument about loot", "o7"),
            new("they killed {event} while i was [eating|crafting|five steps away]", "it always knows", "classic", "it asked about you", "should have locked in"),
            new("{event} got absolutely folded", "gg", "did it even fight back", "ask the tank", "raid was hungry", "i felt that from here")
        ],
        [BotWorldEvent.BossBack] =
        [
            new("{event} is up in {zone} again", "group?", "that was fast", "who is going", "before the others see it", "my turn to be useless there"),
            new("guess who is back. {event}. {zone}", "back again", "tell a friend", "bring twenty friends", "it missed us"),
            new("{event} respawned, somebody form something", "somebody is always me", "i can bring dps", "i bring a chair", "whisper me", "level?"),
            new("quiet, but {event} is standing in {zone}", "you said that in faction chat", "very quiet", "the reds can not read this, right", "coming, quietly"),
            new("{event} walks again and we are sitting here talking about [lunch|hats|horses]", "priorities", "lunch hits harder", "ok ok, going", "it can wait, it has hours")
        ],
        [BotWorldEvent.PvpDeath] =
        [
            new("just got [killed|jumped|deleted] by {hero} in {zone}", "rip", "omw", "how many were there", "did you at least hit back", "that name again"),
            new("{hero} is in {zone}, i know because i am dead", "useful, thanks", "what are they playing", "stay down, we come to you", "o7"),
            new("minding my own business in {zone} and then {hero} happened", "your business was their business", "every time", "was it fast", "avenge the potatoes"),
            new("ok who wants to help me with {hero} in {zone}", "me", "depends, how did it go for you", "bring ten", "i am level fear", "on my way with a horse and no plan"),
            new("not fair, {hero} [hit me from behind|had friends|had shoes]", "war is hell", "turn around next time", "skill issue, sorry", "report to the shoe police"),
            new("{hero} if you can read this, that was [rude|kind of clean|personal]", "wrong faction chat", "they can not hear you", "write them a letter", "it did look clean")
        ],
        [BotWorldEvent.PvpFight] =
        [
            new("big fight in {zone}", "how big", "going", "avoiding", "i can hear it from here", "{kills} down already"),
            new("{kills} dead in {zone} in the last few minutes", "whose", "both, i think", "the shrine is busy", "sounds like a party", "the good kind of traffic jam"),
            new("world pvp in {zone}, like the good old days", "the good old days were yesterday", "my knees remember", "coming", "best part of this game", "worst part of this game"),
            new("what is going on in {zone}", "everything", "somebody looked at somebody", "a pack was involved", "reds", "come and see"),
            new("{zone} is a [warzone|mosh pit|group project] right now", "who is doing the work", "one person, as always", "save me a spot in the back", "i brought a lute"),
            new("anyone near {zone}? they are [trading kills|going at it|not being nice] over there", "near enough", "far enough", "on the way", "tell them to use their words")
        ],
        [BotWorldEvent.PvpEnemy] =
        [
            new("{hero} is killing everyone in {zone}", "everyone is a strong word", "{kills} so far", "somebody stop them", "forming up", "i was number two"),
            new("watch out in {zone}, {hero} got {kills} of us", "going around", "that is a lot", "what level", "i have seen that name in my nightmares", "bring friends"),
            new("wanted, {hero}, last seen in {zone}, {kills} kills", "reward?", "{price} and a handshake", "i saw them. briefly", "dead or alive, preferably far away"),
            new("does {hero} [have a job|ever sleep|need a hug]", "this is the job", "killing {kills} of us is the hug", "maybe we should talk to them. with swords", "professional hater"),
            new("LFM to go find {hero} in {zone}", "in", "how many do we need", "all of us", "good luck with that", "i will cheer"),
            new("{hero} is having the best day of their life in {zone}", "at our cost", "{kills} times", "let us ruin it", "honestly respect", "not for long")
        ],
        [BotWorldEvent.PvpHero] =
        [
            new("{hero} is on a roll in {zone}, {kills} down", "lets go {hero}", "leave some for me", "glad they are on our side", "gz", "somebody bring them water"),
            new("everybody say thank you {hero}", "thank you {hero}", "ty", "for what", "for {kills} dead reds in {zone}", "drinks on me"),
            new("{hero} out there in {zone} carrying the whole faction", "my back hurts just watching", "as they should", "i helped", "you did not", "W"),
            new("{hero} has {kills} kills and i have [a turnip|three turnips|a headache]", "different paths", "both valid", "the turnip lasts longer", "trade?"),
            new("the reds in {zone} are typing very angry things about {hero}", "music to my ears", "frame it", "wish we could read it", "good", "{kills} letters of complaint")
        ]
    };

    /// <summary>Shouted by a bot that is in the zone where it happens</summary>
    public static readonly IReadOnlyDictionary<BotWorldEvent, IReadOnlyList<BotChatThread>> Here = new Dictionary<BotWorldEvent, IReadOnlyList<BotChatThread>>
    {
        [BotWorldEvent.RiftOpen] =
        [
            new("it is starting, {event}", "everyone together", "where do they come down", "look up", "healers in the back please", "good luck all"),
            new("{event}! if you can hear this you are close enough to help", "coming", "i can hear it, no thanks", "how do i un-hear this", "on my way"),
            new("anybody here for {event}? over here", "over where", "me", "i was just picking flowers", "yes, wait for me", "five of us so far"),
            new("if your level is far from {level}, maybe [leave|watch from a hill|stand behind me]", "going to the hill", "i do what i want", "best view in {zone}", "too late"),
            new("heads up, monsters from the sky", "again", "literally heads up", "umbrella does not help, i tried", "how many", "all of them")
        ],
        [BotWorldEvent.RiftWave] =
        [
            new("wave {wave}, stay together", "together is relative", "need mana", "who is tanking", "here we go"),
            new("next wave, wave {wave}", "already?", "i am still looting", "drink up", "on your left"),
            new("wave {wave} and i am out of [potions|mana|ideas]", "same", "sit down for a second", "hit things until it stops", "i have two left, trade?")
        ],
        [BotWorldEvent.ZoneConflict] =
        [
            new("this zone goes to war in {minutes} minutes, last chance to leave", "staying", "leaving", "but i just got here", "where is the exit"),
            new("ok who else is still in {zone}", "me", "me and a goat", "unfortunately", "nobody. ignore this", "we should group up"),
            new("{minutes} minutes, then it gets ugly here", "it is already ugly here", "love this part", "hide the packs", "to the guards")
        ],
        [BotWorldEvent.ZoneWar] =
        [
            new("war is on, stick together", "with who", "behind you", "healer here, be nice to me", "do not chase"),
            new("reds can show up any moment, eyes open", "i see horses", "that was a tree", "eyes are open, legs are ready", "which way"),
            new("anyone else here for honor", "here for herbs", "yes, group?", "honor or herbs, whatever comes first", "whisper me"),
            new("if you see me running, it is a [plan|tactic|cry for help]", "following you", "great plan", "same direction?", "i ran before you did")
        ],
        [BotWorldEvent.PvpFight] =
        [
            new("fight over here", "where is here", "coming", "going the other way", "how many", "i see it"),
            new("help, reds", "where", "omw", "how many", "hold on", "run to me"),
            new("bodies everywhere, watch your step", "one of them is mine", "looks like a sale at the auction house", "who won", "still going")
        ],
        [BotWorldEvent.PvpEnemy] =
        [
            new("{hero} is right here, group up", "where", "how many of us", "not enough of us", "on my way", "i see them"),
            new("nobody walk alone, {hero} is hunting", "too late", "walking with a goat, does that count", "stay near the guards", "thanks"),
            new("someone distract {hero} for a minute", "how", "tell them a joke", "i did, i died", "sing something", "you do it")
        ]
    };

    /// <summary>Conversations about such things at any time, also while nothing goes on. None of them claims that something does.</summary>
    public static readonly IReadOnlyList<BotChatThread> Talk =
    [
        new("[crimson rift|grimghast rift] or [fishing|farming|a nap], what is the better use of an hour", "rift, for the loot", "the nap has better odds", "why not all three", "fishing at the rift", "depends who heals"),
        new("what time does the crimson rift open", "noon, game time", "when the sky turns red", "ten minutes after i log off", "twice a day, one of them always during dinner", "look up now and then"),
        new("best class for rifts?", "whoever has the most friends", "healer, you get invited to everything", "anything that hits many things at once", "the one that lives", "{class}, obviously"),
        new("i have done the crimson rift [three|ten|twenty] times and never got anything good", "you got friends", "that is the drop rate for you", "my alt got it on the first try, sorry", "stand closer", "i got a hat"),
        new("crimson rift loot, need or greed", "greed is a need", "i need everything", "roll and cry", "i passed on it once by accident, still think about it"),
        new("who decided the rift opens in the middle of my farm route", "location, location, location", "free fertilizer", "move the farm", "the monsters say the same about you"),
        new("first time doing a rift, any tips", "stay with the group", "do not stand under the hole in the sky", "bring potions, then bring more", "the healer is your best friend", "tip the healer"),
        new("grimghast rift is just crimson rift for [night people|goths|people with no bedtime]", "i feel seen", "better music", "accurate", "goths do more damage"),
        new("what is even on the other side of the rift", "another rift", "customer support", "all the socks i lost", "a guy with a very big spawner", "do not go in, i checked"),
        new("unpopular opinion, the red sky is [cozy|good lighting|the best weather]", "screenshot weather", "you need help", "it does look good on a glider", "it means work", "agreed"),
        new("what is your best world pvp story", "i won once", "ran away so well they saluted", "two hours over one trade pack", "fell on somebody with a glider, he died, i died", "still waiting for it"),
        new("world pvp is best when nobody [planned it|knows who started it|has a healer]", "somebody always knows", "started over a fir tree", "facts", "until twenty more show up", "that is chaos and i love it"),
        new("is world pvp fun or am i just always outnumbered", "both", "bring more people", "outnumbered is a mindset", "being the bigger group is more fun", "the trick is to be on a hill"),
        new("rule one of world pvp, there is no fair fight", "rule two, be the unfair one", "rule three, blame the lag", "rule four, protect the healer", "nobody told me rule one"),
        new("do you help when you see one of ours getting jumped", "always", "if it is two on one", "i shout encouragement", "i did once, we both died, great times", "depends on their pack"),
        new("ganking lowbies is [weak|a cry for help|not content]", "agreed", "tell that to the guy in {zone}", "they were red", "karma finds them", "i was that lowbie"),
        new("would you attack someone who is just fishing", "never", "fishing is sacred", "if they have a better rod", "i ask first", "monster"),
        new("a red waved at me today and just walked on", "best friend unlocked", "it is a trap", "that is how it starts", "did you wave back", "beautiful"),
        new("honor points, are they worth the [stress|repair bill|therapy]", "for the gear, yes", "i do it for the title", "no, but here we are", "ask me when i have some", "potions alone are worth it"),
        new("how do people have so much honor", "wars, every single one", "good healers", "no sleep", "they stand in {zone} all day", "one kill at a time"),
        new("war zones should have a [snack bar|quiet corner|dress code]", "the respawn point is the snack bar", "dress code is blood", "with a lute player", "petition signed"),
        new("i only find out a zone is at war when i am already dead in it", "the map tells you", "nobody reads the map", "learning by doing", "same, twice today"),
        new("running packs through a war zone, [brave|stupid|both]", "both", "profitable", "ask my ghost", "good money, bad blood pressure", "wait for the peace"),
        new("lost a trade pack to pirates once and never emotionally recovered", "nobody does", "was it a big one", "they are all big in your heart", "we should start a support group", "i was the pirate, sorry"),
        new("what do you do when you see red names on the road", "wave", "run", "count them, then run", "check if mine is a good day to die", "hide behind the donkey"),
        new("pirate life, would you", "only for the hats", "i get seasick", "i like having friends", "one more tax bill and yes", "already do my own crimes, thanks"),
        new("turning pirate for [the boat songs|the freedom|the outfit], thoughts", "nobody will trade with you", "hat first, crimes later", "see you in court", "we will miss you. not really", "do a flip off the plank"),
        new("sea pvp is just bumper cars with cannons", "expensive bumper cars", "and somebody always falls in", "the best part is the swimming", "i steer, i do not aim", "true and i want more"),
        new("how many people does it take to kill a kraken", "all of them", "one more than you have", "fifty and a good playlist", "more than one boat, learned that", "the kraken wins on points"),
        new("kraken or red dragon, who wins", "the kraken, in water", "the dragon flies, so dragon", "the repair vendor", "they team up and we lose", "i would pay to watch"),
        new("is the kraken real or do sailors just like to talk", "both", "my boat says real", "saw a tentacle once, or a log", "sailors do like to talk", "go and find out"),
        new("the red dragon has no idea who i am", "keep it that way", "but it will", "it does now, you said it out loud", "neither do we"),
        new("somewhere anthalon is sitting on a throne being dramatic", "he has the cape for it", "let him, it is a job", "boss music plays when he sneezes", "great villain, bad neighbor"),
        new("world boss etiquette, go", "do not pull early", "do not roll on what you can not wear", "say hi", "die facing the boss", "never ask who has the timer"),
        new("why does the world boss always die [when i sleep|when i eat|right before i arrive]", "it has your schedule", "we wait until you leave", "set an alarm", "somebody has to get the loot", "it is personal"),
        new("someone out there knows every boss timer and tells nobody", "it is me", "it is a spreadsheet", "protect that person", "follow the guild that suddenly goes quiet", "power move"),
        new("twenty people at a world boss and [nobody|one person|a donkey] is tanking", "tradition", "the floor is tanking", "i thought you were", "the donkey did well"),
        new("some day our faction will [hold a castle|win a siege|agree on something]", "let us start with showing up on time", "i call the balcony", "who pays for the walls", "one of those is impossible", "dream big"),
        new("if i had a castle the first thing i would build is a [farm|slide|very big door]", "taxes first", "a moat with a kraken", "you would lose it in a day", "can i rent a room", "respect"),
        new("who would you want next to you in a siege", "someone who listens", "someone slower than me", "forty healers", "my cat", "nobody from this chat"),
        new("halcyona is just one very large argument", "with tanks", "nobody remembers about what", "i miss it", "we are right though", "the crops there never stood a chance"),
        new("has anyone ever gone to freedich island and come back [rich|alive|normal]", "rich, once", "alive, twice", "normal, never", "it was the boat that did not come back", "ask me after my next trip"),
        new("the other side is probably saying the same things about us right now", "the horror", "they have worse jokes", "somewhere there is a red me", "unsettling", "no, we are the good ones. right?"),
        new("east or west, honest answer", "wherever my farm is", "west has better roads", "east has better hats", "best where the fish bites", "asking for a list of names?"),
        new("arena or open world", "open world, arena has no hills", "arena, nobody brings nine friends", "neither, i farm", "wherever i am winning", "so neither"),
        new("things that start a war in this game, {zone} edition", "a fir tree", "a donkey in the way", "somebody said lol", "one stolen potato", "a very small patch of land"),
        new("pvp tip, [look behind you|save your escape|never fight on a full stomach]", "noted and forgotten", "looked behind me, wish i had not", "saved it so well i died with it", "source?", "who eats before a war"),
        new("big raid energy today or is it just me", "just you", "a little", "give me a goal and a healer", "after my potatoes", "always, never happens"),
        new("what is the most people you ever had in one raid", "fifty, forty of them lost", "enough to crash my pc", "seven, felt like fifty", "all of them, none of them listened", "does the donkey count"),
        new("the raid leader voice, some people just have it", "and some people should not", "i whisper mine", "mine cracks", "MORE DOTS. sorry, habit", "it is in the eyebrows")
    ];

    /// <summary>Said out loud with a player near while the zone is in a conflict or at war</summary>
    public static readonly IReadOnlyList<string> WarMutter =
    [
        "eyes open, this place is at war", "every bush looks like a rogue right now", "if i stop typing i am dead", "head on a swivel", "was that a horse", "i just wanted [ore|herbs|a quiet day]",
        "[honor|glory|snacks] awaits", "stay close, ok? for your safety. not mine", "i counted the exits. there is one", "of all the days to forget my potions", "if they come from the left i go right",
        "war, huh", "picked a great time to be here", "keep walking, look like a tree", "they can smell fear and trade packs", "nobody here but us [rocks|goats|peaceful farmers]"
    ];

    /// <summary>Said out loud with a player near while a rift is open in the zone</summary>
    public static readonly IReadOnlyList<string> RiftMutter =
    [
        "that hole in the sky is new", "you going to the rift or away from it", "smells like [sulfur|loot|trouble]", "the sky is doing the thing again", "i would help, but have you seen them",
        "ok potions, check. courage, pending", "hear that? that is my cue to [leave|loot|panic]", "do not look up. ok, look up", "my horse does not want to go there. smart horse", "five more minutes, then i am brave",
        "somebody should really close that", "monsters from the sky and still no bag space", "last one there gets the small loot", "it is loud over there"
    ];

    /// <summary>Everything there is, for the tests</summary>
    public static IEnumerable<IReadOnlyList<BotChatThread>> All => News.Values.Concat(Here.Values).Append(Talk);

    /// <summary>
    /// Now and then swaps the general talk about the game for talk about its big events
    /// </summary>
    /// <param name="subject">What was picked for the conversation</param>
    /// <param name="aboutTheGame">The general talk, other subjects stay as they are</param>
    /// <param name="percent">How often it is swapped</param>
    public static IReadOnlyList<BotChatThread> OrTalk(IReadOnlyList<BotChatThread> subject, IReadOnlyList<BotChatThread> aboutTheGame, int percent, Random random)
    {
        return ReferenceEquals(subject, aboutTheGame) && random.Next(100) < percent ? Talk : subject;
    }
}
