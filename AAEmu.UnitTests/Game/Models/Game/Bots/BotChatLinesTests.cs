using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotChatLinesTests
{
    [Test]
    [Arguments("hi all", BotChatTopic.Greeting)]
    [Arguments("o/", BotChatTopic.Greeting)]
    [Arguments("Hey, anyone know where the vendor is?", BotChatTopic.Question)]
    [Arguments("lfg for the cave quest", BotChatTopic.Group)]
    [Arguments("are you a bot?", BotChatTopic.BotAccusation)]
    [Arguments("WTS iron ore, anyone?", BotChatTopic.None)]
    [Arguments("ding!", BotChatTopic.Cheer)]
    [Arguments("thx", BotChatTopic.Thanks)]
    [Arguments("cya later", BotChatTopic.Farewell)]
    [Arguments("lol", BotChatTopic.Laugh)]
    [Arguments("this is a sentence about nothing", BotChatTopic.None)]
    [Arguments("", BotChatTopic.None)]
    public async Task Classify_PlayerLine_GivesTopic(string message, BotChatTopic expected)
    {
        await Assert.That(BotChatLines.Classify(message)).IsEqualTo(expected);
    }

    [Test]
    public async Task Classify_WordInsideAnotherWord_IsNotMatched()
    {
        // "bottle" holds "bot" and "this" holds "hi"
        await Assert.That(BotChatLines.Classify("this bottle is empty")).IsEqualTo(BotChatTopic.None);
    }

    [Test]
    public async Task TryFill_AllSlotsKnown_FillsThem()
    {
        var slots = new Dictionary<string, string> { ["level"] = "12", ["zone"] = "Solzreed" };

        var filled = BotChatLines.TryFill("level {level} in {zone}, {level}!", slots, out var text);

        await Assert.That(filled).IsTrue();
        await Assert.That(text).IsEqualTo("level 12 in Solzreed, 12!");
    }

    [Test]
    public async Task TryFill_SlotWithoutValue_IsRefused()
    {
        var slots = new Dictionary<string, string> { ["level"] = "12", ["zone"] = "" };

        await Assert.That(BotChatLines.TryFill("nice day in {zone}", slots, out _)).IsFalse();
        await Assert.That(BotChatLines.TryFill("anyone doing {quest}", slots, out _)).IsFalse();
    }

    [Test]
    public async Task Pick_SomeLinesNeedMissingSlots_PicksOneThatFits()
    {
        string[] lines = ["{zone} is nice", "hello", "{quest} is hard"];
        var slots = new Dictionary<string, string>();

        for (var seed = 0; seed < 20; seed++)
            await Assert.That(BotChatLines.Pick(lines, slots, new Random(seed))).IsEqualTo("hello");
    }

    [Test]
    public async Task Pick_EveryLineSaidRecently_GivesNothing()
    {
        string[] lines = ["a", "b"];

        await Assert.That(BotChatLines.Pick(lines, null, new Random(1), _ => true)).IsNull();
    }

    private static readonly Dictionary<string, string> s_everySlot = new()
    {
        ["level"] = "1", ["zone"] = "z", ["quest"] = "q", ["mob"] = "m", ["name"] = "n",
        ["class"] = "c", ["item"] = "i", ["price"] = "p", ["day"] = "d",
        ["event"] = "e", ["minutes"] = "5", ["wave"] = "3", ["hero"] = "h", ["kills"] = "4", ["crimson"] = "r", ["ghast"] = "g"
    };

    private static IEnumerable<IReadOnlyList<BotChatThread>> AllThreads => BotChatTopicLines.AllSubjects.Append(BotChatLines.World).Append(BotChatLines.Zone).Concat(BotWorldEventLines.All);

    /// <summary>
    /// Every sentence a line can turn into
    /// </summary>
    private static IEnumerable<string> Variants(string line)
    {
        var start = line.IndexOf('[');
        if (start < 0)
            return [line];

        var end = line.IndexOf(']', start);
        return line[(start + 1)..end].Split('|').SelectMany(option => Variants(line[..start] + option + line[(end + 1)..]));
    }

    [Test]
    public async Task Lines_AllTables_UseOnlyKnownSlots()
    {
        var all = AllThreads.SelectMany(threads => threads).SelectMany(thread => thread.Answers.Prepend(thread.Opener))
            .Concat(BotWorldEventLines.WarMutter).Concat(BotWorldEventLines.RiftMutter)
            .Concat(BotChatTopicLines.Mutter).Concat(BotChatTopicLines.Bystander).Concat(BotChatTopicLines.Closing)
            .Concat(BotChatLines.Ambient).Concat(BotChatLines.Greet).Concat(BotChatLines.LevelUpLocal)
            .Concat(BotChatLines.LevelUpWorld).Concat(BotChatLines.QuestDone).Concat(BotChatLines.Died)
            .Concat(BotChatLines.KillTaunt).Concat(BotChatLines.WhisperFallback).Concat(BotChatLines.Replies.Values.SelectMany(lines => lines))
            .Concat(BotChatLines.Events.Values.SelectMany(lines => lines));

        foreach (var line in all.SelectMany(Variants))
        {
            await Assert.That(BotChatLines.TryFill(line, s_everySlot, out var text)).IsTrue();
            await Assert.That(string.IsNullOrWhiteSpace(text)).IsFalse();
            await Assert.That(text.Trim() == text && !text.Contains("  ")).IsTrue();
            await Assert.That(text.All(c => c is >= ' ' and <= '~') && text.IndexOfAny(['[', ']', '|']) < 0).IsTrue();
            await Assert.That(text.Length).IsLessThanOrEqualTo(150);
        }
    }

    [Test]
    public async Task Lines_AnyTable_HoldsNoLineTwice()
    {
        foreach (var threads in AllThreads)
            await Assert.That(threads.Select(thread => thread.Opener).Distinct().Count()).IsEqualTo(threads.Count);

        IReadOnlyList<string>[] tables =
        [
            BotChatLines.Ambient, BotChatLines.Greet, BotChatLines.KillTaunt, BotChatLines.Died, BotChatLines.QuestDone, BotChatLines.LevelUpLocal,
            BotChatLines.LevelUpWorld, BotChatLines.WhisperFallback, BotChatTopicLines.Mutter, BotChatTopicLines.Bystander, BotChatTopicLines.Closing,
            BotWorldEventLines.WarMutter, BotWorldEventLines.RiftMutter
        ];
        foreach (var table in tables)
            await Assert.That(table.Distinct().Count()).IsEqualTo(table.Count);
    }

    [Test]
    public async Task Expand_LineWithChoices_TakesOneOfEach()
    {
        var random = new Random(5);
        var seen = Enumerable.Range(0, 200).Select(_ => BotChatLines.Expand("[a|b] and [c|d {mob}]", random)).ToHashSet();

        await Assert.That(seen.SetEquals(["a and c", "a and d {mob}", "b and c", "b and d {mob}"])).IsTrue();
        await Assert.That(BotChatLines.Expand("no choice here", random)).IsEqualTo("no choice here");
        await Assert.That(BotChatLines.Expand("open [a|b", random)).IsEqualTo("open [a|b");
    }

    [Test]
    public async Task Pick_UnusableLinesBeforeAnother_DoNotMakeItMoreLikely()
    {
        // The line behind the ones that can not be filled used to get their share as well
        string[] lines = ["a", "{x}", "{x}", "{x}", "{x}", "{x}", "{x}", "{x}", "{x}", "b"];
        var random = new Random(11);
        var picked = Enumerable.Range(0, 4000).Count(_ => BotChatLines.Pick(lines, null, random) == "b");

        await Assert.That(picked).IsBetween(1800, 2200);
    }

    [Test]
    public async Task PickFresh_ManyPicks_ComesBackOnlyAfterHalfOfTheTable()
    {
        var lines = Enumerable.Range(0, 20).Select(i => $"line {i}").ToArray();
        var memory = new BotChatMemory();
        var random = new Random(4);
        var said = Enumerable.Range(0, 300).Select(_ => BotChatLines.PickFresh(lines, null, random, memory)).ToList();

        for (var i = 0; i < said.Count; i++)
            await Assert.That(said.Skip(i + 1).Take(10).Contains(said[i])).IsFalse();
        await Assert.That(said.Distinct().Count()).IsEqualTo(20);
    }

    [Test]
    public async Task PickFresh_OnlyUsedLinesFit_TakesOneOfThem()
    {
        string[] lines = ["hello", "{x}", "{x} too", "{x} three"];
        var memory = new BotChatMemory();

        for (var i = 0; i < 5; i++)
            await Assert.That(BotChatLines.PickFresh(lines, null, new Random(i), memory)).IsEqualTo("hello");
    }

    [Test]
    public async Task PickThread_SameOpenerWithOtherValues_CountsAsUsed()
    {
        BotChatThread[] threads = [new("level {level}", "gz"), new("hi", "hey")];

        for (var seed = 0; seed < 10; seed++)
        {
            var before = new BotChatMemory();
            before.Remember(threads, "level {level}", threads.Length);
            BotChatLines.PickThread(threads, new Dictionary<string, string> { ["level"] = seed.ToString() }, new Random(seed), before, out var opener);
            await Assert.That(opener).IsEqualTo("hi");
        }
    }

    [Test]
    public async Task PickAnswers_AnswersWithSlots_AreFilledLikeTheOpener()
    {
        // Bots used to say the slot itself, "the {mob} disagree"
        var thread = new BotChatThread("fear me", "the {mob} disagree", "nice try {name}", "not in {zone}");
        var slots = new Dictionary<string, string> { ["mob"] = "Gray Wolf", ["name"] = "Mirabel" };

        for (var seed = 0; seed < 50; seed++)
        {
            var answers = BotChatLines.PickAnswers(thread, slots, new Random(seed));
            await Assert.That(answers.Count).IsBetween(1, 2);
            await Assert.That(answers.All(answer => answer is "the Gray Wolf disagree" or "nice try Mirabel")).IsTrue();
        }
    }

    [Test]
    [Arguments(12, 24, true)]
    [Arguments(12, 31, true)]
    [Arguments(1, 3, true)]
    [Arguments(10, 31, true)]
    [Arguments(7, 10, false)]
    [Arguments(12, 1, false)]
    public async Task Seasonal_Date_GivesHolidayTalkOnlyAroundHolidays(int month, int day, bool expected)
    {
        await Assert.That(BotChatTopicLines.Seasonal(new DateTime(2026, month, day)) != null).IsEqualTo(expected);
    }

    [Test]
    public async Task PickSubject_OffTopicPercent_DecidesHowOftenTheGameIsLeft()
    {
        var random = new Random(8);
        var date = new DateTime(2026, 7, 10);
        var stays = Enumerable.Range(0, 1000).Count(_ => BotChatTopicLines.PickSubject(BotChatLines.World, 50, date, random) == BotChatLines.World);

        await Assert.That(stays).IsBetween(430, 570);
        await Assert.That(BotChatTopicLines.PickSubject(BotChatLines.World, 0, date, random)).IsSameReferenceAs(BotChatLines.World);
        await Assert.That(BotChatTopicLines.PickSubject(BotChatLines.World, 100, date, random)).IsNotSameReferenceAs(BotChatLines.World);
        await Assert.That(BotChatTopicLines.PickSubject(BotChatLines.World, 100, date, random, _ => true)).IsSameReferenceAs(BotChatLines.World);
    }

    [Test]
    public async Task Events_EveryEvent_HasLinesThatNeedNoName()
    {
        // The other player is not always known, each event needs something to say without a name
        foreach (var what in Enum.GetValues<BotChatEvent>())
        {
            var text = BotChatLines.Pick(BotChatLines.Events[what], new Dictionary<string, string>(), new Random(1));
            await Assert.That(text).IsNotNull();
        }
    }

    [Test]
    [Arguments(7u, 7u, 9u, AAEmu.Game.Models.Game.Duels.DuelDetType.Win, BotChatEvent.DuelWon)]
    [Arguments(7u, 9u, 7u, AAEmu.Game.Models.Game.Duels.DuelDetType.Win, BotChatEvent.DuelLost)]
    [Arguments(7u, 9u, 7u, AAEmu.Game.Models.Game.Duels.DuelDetType.Surrender, BotChatEvent.DuelLost)]
    [Arguments(7u, 7u, 9u, AAEmu.Game.Models.Game.Duels.DuelDetType.Draw, BotChatEvent.DuelDraw)]
    [Arguments(7u, 8u, 9u, AAEmu.Game.Models.Game.Duels.DuelDetType.Win, BotChatEvent.DuelDraw)]
    public async Task DuelOutcome_WinnerNamedFirst_GivesTheBotsSide(uint own, uint first, uint second,
        AAEmu.Game.Models.Game.Duels.DuelDetType result, BotChatEvent expected)
    {
        await Assert.That(BotSocial.DuelOutcome(own, first, second, result)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(40, 0, 40)]
    [Arguments(40, 25, 25)]
    [Arguments(10, 25, 10)]
    public async Task OnlineQuota_RosterAndLimit_GivesHowManyLogIn(int roster, int onlineTarget, int expected)
    {
        await Assert.That(AAEmu.Game.Core.Managers.BotManager.OnlineQuota(roster, onlineTarget)).IsEqualTo(expected);
    }

    [Test]
    public async Task SessionMinutes_AnyLimits_StaysBetweenThem()
    {
        var random = new Random(3);
        for (var i = 0; i < 200; i++)
        {
            var minutes = AAEmu.Game.Core.Managers.BotManager.SessionMinutes(240, 60, random);
            await Assert.That(minutes >= 60 && minutes <= 240).IsTrue();
        }

        await Assert.That(AAEmu.Game.Core.Managers.BotManager.SessionMinutes(0, 0, random)).IsEqualTo(1);
    }

    [Test]
    public async Task StyleOf_SameName_AlwaysGivesTheSameStyle()
    {
        await Assert.That(BotChatLines.StyleOf("Mirabel")).IsEqualTo(BotChatLines.StyleOf("mirabel"));

        var styles = Enumerable.Range(0, 200).Select(i => BotChatLines.StyleOf($"Bot{i}")).Distinct().Count();
        await Assert.That(styles).IsEqualTo(4);
    }

    [Test]
    public async Task ApplyStyle_Proper_AddsCapitalsApostrophesAndFullStop()
    {
        // A random that always rolls high never adds a tail or shouts
        var text = BotChatLines.ApplyStyle("i dont know. maybe its north", BotChatStyle.Proper, new HighRandom());

        await Assert.That(text).IsEqualTo("I don't know. Maybe it's north.");
    }

    [Test]
    public async Task ApplyStyle_OtherStyles_KeepTheWords()
    {
        var random = new HighRandom();

        await Assert.That(BotChatLines.ApplyStyle("where is Gray Wolf?", BotChatStyle.Lowercase, random)).IsEqualTo("where is Gray Wolf?");
        await Assert.That(BotChatLines.ApplyStyle("where is Gray Wolf?", BotChatStyle.Capitalized, random)).IsEqualTo("Where is Gray Wolf?");
        await Assert.That(BotChatLines.ApplyStyle("gg ez", BotChatStyle.Loud, random)).IsEqualTo("Gg ez!");
        await Assert.That(BotChatLines.ApplyStyle("why would you do this", BotChatStyle.Loud, random)).IsEqualTo("Why would you do this?");
        await Assert.That(BotChatLines.ApplyStyle("o7 little one", BotChatStyle.Proper, random)).IsEqualTo("o7 little one.");
    }

    [Test]
    public async Task ApplyStyle_LowRolls_ShoutsShortLines()
    {
        await Assert.That(BotChatLines.ApplyStyle("ding", BotChatStyle.Lowercase, new LowRandom())).IsEqualTo("DING!");
    }

    private sealed class HighRandom : Random
    {
        public override int Next(int maxValue) => maxValue - 1;
    }

    private sealed class LowRandom : Random
    {
        public override int Next(int maxValue) => 0;
    }

    [Test]
    [Arguments(5L, "5c")]
    [Arguments(0L, "1c")]
    [Arguments(3550L, "35s")]
    [Arguments(20000L, "2g")]
    public async Task FormatPrice_AnyAmount_UsesItsLargestCoin(long copper, string expected)
    {
        await Assert.That(BotChatLines.FormatPrice(copper)).IsEqualTo(expected);
    }

    [Test]
    public async Task TryFill_LookingForGroupLine_NeedsTheClass()
    {
        var slots = new Dictionary<string, string> { ["level"] = "23" };
        await Assert.That(BotChatLines.TryFill("LFG {class} {level}.", slots, out _)).IsFalse();

        slots["class"] = BotChatLines.TreeName(AAEmu.Game.Models.Game.Skills.AbilityType.Magic);
        await Assert.That(BotChatLines.TryFill("LFG {class} {level}.", slots, out var text)).IsTrue();
        await Assert.That(text).IsEqualTo("LFG sorcery 23.");
    }
}
