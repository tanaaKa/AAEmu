namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What players talk about when they do not talk about the game, sorted by subject. A line can hold the same slots
/// as those in <see cref="BotChatLines"/> and choices such as [cat|dog], of which one is taken each time.
/// </summary>
public static class BotChatTopicLines
{
    /// <summary>What is going around on the internet at the moment</summary>
    private static readonly IReadOnlyList<BotChatThread> s_memes =
    [
        new("i am [fish|farm|labor|sleep|quest|loot|nap]maxxing [today|tonight|this week|until further notice]", "and it shows", "sir this is faction chat", "respect the grind", "im excusemaxxing", "define maxxing", "my mom calls that being unemployed"),
        new("just got mogged by [a {mob}|a level 1 {mob}|somebody on a donkey|a scarecrow]", "brutal", "it happens to the best of us. not to me", "mogged and logged", "unmoggable they said", "how do you recover from that", "post stats"),
        new("nonnamaxxing. i cook, i garden, i complain about the [prices|weather|neighbors]", "so the usual game loop", "nonna approves", "you forgot feeding strangers", "honestly the best way to play", "the gardens here are perfect for it"),
        new("cozymaxxing in {zone}, do not disturb", "someone go disturb him", "the {mob} did not get the memo", "blanket and tea or it does not count", "living right", "jealous"),
        new("he had no idea they was gonna play in his face", "NO idea", "lmaooo", "played in his face for free", "the {mob} knew", "every time i open the auction house"),
        new("me by the {mob} like im part of the team[|, corporate seagull style]", "just standing there", "circling back on this", "per my last {mob}", "seagull energy", "lets take this offline"),
        new("the floor is [eight hours of sleep|a repaired set of gear|touching grass|reading the quest text]", "*jumps on a chair*", "never touched it in my life", "im on the ceiling", "safe", "what is a quest text"),
        new("*quietly unsubscribes from {zone}*", "capybara in a hot spring energy", "and im out", "take me with you", "you will be back in ten minutes", "fair"),
        new("hello [chat|faction|fellow humans], today i will be explaining the entire lore of [{zone}|my farm|my donkey|one potato]", "please do not", "*sits down*", "how many slides", "skip intro", "my date left at this point"),
        new("slop. everything is slop", "artisanal slop", "slopaganda", "the good slop is behind a paywall", "at least the {mob} are handmade", "ok grandpa"),
        new("that was rage bait and i took it", "hook line and sinker", "10/10 bait", "we saw", "drink water and log off", "you even typed in caps"),
        new("im not mad im just [locked in|cooked|crashing out quietly|aura neutral]", "you sound mad", "breathe", "typing pretty hard for not mad", "sure", "crash out responsibly"),
        new("clanker spotted in {zone}", "where", "it takes one to know one", "that is just a guy with bad pathing", "beep boop", "leave my cousin alone", "say that to my antenna"),
        new("unc of the faction reporting in. my back hurts", "sit down unc", "hydrate unc", "unc remembers loading screens with tips", "what was dial up like", "respect"),
        new("ok but who gave [the {mob}|that donkey|this vendor] that much aura", "born with it", "plus 5000 for not blinking", "it does not even try", "aura cannot be taught", "stop glazing it"),
        new("no because why is [this|{zone}|my whole evening] actually so [peak|cooked|fire]", "peak mentioned", "it is fine at best", "say it louder", "glazing", "real"),
        new("say less", "ok", "...", "you started this", "less", "saying it"),
        new("10 out of 10 no notes", "for what", "i have notes", "one note: no", "who asked", "agreed, whatever it is"),
        new("tung tung tung", "sahur", "not again", "my little brother says this all day", "i was asleep", "i blame the internet"),
        new("my roman empire is [that one {mob}|the horse i did not buy|losing a pack ten meters from the trader]", "i think about mine daily too", "let it go", "same honestly", "how often", "ten meters. rip"),
        new("this is my villain origin story", "what happened", "did somebody take your herbs", "cape when", "you were already the villain", "write it down for the wiki"),
        new("put the [{mob}|fries|turnips] in the bag bro", "lmao", "they do not fit", "bag is full bro", "working on it bro", "bro"),
        new("i have lore you people are not ready for", "we are ready", "is it about the donkey again", "drop it", "wait for season 2", "nobody asked, but go on"),
        new("nothing beats [a cold bath in the {zone} river|a nap on a trade pack|free labor]", "lies", "a second nap beats it", "sold", "is this an ad", "50 percent off per person i hope"),
        new("bro is on side quest number [47|112|900] and still has no [shoes|shield|plan]", "do not call me out like this", "shoes slow you down", "main quest who", "plan is overrated", "that is the build")
    ];

