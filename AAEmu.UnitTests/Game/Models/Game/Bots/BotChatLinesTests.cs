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

    [Test]
    public async Task Lines_AllTables_UseOnlyKnownSlots()
    {
        var slots = new Dictionary<string, string>
        {
            ["level"] = "1", ["zone"] = "z", ["quest"] = "q", ["mob"] = "m", ["name"] = "n",
            ["class"] = "c", ["item"] = "i", ["price"] = "p"
        };
        var all = BotChatLines.World.Concat(BotChatLines.Zone).SelectMany(thread => thread.Answers.Prepend(thread.Opener))
            .Concat(BotChatLines.Ambient).Concat(BotChatLines.Greet).Concat(BotChatLines.LevelUpLocal)
            .Concat(BotChatLines.LevelUpWorld).Concat(BotChatLines.QuestDone).Concat(BotChatLines.Died)
            .Concat(BotChatLines.KillTaunt).Concat(BotChatLines.WhisperFallback).Concat(BotChatLines.Replies.Values.SelectMany(lines => lines))
            .Concat(BotChatLines.Events.Values.SelectMany(lines => lines));

        foreach (var line in all)
            await Assert.That(BotChatLines.TryFill(line, slots, out _)).IsTrue();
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
