namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// A moment in an arrest, a trial or a jail sentence that bots have something to say about in faction chat
/// </summary>
public enum BotTrialChat
{
    /// <summary>The bot itself was just arrested</summary>
    Arrested,

    /// <summary>Someone's trial is looking for jurors</summary>
    TrialCalled,

    /// <summary>Someone's trial began</summary>
    TrialStarted,

    /// <summary>The jury is voting on someone</summary>
    Voting,

    /// <summary>The bot is a juror and has voted</summary>
    JurorVoted,

    /// <summary>Someone was found guilty</summary>
    Guilty,

    /// <summary>Someone pleaded guilty and skipped the trial</summary>
    Pleaded,

    /// <summary>Someone was let go</summary>
    NotGuilty,

    /// <summary>The bot itself was sent to jail</summary>
    Jailed,

    /// <summary>The bot itself is sitting in jail</summary>
    JailTime,

    /// <summary>The bot itself got out of jail</summary>
    Released,

    /// <summary>The bot itself was let go by the jury</summary>
    Acquitted
}

/// <summary>
/// What bots say in faction chat about trials and jail. {name} is the defendant, {minutes} the sentence.
/// </summary>
public static class BotJusticeLines
{
    /// <summary>
    /// What a trial that reached a step is to someone watching from outside
    /// </summary>
    /// <param name="jailed">Whether the defendant ended up a prisoner, only looked at when the trial has ended</param>
    /// <returns>Null for a step nobody talks about</returns>
    public static BotTrialChat? BystanderMoment(Crime.TrialStep step, bool jailed)
    {
        return step switch
        {
            Crime.TrialStep.AwaitingJurySummons => BotTrialChat.TrialCalled,
            Crime.TrialStep.ConfirmCriminalRecord => BotTrialChat.TrialStarted,
            Crime.TrialStep.JuryVerdict => BotTrialChat.Voting,
            Crime.TrialStep.PleadGuilty => BotTrialChat.Pleaded,
            Crime.TrialStep.EndTrial => jailed ? BotTrialChat.Guilty : BotTrialChat.NotGuilty,
            _ => null
        };
    }

    /// <summary>
    /// Whether one more bot may shout about a moment of a trial
    /// </summary>
    public static bool MayChime(int roll, int percent, int saidSoFar, int maxLines)
    {
        return roll < percent && saidSoFar < maxLines;
    }