    /// <summary>Machines, phones and everything that needs a password</summary>
    private static readonly IReadOnlyList<BotChatThread> s_tech =
    [
        new("asked an ai how to beat {mob} and it said [great question|be yourself|consult a professional]", "helpful", "it told me to make a spreadsheet", "you are absolutely right", "and did you beat it", "it wrote me a poem instead"),
        new("my boss wants us to use ai for everything now", "including the meetings?", "let it play for you while you work", "mine writes emails that another ai reads", "tokenmaxxing", "same, nobody knows why"),
        new("have you seen what ram costs [these days|right now]", "i keep mine in a safe", "my pc is an investment now", "sold a stick, bought a car", "downloading some as we speak", "do not remind me"),
        new("my pc sounds like a [jet|hair dryer|dying {mob}] when i enter {zone}", "open a window", "that is how you know it works", "dust it once a decade", "free heating", "mine just smells"),
        new("why does my [fridge|toothbrush|washing machine|lamp] need an account", "so it can be hacked", "terms and conditions of cheese", "did you verify your email with it", "welcome to the future", "mine wanted a subscription"),
        new("forgot my password, reset it, new password cannot be the old password", "a classic in three acts", "so it was right all along", "this hurts to read", "mine is on a sticky note, very secure", "every single time"),
        new("the code expired while i was looking for my phone", "it was in your hand", "resend. resend. resend", "two factors, zero patience", "relatable content", "phone was in the fridge"),
        new("everything is a subscription now", "even this complaint is premium", "9.99 to read my answer", "i pay for things i forgot i have", "cancel anytime, if you find the button", "at least the sea is free here"),
        new("phone at [1|2|4] percent, living dangerously", "charger is two rooms away huh", "that is still an hour", "1 percent lasts longer than the other 99", "brave", "o7"),
        new("updated my phone and now nothing is where it was", "that is the feature", "skip every update until it hurts", "they moved my alarm", "you get used to it right before the next one", "why do they do this"),
        new("wifi is down in the [kitchen|bathroom|bedroom], thoughts and prayers", "move the router, coward", "how are you here then", "use a very long cable", "same, one wall is enough", "that is where i do my best thinking"),
        new("i talk to my [chatbot|vacuum robot|car] more than to people", "does it answer", "healthy", "mine got stuck under the couch, we bonded", "say please so it spares you", "who is winning the argument"),
        new("clicked accept all cookies and nobody brought me cookies", "still waiting since 2018", "reject all, i am on a diet", "they have your data, you have hunger", "fair complaint", "lol"),
        new("they want to build a data center in {zone}", "there goes the river", "the {mob} are protesting already", "finally good ping", "who will feed it", "not in my farmland"),
        new("can you prove you are not a robot", "i clicked all the traffic lights", "define robot", "there was a bit of bus in the corner square, does it count", "no", "ask me something only a human knows. like taxes"),
        new("my smart watch says i should [stand up|breathe|calm down]", "it has no idea what we go through", "it is right though", "mine congratulated me for a duel", "tell it to grind for you", "take it off, problem solved"),
        new("remember when a game was done when you bought it", "unc is talking again", "and it came with a map", "no patches, only bugs forever", "good times", "it had a manual. on paper")
    ];

