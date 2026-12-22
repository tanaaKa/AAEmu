using AAEmu.Game.Models.Game.Bots;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotKnowledgeRulesTests
{
    [Test]
    [Arguments("where is the Blacksmith?", BotQuestionHint.Any, "the blacksmith")]
    [Arguments("Where's Sergeant Eckhart at", BotQuestionHint.Any, "sergeant eckhart at")]
    [Arguments("hey does anyone know where can i find wolves please", BotQuestionHint.Any, "wolves please")]
    [Arguments("what drops Wolf Pelt?", BotQuestionHint.Item, "wolf pelt")]
    [Arguments("where do i get some iron ore", BotQuestionHint.Item, "some iron ore")]
    [Arguments("who gives the quest A Fresh Start?", BotQuestionHint.Quest, "a fresh start")]
    [Arguments("where do i get the quest Lost Lamb", BotQuestionHint.Quest, "lost lamb")]
    [Arguments("where is the quest lost lamb", BotQuestionHint.Quest, "lost lamb")]
    public async Task TryParse_Question_GivesHintAndSubject(string message, BotQuestionHint hint, string subject)
    {
        var parsed = BotKnowledgeRules.TryParse(message, out var actualHint, out var actualSubject);

        await Assert.That(parsed).IsTrue();
        await Assert.That(actualHint).IsEqualTo(hint);
        await Assert.That(actualSubject).IsEqualTo(subject);
    }

    [Test]
    [Arguments("hi all")]
    [Arguments("where is")]
    [Arguments("where is the?")]
    [Arguments("nowhere is safe")]
    [Arguments("")]
    public async Task TryParse_NotAQuestionAboutAThing_IsRefused(string message)
    {
        await Assert.That(BotKnowledgeRules.TryParse(message, out _, out _)).IsFalse();
    }

    [Test]
    public async Task Normalize_PunctuationAndCapitals_AreDropped()
    {
        await Assert.That(BotKnowledgeRules.Normalize("  Wolf's  Den! ")).IsEqualTo("wolfs den");
    }

    [Test]
    public async Task TryFind_ExactPluralAndPartialNames_FindTheSameEntry()
    {
        var index = new BotNameIndex();
        index.Add("Gray Wolf", 1);
        index.Add("Gray Wolf", 2);
        index.Add("Gray Wolf Pack Leader", 3);
        index.Add("Blacksmith Hammer", 4);

        await Assert.That(index.TryFind("gray wolf", out var display, out var ids)).IsTrue();
        await Assert.That(display).IsEqualTo("Gray Wolf");
        await Assert.That(ids.Count).IsEqualTo(2);

        await Assert.That(index.TryFind("Gray Wolves", out _, out _)).IsFalse();
        await Assert.That(index.TryFind("gray wolfs", out display, out _)).IsTrue();
        await Assert.That(display).IsEqualTo("Gray Wolf");

        // Part of a name gives the shortest name that holds it as whole words
        await Assert.That(index.TryFind("wolf", out display, out _)).IsTrue();
        await Assert.That(display).IsEqualTo("Gray Wolf");
        await Assert.That(index.TryFind("pack leader", out display, out _)).IsTrue();
        await Assert.That(display).IsEqualTo("Gray Wolf Pack Leader");
    }

    [Test]
    public async Task TryFind_SmallWordsAroundTheName_AreOnlyDroppedWhenNeeded()
    {
        var index = new BotNameIndex();
        index.Add("A Fresh Start", 1);
        index.Add("Blacksmith", 2);

        await Assert.That(index.TryFind("a fresh start", out var display, out _)).IsTrue();
        await Assert.That(display).IsEqualTo("A Fresh Start");
        await Assert.That(index.TryFind("the blacksmith at", out display, out _)).IsTrue();
        await Assert.That(display).IsEqualTo("Blacksmith");
    }

    [Test]
    public async Task TryFind_PartOfAWordOrTooShort_FindsNothing()
    {
        var index = new BotNameIndex();
        index.Add("Blacksmith Hammer", 1);
        index.Add("Iron Ore", 2);

        await Assert.That(index.TryFind("smith", out _, out _)).IsFalse();
        await Assert.That(index.TryFind("ore", out _, out _)).IsFalse();
        await Assert.That(index.TryFind("dragon", out _, out _)).IsFalse();
    }

    [Test]
    [Arguments(100f, 0f, "east")]
    [Arguments(0f, 100f, "north")]
    [Arguments(-100f, 0f, "west")]
    [Arguments(0f, -100f, "south")]
    [Arguments(100f, 100f, "north-east")]
    [Arguments(-100f, -100f, "south-west")]
    public async Task Direction_Offset_GivesCompassPoint(float x, float y, string expected)
    {
        await Assert.That(BotKnowledgeRules.Direction(new JVector(0, 0, 0), new JVector(x, y, 0))).IsEqualTo(expected);
    }

    [Test]
    public async Task DescribePlace_NearFarAndOtherZone_ReadNaturally()
    {
        var from = new JVector(1000, 1000, 0);

        await Assert.That(BotKnowledgeRules.DescribePlace(from, new JVector(1010, 1005, 0), "")).IsEqualTo("right next to you");
        await Assert.That(BotKnowledgeRules.DescribePlace(from, new JVector(1000, 1244, 0), "")).IsEqualTo("about 240 m north of you");
        await Assert.That(BotKnowledgeRules.DescribePlace(from, new JVector(3500, 1000, 0), "Solzreed Peninsula"))
            .IsEqualTo("in Solzreed Peninsula, about 2.5 km east of you");
    }

    [Test]
    public async Task JoinNames_OneTwoThree_UsesCommasAndAnd()
    {
        await Assert.That(BotKnowledgeRules.JoinNames(["A"])).IsEqualTo("A");
        await Assert.That(BotKnowledgeRules.JoinNames(["A", "B"])).IsEqualTo("A and B");
        await Assert.That(BotKnowledgeRules.JoinNames(["A", "B", "C"])).IsEqualTo("A, B and C");
    }
}