    public static readonly IReadOnlyDictionary<BotTrialChat, IReadOnlyList<string>> Lines = new Dictionary<BotTrialChat, IReadOnlyList<string>>
    {
        [BotTrialChat.Arrested] =
        [
            "i was framed", "it was ONE potato", "i didnt do it", "wow. arrested. cool", "who snitched", "not guilty btw",
            "jury pls be nice", "i can explain", "those footprints could be anyones", "this is a misunderstanding",
            "i want a lawyer", "ok who reported me", "free me", "i was just holding it for a friend",
            "they got me", "innocent until proven guilty right? right??", "it was self defense", "the cow was already like that",
            "im innocent", "IM INNOCENT", "innocent i swear", "i am an innocent farmer", "say innocent in chat pls", "jury, innocent, please"
        ],
        [BotTrialChat.TrialCalled] =
        [
            "trial for {name}, jury get in there", "{name} got caught lol", "ooh {name} is going to court", "jury duty anyone? {name} is up",
            "someone get on that jury and lock {name} up", "{name} on trial, this should be good", "lol {name} got arrested",
            "free {name}", "who is {name} and what did they do", "court is open, {name} in the dock", "{name} again? lmao",
            "popcorn time, {name} is on trial", "not {name} getting arrested again", "{name} is innocent, calling it now",
            "innocent until proven guilty", "no way {name} did it", "jury go easy, {name} is a good one", "INNOCENT. get in there and vote it"
        ],
        [BotTrialChat.TrialStarted] =
        [
            "GUILTY", "guilty!", "GUILTY!!", "free {name}", "FREE {name}", "lock em up", "innocent", "INNOCENT", "guilty guilty guilty",
            "max sentence", "{name} did nothing wrong", "throw away the key", "hang em", "guilty obviously", "look at that record lol",
            "{name} is innocent i was there", "let {name} go", "justice for {name}", "send {name} to the mines", "GUILTY AS CHARGED",
            "not guilty!", "burn the witch", "objection", "OBJECTION!", "order in the court", "the potato had it coming",
            "INNOCENT!", "INNOCENT!!", "innocent!", "innocent innocent innocent", "NOT GUILTY", "{name} is innocent", "{name} IS INNOCENT",
            "innocent, look at that face", "that evidence is fake", "{name} was with me the whole time", "framed", "{name} was framed",
            "those arent even {name}s footprints", "drop the charges", "case dismissed", "innocent and you all know it",
            "i know {name}, wouldnt hurt a fly", "this is a witch hunt", "let {name} go home"
        ],
        [BotTrialChat.Voting] =
        [
            "GUILTY", "GUILTY!", "guilty", "max time", "give {name} the max", "innocent!", "not guilty", "FREE {name}", "jury do the right thing",
            "500 minutes", "life sentence", "let them walk", "vote guilty", "vote innocent", "come on jury", "no mercy",
            "have mercy on {name}", "jail jail jail", "JAIL", "to the dungeon with {name}", "guilty and its not close",
            "{name} is clearly guilty look at them", "jury is bought", "rigged",
            "INNOCENT", "INNOCENT!", "innocent", "vote innocent or else", "NOT GUILTY", "not guilty not guilty not guilty",
            "{name} is innocent", "jury say innocent", "innocent, easy vote", "let {name} walk", "zero minutes", "set {name} free",
            "innocent!! dont you dare", "mercy", "{name} has suffered enough", "acquit", "ACQUIT"
        ],
        [BotTrialChat.JurorVoted] =
        [
            "voted", "voted guilty, obviously", "i voted innocent dont @ me", "guilty. next", "justice has been served", "max sentence from me",
            "sorry {name}", "nothing personal {name}", "i gave {name} a break", "that record was something", "jury duty done",
            "i let {name} off easy", "you did this to yourself {name}", "easiest vote of my life", "voted innocent",
            "innocent from me", "i said innocent, the rest of you are heartless", "{name} looked innocent to me", "innocent. no notes"
        ],
        [BotTrialChat.Guilty] =
        [
            "{minutes} minutes lol", "{name} got {minutes} min", "LOL {minutes} minutes", "rip {name}", "see you in {minutes} minutes {name}",
            "deserved", "justice", "enjoy jail {name}", "{minutes} min for that? harsh", "only {minutes} minutes? jury is soft",
            "bye {name}", "dont drop the soap {name}", "GUILTY", "called it", "free {name}", "{name} did nothing wrong", "gg {name}",
            "have fun playing soccer {name}", "o7 {name}", "crime doesnt pay", "should have been more", "press F for {name}", "F",
            "{name} was innocent", "INNOCENT. this is wrong", "they jailed an innocent", "{name} was framed", "justice for {name}",
            "{minutes} minutes for an innocent, shame", "jury got it wrong", "innocent people in jail, great server", "appeal it {name}"
        ],
        [BotTrialChat.Pleaded] =
        [
            "{name} pleaded guilty lol", "{name} didnt even try", "straight to jail", "no trial? boring", "{name} took the deal",
            "coward {name}, i wanted a trial", "{name} knew", "at least {name} is honest", "rip {name}", "that was quick"
        ],
        [BotTrialChat.NotGuilty] =
        [
            "{name} walks!", "not guilty?? rigged", "jury is bought", "WHAT", "justice system is a joke", "told you {name} was innocent",
            "free at last", "gz {name}", "they let {name} go lmao", "how", "{name} bribed the jury", "nice one jury", "innocent!",
            "{name} got away with it", "unbelievable", "based jury",
            "INNOCENT!", "innocent, as it should be", "knew {name} was innocent", "justice!", "the jury got it right", "{name} is free",
            "innocent all along", "never doubted {name}", "NOT GUILTY lets gooo", "good jury", "welcome back {name}"
        ],
        [BotTrialChat.Jailed] =
        [
            "{minutes} minutes. great", "{minutes} min in jail, see you all later", "well. jail it is", "worth it", "i regret nothing",
            "anyone want to play soccer", "brb jail", "afk {minutes} minutes i guess", "the jury was rigged", "this is injustice",
            "i'll be back", "{minutes} minutes for a few crops, wow", "someone send snacks", "tell my family i love them",
            "ok who voted guilty", "dont wait up", "at least the food is free", "i was innocent", "INNOCENT and they jailed me anyway",
            "an innocent in jail, remember this"
        ],
        [BotTrialChat.JailTime] =
        [
            "still in jail", "how long is {minutes} minutes anyway", "jail is boring", "anyone in jail want to play ball",
            "digging a tunnel brb", "this cell is actually kind of nice", "let me ouuuut", "free me", "is anyone coming to visit",
            "i can see the sky from here", "the guard keeps looking at me", "made a friend in here. its a rat", "doing my time",
            "never stealing again. probably", "who else is in here", "i have so many regrets. not really",
            "still innocent btw", "innocent people dont belong in here", "everyone in here says theyre innocent. i actually am"
        ],
        [BotTrialChat.Released] =
        [
            "im out", "FREE", "freedom!", "back on the streets", "served my time", "im a changed person", "what did i miss",
            "never again", "ok where were we", "jail wasnt even that bad", "i learned nothing", "free at last",
            "anyone seen my crops", "back. dont ask"
        ],
        [BotTrialChat.Acquitted] =
        [
            "not guilty!!", "told you i was innocent", "thank you jury", "justice works", "ha", "i walk", "jury knew",
            "never in doubt", "love you jury", "see? framed", "back to work then", "the system works",
            "INNOCENT", "innocent!", "innocent, like i said", "innocent and free", "an innocent walks"
        ]
    };
}