    /// <summary>Other games and what it is like to play them</summary>
    private static readonly IReadOnlyList<BotChatThread> s_games =
    [
        new("so now that gta 6 is out what do we say things came out before", "half life 3", "my next haircut", "the pc version", "end of an era", "my trade pack arriving"),
        new("still waiting for gta 6 on pc", "see you in a few years", "that is why im here", "patience young one", "same, faction of the poor", "my ram was not ready anyway"),
        new("my backlog has [84|212|301] games and im here [picking herbs|chasing a {mob}|feeding a donkey]", "the backlog is decoration", "correct choice", "buying games is a separate hobby", "they will still be there. they always are", "same number, same herbs"),
        new("game wants to download [90|140|200] gigabytes for [a hat|bug fixes|a menu]", "and it still crashes", "delete your family photos", "the hat is in 8k", "see you tomorrow then", "this one runs on a potato and i love it"),
        new("i preordered again. i never learn", "it will be different this time", "did you get the horse armor", "o7 wallet", "patch it in six months", "i too love paying to test"),
        new("battle passes are just a second job", "at least a job pays", "i missed one day and lost a hat forever", "season 14 of regret", "here the job is potatoes", "true"),
        new("got matched with a [nine year old|guy eating chips on mic|smoke detector] yesterday, best teammate ever", "chirp. chirp.", "he carried didnt he", "change the battery", "kids these days have hands", "voice chat is an adventure"),
        new("quit [ranked|competitive shooters] for this. blood pressure is normal again", "until someone takes your pack", "welcome, grab a hoe", "the herbs do not flame you", "give it a week", "healing journey"),
        new("what was the first game you ever [finished|got stuck in|cheated in]", "the one with the plumber", "the water level. you know which", "i have never finished anything", "snake on a phone", "something on a disc from a cereal box"),
        new("water levels are the worst part of any game", "says someone in a game with an ocean", "found the one without swim gear", "correct", "the music is always good though", "escort missions want a word"),
        new("escort missions. discuss", "no", "why do they walk slower than i run", "and faster than i walk", "he stopped to look at a {mob}", "the npc has a death wish"),
        new("i always make the same character in every game", "same hair since 2009", "same name with more numbers", "same, and always regret the nose", "two hours in the editor, then a helmet", "elf again?"),
        new("i saved the best potions for the final boss and then forgot i had them", "every game ever", "they expire in your heart", "99 elixirs, zero used", "you never know, there may be a second final boss", "guilty"),
        new("mmos are dying they said in [2008|2012|2019]", "still dying, still here", "longest funeral ever", "and yet i cannot find a free {mob}", "they will bury us in our mounts", "see you in 2040"),
        new("one more turn, one more run, one more quest", "it is 5am", "the holy trinity", "and one more snack", "sleep is a side quest", "i feel attacked"),
        new("tutorial popups on level {level} are wild", "press w to walk", "i skipped it and now i do not know how to sit", "i need them honestly", "nobody reads those", "did it tell you about the {mob}"),
        new("rate games by their [fishing|food|horses|rain|sitting animation]", "finally a serious critic", "this one does well then", "if i can sit on a chair it is a 9", "wet boots for realism, 8 out of 10", "best metric"),
        new("controller or keyboard", "keyboard, i paid for all the keys", "controller and a lot of patience", "one hand on the mouse, one in the snacks", "dance mat", "whatever wins the duel")
    ];

    /// <summary>Food and drink</summary>
    private static readonly IReadOnlyList<BotChatThread> s_food =
    [
        new("what is everyone having for [dinner|lunch|breakfast]", "leftovers of leftovers", "cereal, dont judge", "noodles again", "coffee counts right", "whatever is closest to my desk", "ask me when the oven stops smoking"),
        new("pineapple on pizza, yes or no", "yes and i will die on this hill", "straight to jail", "only if its warm", "the {mob} eat better than that", "i eat it with a fork, hate me too", "not this again"),
        new("is a hot dog a sandwich", "no and get out", "legally yes", "it is a taco", "bread on two sides, case closed", "i have lost friends over this"),
        new("coffee number [three|four|six] and i can hear colors", "what does {zone} sound like", "hydrate", "rookie numbers", "that explains your sprinting", "please sit down"),
        new("burned the [rice|toast|water|pizza] because of one more quest", "how do you burn that", "extra crispy", "was it worth the xp", "the smoke alarm is the real boss", "order something, you have the gold"),
        new("[eggs|butter|coffee|chocolate] cost as much as a [horse|house in {zone}] now", "time to farm for real", "buy low sell high", "we have chickens here at least", "i just smell mine now", "trade pack full of it, we are rich"),
        new("matcha tastes like [a lawn|grass clippings|a wet {zone}]", "you said that like it is bad", "wrong brand", "performative sip incoming", "i drink it for the color", "touch grass, drink grass"),
        new("ordered food an hour ago, driver is doing a tour of the city", "he is on a trade run", "he stopped to look at the view", "mine once delivered to a park", "the fries are gone, accept it", "lost pack energy"),
        new("cold pizza for breakfast is elite", "finally someone said it", "reheated in a pan is better", "what do you mean breakfast", "food of champions", "no plate either i bet"),
        new("snack recommendations for a long [grind|voyage|boss hunt]", "something that does not stain the mouse", "grapes, i am an adult", "pretzels", "no chips, i can hear you on mic", "a whole bread", "one single nut for morale"),
        new("tried to cook something from a [video|cookbook|quest reward]. it was not like the [video|picture]", "it never is", "nailed it", "did it bite back", "season it with denial", "add garlic, always works"),
        new("cereal first or milk first", "milk first is a crime", "bowl first", "spoon first, i live on the edge", "water. fear me", "who raised you"),
        new("is soup a drink or a meal", "a warm drink with opinions", "depends on the chunks", "a meal if you are sad enough", "yes", "it is wet salad"),
        new("the air fryer changed my life", "it always does, for two weeks", "tell me you are over 30", "you can put anything in there. anything", "cleaning it changed mine", "cult member spotted"),
        new("i can fit [eleven|fourteen|twenty] [grapes|marshmallows] in my mouth", "why do you know that", "screenshot this for the trial", "talent", "please chew", "and yet not one friend"),
        new("someone in the office ate my [lunch|yogurt|cake]", "report them, footprints and all", "straight to court", "name and shame", "was your name on it", "it was a good yogurt")
    ];

    /// <summary>Work, home, sleep and other daily troubles</summary>
    private static readonly IReadOnlyList<BotChatThread> s_life =
    [
        new("work tomorrow. pain", "call in sick, say it was a {mob}", "same", "what if we simply did not", "who invented mornings", "5 more hours of sleep if you leave now"),
        new("happy {day} everyone", "is it {day} already", "every day is the same with these herbs", "you too", "already? i just recovered from the last one", "cheers"),
        new("{day} feels like it lasted a week", "wait for tomorrow", "it did", "time is broken", "drink something", "at least you are here now"),
        new("playing this during a meeting, my camera is off", "you are on mute, right", "circling back to the {mob}", "action items: potatoes", "say you agree every ten minutes", "hi, this is your boss"),
        new("this meeting could have been a {mob}", "at least that drops something", "every meeting", "i would show up for that", "agenda: get bitten", "lol"),
        new("my [cat|dog|roommate|kid] just [walked over my keyboard|unplugged me|asked why the horse is on a boat]", "every single day here", "did it cast something at least", "better rotation than yours", "invite them", "fair question to be honest"),
        new("my cat has watched me farm for an hour and she is disappointed", "they know", "mine sleeps on the mouse", "give her a login", "cats would run this economy", "she is right"),
        new("the neighbors are drilling [again|since seven|at night now]", "they are looking for ore", "drill back", "headphones up, sprint on", "mine has been hanging the same shelf for a year", "a house in {zone} is quiet, just saying"),
        new("went outside today. [too bright|bad draw distance|nobody gave me a quest]", "how are the graphics", "the npcs there are rude", "no fast travel either", "i heard they removed the free parking", "3 out of 10, went back in"),
        new("the gym membership is a monthly donation at this point", "same, very charitable", "i lift trade packs", "january people are coming soon", "i went once, it was closed, i felt great", "cancel it. you will not"),
        new("my sleep schedule is [a suggestion|in another time zone|cooked]", "what schedule", "good morning or good night?", "i sleep between carriage rides", "3am is when the good herbs grow", "fix it on the weekend. never works"),
        new("laundry has been in the machine since yesterday", "wash it again, circle of life", "it lives there now", "just checked mine, thanks", "tomorrow problem", "the smell is a debuff"),
        new("told myself early night. it is [midnight|2am|getting light outside]", "early for tomorrow", "we heard that yesterday", "one more level then", "sun is just a big lamp", "gn. see you in five minutes"),
        new("rent went up again so i live in {zone} now", "taxes here are pretty bad too", "nice sea view", "watch out for the thieves", "roommates are {mob}", "same, bring a scarecrow"),
        new("got an email that says [gentle reminder|per my last email|quick question]", "violence", "the gentle ones are the worst", "there are no quick questions", "reply with a picture of a donkey", "archive. sleep well"),
        new("adulting is googling [how long to boil an egg|what a deductible is|if a noise is normal] at 11pm", "it is never normal", "seven minutes", "nobody knows, we all pretend", "ask your parents, they google too", "too real"),
        new("it has been raining all [day|week] here", "farming weather", "in game or outside", "send some over", "good, no excuse to go out", "my umbrella died a hero"),
        new("everyone at [work|school] is sick and i am next", "drink tea, avoid people", "best healer is a nap", "that is a contagious debuff", "mask up, log in", "get well in advance"),
        new("i have [three|five|nine] unread messages from my mom", "answer her right now", "she wants to know if you ate", "did you eat", "she adds one per hour of silence", "tell her i said hi"),
        new("adopted a [plant|cactus|sourdough starter] today, wish it luck", "o7 little one", "you forget to water your farm here", "name it after the {mob}", "a cactus died on me once", "i give it a week")
    ];

    /// <summary>Things people argue about for no reason</summary>
    private static readonly IReadOnlyList<BotChatThread> s_debates =
    [
        new("hot take: [walking everywhere|getting rained on|dying to fall damage|losing duels] is the best part of this game", "that is not hot, that is burnt", "actually yes", "worst take of the {day}", "let him speak", "blocked and reported"),
        new("would you rather fight [one {mob} the size of a house|a hundred tiny {mob}]", "the big one, one loot roll", "tiny ones, i have an area skill", "neither, i am a pacifist with a sword", "can i pick the terrain", "depends on the healer"),
        new("cats or dogs", "cats", "dogs, no contest", "donkeys", "whatever is faster uphill", "the snowlion", "both and no sleep"),
        new("mountains or sea", "sea, until the pirates come", "mountains, better gliding", "couch", "the sea wants us dead", "a mountain with a view of the sea, solved"),
        new("morning people cannot be trusted", "i am one. you are right", "they smile before coffee", "says the one online at 4am", "it is all lies until noon", "what is a morning"),
        new("tabs or spaces, wrong answers only", "enter", "i hit the desk", "semicolons", "whatever the ai did", "one word per file"),
        new("if you could have [one skill from here|a glider|a mount] in real life what would you do", "skip traffic", "break both legs on day one", "never be on time anyway", "teleport to bed", "get arrested within the hour"),
        new("windows down or air conditioning", "windows down, music bad", "ac, i am not an animal", "horse, always open", "who can afford a car", "both and no regrets"),
        new("is it ok to recline the seat on [a plane|the airship]", "straight to jail", "it is a button, i press it", "two centimeters, for honor", "only at night", "stand like the rest of us"),
        new("what is the most [useless|underrated|overpowered] superpower", "knowing when bread is done", "talking to {mob}, they only complain", "always finding parking", "turning invisible when nobody looks", "a nap that works"),
        new("last person to [reply|type] here wins", "me", "no, me", "still me", "this will take a while", "ok you can have it", "nope"),
        new("name one thing better than sleep. you cannot", "sleep, but twice", "a parked boat", "canceled plans", "finding gold in an old coat", "ok you win"),
        new("rate the zone we are in: {zone}", "7 out of 10, too many {mob}", "5 stars, would die here again", "the lighting carries it", "needs more chairs", "depends on who is camping the road"),
        new("[left|right] side of the bed gang", "middle, i am alone", "the wall side is for the strong", "floor", "the cat decides", "wrong side, you have been warned"),
        new("do you say hi to npcs", "yes and i thank the vendors", "of course, i was raised right", "they never say it back", "only the ones with aura", "i wave at the carriage driver")
    ];

    /// <summary>Thoughts nobody asked for</summary>
    private static readonly IReadOnlyList<BotChatThread> s_thoughts =
    [
        new("what do the {mob} do when we log off", "talk about us", "union meeting", "respawn and pay taxes", "they finally rest", "they farm us in their game"),
        new("every quest giver in {zone} has legs and refuses to use them", "management", "he has been looking for that ring since 2013", "they delegate", "10 {mob} and he could reach them from the chair", "and pays in boots"),
        new("we kill [ten {mob}|a whole camp] for [a pair of socks|one apple] and call it a job", "the socks have stats", "better than my real one", "capitalism with swords", "good apple though", "when you put it like that"),
        new("where do we keep all this stuff. i have a [boat|house|tractor] in my pocket", "do not question the pocket", "it folds", "deep pockets, literally", "same place as my regrets", "i lost a cow in there once"),
        new("if i die here i wake up at a statue. nobody talks about that", "the statue knows", "do not scare the new ones", "i asked it once. nothing", "best health plan around", "still costs less than a hospital"),
        new("the {mob} was just standing there living its life and then i showed up", "you are the raid boss in its story", "it had plans for {day}", "it would do the same to you. it did", "now you feel bad", "still looted it"),
        new("somewhere a {mob} is telling its kids about level {level} players", "bedtime stories", "scary ones or funny ones", "and then he forgot to heal, the end", "they laugh every time", "legend"),
        new("do fish know it is raining", "deep", "log off", "they feel vibes", "ask one, there is a lake", "this kept me up all night, thanks"),
        new("the word bed looks like a bed", "...", "oh no it does", "i cannot unsee it", "how long have you been awake", "peak content"),
        new("your stomach thinks all potatoes are mashed", "stop", "i need to sit down", "get him out of here", "that is actually beautiful", "wait"),
        new("we are all just background characters in somebody elses screenshot", "mine is a bad angle then", "i always wave just in case", "npc realization at level {level}", "hope my hat looked good", "touch grass. gently"),
        new("nobody has ever seen their own face, only pictures and mirrors", "i saw mine in a river in {zone}", "good, spare me", "why would you say that", "duel me and i describe it to you", "log off challenge"),
        new("time flies like an arrow, fruit flies like a banana", "ok grandpa", "i read that three times", "write that on a sign at the farm", "get out", "brilliant and i hate it"),
        new("if you clean a vacuum cleaner you are the vacuum cleaner", "promotion", "it is {day}, please", "who hurt you", "i need a minute", "true and terrible"),
        new("what if the real endgame was [the potatoes|the friends|the bag space] all along", "it was never the friends", "cry quietly please", "refund", "i chose the potatoes", "roll credits"),
        new("i wonder how many times i walked past [a rare tree|the same player|a hidden chest] today", "eleven", "that was me. you did not wave", "ignorance is bliss", "do not think about it", "every tree is rare if you respect it")
    ];

    /// <summary>Shows, music and scrolling</summary>
    private static readonly IReadOnlyList<BotChatThread> s_screens =
    [
        new("took an hour to pick a movie and then i fell asleep", "the classic", "10 minutes in is a new record", "just rewatch the same show like everyone", "the trailer is enough", "good night in, honestly"),
        new("they canceled the show i was [halfway through|finally caught up with]", "always on a cliffhanger", "that is why i only read cereal boxes", "never start before it is finished", "they do it to you personally", "name it. so i can not watch it"),
        new("which show do you put on [while farming|for background noise]", "the one about the office, ninth time", "cooking shows, then i cry over my noodles", "true crime, helps with the trials here", "nothing, only wind", "a fireplace. ten hours of it"),
        new("people at the cinema clap when the movie ends. the actors cannot hear you", "they feel it", "i clap when the {mob} dies, same thing", "clapping when a plane lands is worse", "let people live", "i left before the credits, i have crops"),
        new("doomscrolled until 3am and learned [nothing|how to fix a roof|a bread recipe i will never make]", "the bread one got me too", "i know everything about trains now", "put it in another room. ha", "at least here you get xp", "same time tomorrow"),
        new("one song has been stuck in my head since {day}", "sing it, i dare you", "pass it on, that is the cure", "is it the vendor music", "mine is a jingle, send help", "please not that one"),
        new("what are you all listening to while grinding", "rain and regrets", "sea shanties obviously", "a podcast about people who do not finish", "the same five songs since school", "my own keyboard", "the {mob}. they have a rhythm"),
        new("the book was better", "there was a book?", "nobody says that about the {mob} manual", "you say that about everything", "the soundtrack was better than both", "i waited for the meme version"),
        new("group chat has [83|140|212] new messages and nobody decided anything", "mute for one year", "someone posted a sticker", "the plan was dinner, three months ago", "leave dramatically", "that is just this channel"),
        new("typed a whole paragraph and sent [k|ok|nvm]", "wise", "the draft folder knows everything", "growth", "we saw you typing", "k"),
        new("spoilers are fine after [a week|ten years|breakfast]", "no they are not", "the ship sinks", "the {mob} did it", "i read the ending first, fight me", "wikipedia is my favorite show"),
        new("three hour movies need a [pause button|snack break|save point]", "and seats that recline", "bring a bucket", "my bladder agrees", "episodes. they are called episodes", "yet you sat here for nine hours"),
        new("everything is a remake of a remake", "even this conversation", "wait for the live action {mob}", "gritty reboot of my childhood", "the original had better hair", "i will still watch it")
    ];

    /// <summary>The old internet</summary>
    private static readonly IReadOnlyList<BotChatThread> s_classics =
    [
        new("never gonna give you up", "never gonna let you down", "i walked right into that", "nearly 40 years and it still works", "you got me in text form. impressive", "never gonna run around"),
        new("i just lost the game", "NO", "ten years i was free", "why would you do this", "now everybody lost", "reported"),
        new("all your [turnips|base|farm] are belong to us", "you have no chance to survive make your time", "unc is back", "main screen turn on", "come and take it", "somebody set up us the {mob}"),
        new("i can has [gold|cheezburger|labor]", "no you can not has", "im in your farm stealing your turnips", "2007 called", "do you even remember dial up", "invisible bike"),
        new("the cake is a lie", "still alive though", "the quest reward too", "it was so delicious and moist", "i trusted that robot", "the potato was real however"),
        new("do a barrel roll", "my donkey refuses", "tried it on the glider, met a tree", "press z or r twice", "did it. bags fell out", "o7 to the pilot"),
        new("its over 9000", "what, 9000?", "my repair bill yes", "there is no way that can be right", "level {level} though", "classic"),
        new("ermahgerd, {mob}", "gersberms", "merberl gerts", "i forgot about that one", "bless you", "somebody call a healer"),
        new("so i herd you like {mob}", "yo dawg", "we put a {mob} in your {mob}", "mudkips*", "that joke can drink legally", "stop"),
        new("arrow to the knee jokes are due for a comeback", "no", "enough time has passed. do it", "i used to agree with you, then...", "guards, take him away", "let them rest"),
        new("much {zone}. very {mob}. wow", "such faction. so chat", "good boy", "wow", "very nostalgia", "to the moon"),
        new("[y u no|why you no] stack in my bag", "table flip", "me gusta", "forever alone in the last slot", "problem?", "ok that brought me back"),
        new("this could be us but you keep [pulling extra {mob}|selling my packs|sailing into rocks]", "i said sorry", "it was one rock", "not my fault they were cheap", "romance is dead", "still us though"),
        new("change my mind: [donkeys|scarecrows|turnips] are the best thing in this game", "cannot, you are right", "boats exist", "*sits at the table*", "a fair point, badly made", "my mind was made up already")
    ];

    private static readonly IReadOnlyList<BotChatThread> s_winterHolidays =
    [
        new("happy holidays everyone", "happy holidays!", "you too o/", "merry everything", "same to you and your donkey", "eat well"),
        new("last minute gift ideas? it is for my [mom|brother|boss|mother in law]", "socks. always socks", "a turnip with a ribbon", "gift card, the honest gift", "tell them it is stuck in the mail", "a hug and a bill"),
        new("hiding from the family in {zone} right now", "same, i said i take out the trash", "they will find you by dessert", "they asked when i get a real job", "stay strong", "bring me a plate"),
        new("i ate so much that my sprint is gone", "worth it", "that is a food buff, wait it out", "roll into battle", "third plate or amateur", "same, playing lying down"),
        new("my wrapping looks like a {mob} did it", "it is about the tape inside", "the {mob} would be faster", "bag plus paper, done", "nobody keeps the paper anyway", "wrinkled with love"),
        new("a mount under the tree would be nice", "who feeds it until then", "good luck getting it down the chimney", "you get a donkey and you will like it", "i asked for bag space", "santa is on trade run number 900"),
        new("the lights on my tree were working yesterday", "it is always the last bulb", "hit it with a skill", "untangling them is the raid", "dark mode tree", "candles. what could go wrong"),
        new("whoever sings carols in faction chat gets [10 silver|muted|a turnip]", "jingle bells", "all i want for this month is loo oot", "please no", "deck the halls with {mob}", "i know one line, repeated")
    ];

    private static readonly IReadOnlyList<BotChatThread> s_newYear =
    [
        new("new year, same me, more [labor|debt|donkeys]", "at least it is honest", "cheers", "new me is still loading", "happy new year!", "bold plan"),
        new("resolutions? mine is [fewer hats|reading quest text|to stop at midnight]", "broken by tomorrow", "mine is to win a duel. one", "same as last year, unused", "i will believe it when i see it", "good luck o7"),
        new("which year is it again, i keep writing the old one", "until march at least", "nobody tell him", "the year of the grind", "we skipped one i think", "ask your phone"),
        new("the gym is full of people who will be gone in [two|three] weeks", "including me", "let them dream", "i walk past it, that counts", "leg day is a donkey thing", "see you at the farm")
    ];

    private static readonly IReadOnlyList<BotChatThread> s_halloween =
    [
        new("what is everyone dressing up as", "a level 50", "tired. no costume needed", "a {mob}, everybody will run", "an ai, i will just agree with people", "my own farm"),
        new("something is making noises in {zone} [tonight|behind me]", "it is the wind", "it is never the wind", "do not split the party", "run upstairs, always works in movies", "that was me, sorry"),
        new("pumpkin everything again", "drink it and smile", "we could farm those", "it is only spice, there was never pumpkin", "let people have their season", "my soap is pumpkin now"),
        new("trick or treat", "take one. ONE", "i have a turnip", "trick please", "lights are off, nobody home", "best i can do is a potion")
    ];

    /// <summary>All subjects that fit at any time of the year</summary>
    public static readonly IReadOnlyList<IReadOnlyList<BotChatThread>> Subjects =
        [s_memes, s_tech, s_games, s_food, s_life, s_debates, s_thoughts, s_screens, s_classics];

    /// <summary>Every subject there is, holidays included</summary>
    public static IEnumerable<IReadOnlyList<BotChatThread>> AllSubjects => Subjects.Concat([s_winterHolidays, s_newYear, s_halloween]);

    /// <summary>Said now and then by a bot that has nothing to do with the topic, whatever the topic is</summary>
    public static readonly IReadOnlyList<string> Bystander =
    [
        "what did i just walk into", "this chat is [something else|a gift|why i play]", "i log in for this", "[anyway|so], how about those {mob}", "and we pay for internet",
        "screenshotted", "chat is on fire today", "can we go back to complaining about {zone}", "i leave for five minutes", "who let you people have keyboards",
        "carry on, i am just reading", "lol what", "i understood [none|half] of that", "this belongs in a museum", "my [mom|cat|boss] is reading this over my shoulder",
        "putting that on my gravestone", "i need [context|an adult|more coffee]", "wrong channel but ok", "*takes notes*", "popcorn time"
    ];

    /// <summary>What the bot that started a conversation says after it got answers</summary>
    public static readonly IReadOnlyList<string> Closing =
    [
        "ok fair", "noted", "i regret typing that", "[thanks|cheers], very helpful", "this is why i play solo", "you people are [the worst|the best|unwell]", "never change",
        "ok back to [work|the {mob}|questing]", "i expected nothing and got it", "lmao ok", "ok {name} gets it", "{name} is right and i hate that", "wow {name}", "ok ok",
        "muting myself now", "that went well", "good talk", "[true|real]", "i knew i could count on you", "we never had this conversation"
    ];

    /// <summary>Muttered out loud with a player near, about anything but the quest</summary>
    public static readonly IReadOnlyList<string> Mutter =
    [
        "did i [lock the door|turn off the stove|feed the cat]", "is that my phone", "i could really go for [pizza|noodles|a nap|soup|fries]", "why is it so [cold|hot|loud] in here",
        "five minutes until the [pizza|laundry|meeting]", "i have [work|school|an exam|the dentist] tomorrow", "{day} already. how", "today is such a {day}", "my chair squeaks louder than the {mob}",
        "brb [door|cat|phone|kettle]", "back. what did i miss", "my coffee went cold [again|two quests ago]", "hydrate, everyone", "posture check", "blink. you forgot to blink",
        "i should call my [mom|brother|bank]", "note to self, buy [milk|batteries|more socks]", "i am [labor|herb|walk|snack]maxxing", "mogged by a tree. fine", "the {mob} is unbothered. moisturized. in its lane",
        "that one is going in the group chat", "low battery. me, not the phone", "what was i doing", "i had a point, it is gone", "ok who put a hill here", "nice cloud",
        "that rock has seen things", "this tree and me go way back", "i would live in that house", "do not talk to me until i had my [coffee|loot|second coffee]",
        "today i learned nothing. perfect", "my fortune cookie said avoid {zone}", "one tab open and it is still too many", "somewhere my inbox is filling up", "that is a tomorrow problem",
        "legally i am still [working|asleep|at the gym]", "my horoscope said buy a boat", "is it [lunch|dinner|bedtime] yet", "i was told there would be snacks", "why do i hear boss music",
        "you ever just look at {zone} and go hm", "inner peace. outer {mob}", "loading personality, please wait", "i was normal before this game", "someone is [grilling|baking|frying] outside, i can smell it",
        "manifesting [bag space|a good drop|a chair]", "the vibes are [immaculate|off|under maintenance] today", "if anyone asks, i was never here", "humming the vendor music again", "ok brain, we talked about this"
    ];

    /// <summary>
    /// The holiday table that fits a day, or null on the rest of the days
    /// </summary>
    public static IReadOnlyList<BotChatThread> Seasonal(DateTime date) => (date.Month, date.Day) switch
    {
        (12, >= 30) or (1, <= 6) => s_newYear,
        (12, >= 12) => s_winterHolidays,
        (10, >= 20) => s_halloween,
        _ => null
    };

    /// <summary>
    /// Picks what a conversation is about, the given table or one of the subjects here
    /// </summary>
    /// <param name="aboutTheGame">What is used when the talk stays with the game</param>
    /// <param name="offTopicPercent">How often it does not</param>
    /// <param name="skip">Subjects that were just talked about</param>
    public static IReadOnlyList<BotChatThread> PickSubject(IReadOnlyList<BotChatThread> aboutTheGame, int offTopicPercent, DateTime date,
        Random random, Func<IReadOnlyList<BotChatThread>, bool> skip = null)
    {
        if (random.Next(100) >= offTopicPercent)
            return aboutTheGame;

        var seasonal = Seasonal(date);
        var subjects = seasonal == null ? Subjects : [.. Subjects, seasonal];
        foreach (var subject in BotChatLines.Shuffled(subjects, random))
        {
            if (skip == null || !skip(subject))
                return subject;
        }

        return aboutTheGame;
    }
}
