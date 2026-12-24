using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.World.Zones;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotWorldNewsTests
{
    /// <summary>What is known for sure when something happens, a name such as Crimson Rift is not always there</summary>
    private static Dictionary<string, string> FactsOf(BotWorldEvent what)
    {
        var facts = new Dictionary<string, string> { ["zone"] = "Ynystere" };
        string[] more = what switch
        {
            BotWorldEvent.RiftSoon => ["event", "level", "minutes"],
            BotWorldEvent.RiftWave => ["event", "level", "wave"],
            BotWorldEvent.RiftOpen or BotWorldEvent.RiftWon or BotWorldEvent.RiftClosed => ["event", "level"],
            BotWorldEvent.ZoneConflict or BotWorldEvent.ZoneWar or BotWorldEvent.ZonePeace => ["minutes"],
            BotWorldEvent.BossDown or BotWorldEvent.BossBack => ["event"],
            BotWorldEvent.PvpDeath or BotWorldEvent.PvpEnemy or BotWorldEvent.PvpHero => ["hero", "kills"],
            BotWorldEvent.PvpFight => ["kills"],
            _ => []
        };
        foreach (var key in more)
            facts[key] = "7";
        return facts;
    }

    [Test]
    public async Task News_EveryEvent_HasSeveralConversationsForWhatIsKnown()
    {
        foreach (var what in Enum.GetValues<BotWorldEvent>())
        {
            var usable = BotWorldEventLines.News[what].Count(thread => BotChatLines.TryFill(BotChatLines.Expand(thread.Opener, new Random(1)), FactsOf(what), out _));
            await Assert.That(usable).IsGreaterThanOrEqualTo(4);
        }

        foreach (var (what, threads) in BotWorldEventLines.Here)
            await Assert.That(threads.All(thread => BotChatLines.TryFill(BotChatLines.Expand(thread.Opener, new Random(1)), FactsOf(what), out _))).IsTrue();
    }

    [Test]
    public async Task News_EveryConversation_HasAnAnswerThatAlwaysFits()
    {
        foreach (var threads in BotWorldEventLines.All)
        {
            foreach (var thread in threads)
                await Assert.That(BotChatLines.PickAnswers(thread, new Dictionary<string, string>(), new Random(2)).Count).IsGreaterThanOrEqualTo(1);
        }
    }

    [Test]
    public async Task Talk_NothingGoesOn_NeedsNoFactsOfAnEvent()
    {
        var slots = new Dictionary<string, string> { ["zone"] = "Ynystere", ["class"] = "archery" };

        foreach (var line in BotWorldEventLines.Talk.SelectMany(thread => thread.Answers.Prepend(thread.Opener)))
            await Assert.That(BotChatLines.TryFill(BotChatLines.Expand(line, new Random(3)), slots, out _)).IsTrue();
    }

    [Test]
    [Arguments(ZoneConflictType.Tension, ZoneConflictType.Danger, BotWorldEvent.ZoneTrouble)]
    [Arguments(ZoneConflictType.Crisis, ZoneConflictType.Conflict, BotWorldEvent.ZoneConflict)]
    [Arguments(ZoneConflictType.Conflict, ZoneConflictType.War, BotWorldEvent.ZoneWar)]
    [Arguments(ZoneConflictType.War, ZoneConflictType.Peace, BotWorldEvent.ZonePeace)]
    [Arguments(ZoneConflictType.War, ZoneConflictType.Conflict, BotWorldEvent.ZoneConflict)]
    [Arguments(ZoneConflictType.Peace, ZoneConflictType.Tension, null)]
    [Arguments(ZoneConflictType.War, ZoneConflictType.War, null)]
    public async Task ZoneMoment_StateChange_GivesWhatPeopleTalkAbout(ZoneConflictType before, ZoneConflictType now, BotWorldEvent? expected)
    {
        await Assert.That(BotWorldNewsRules.ZoneMoment(before, now)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(0.5f, 5)]
    [Arguments(0.21f, 2)]
    [Arguments(0.05f, null)]
    [Arguments(0.9f, null)]
    [Arguments(23.9f, null)]
    public async Task MinutesUntil_HoursOfTheGame_GivesRealMinutesOnlyShortlyBefore(float hours, int? expected)
    {
        await Assert.That(BotWorldNewsRules.MinutesUntil(hours)).IsEqualTo(expected);
    }

    [Test]
    public async Task AddRiftNames_Title_FillsOnlyItsOwnName()
    {
        var crimson = new Dictionary<string, string>();
        BotWorldNewsRules.AddRiftNames(crimson, "Crimson Rift");
        var other = new Dictionary<string, string>();
        BotWorldNewsRules.AddRiftNames(other, "Clockwork Rebellion");

        await Assert.That(crimson.Keys.Single()).IsEqualTo("crimson");
        await Assert.That(other.Count).IsEqualTo(0);
    }

    [Test]
    public async Task KillBoard_ThirdKill_NamesTheKillerOnceInAWhile()
    {
        var board = new BotKillBoard();
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        var told = Enumerable.Range(0, 5).Select(i => board.Add(7, (uint)(20 + i), now.AddSeconds(i * 30)).ByKiller).ToList();

        await Assert.That(told.SequenceEqual([0, 0, 3, 0, 0])).IsTrue();
        await Assert.That(board.Add(7, 40, now.AddMinutes(30)).ByKiller).IsEqualTo(0);
    }

    [Test]
    public async Task KillBoard_KillsByDifferentPlayersInOneZone_MakeAFight()
    {
        var board = new BotKillBoard();
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        var told = Enumerable.Range(0, 5).Select(i => board.Add((uint)i + 1, 20, now.AddSeconds(i * 30))).ToList();

        await Assert.That(told.Select(entry => entry.InZone).SequenceEqual([0, 0, 0, 4, 0])).IsTrue();
        await Assert.That(told.All(entry => entry.ByKiller == 0)).IsTrue();
    }

    [Test]
    public async Task KillBoard_KillsLongApart_AreNotCountedTogether()
    {
        var board = new BotKillBoard();
        var now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        var told = Enumerable.Range(0, 6).Select(i => board.Add(7, 20, now.AddMinutes(i * 6))).ToList();

        await Assert.That(told.All(entry => entry is (0, 0))).IsTrue();
    }

    [Test]
    public async Task OrTalk_Percent_SwapsOnlyTalkAboutTheGame()
    {
        var random = new Random(6);
        var offTopic = BotChatTopicLines.Subjects[0];

        await Assert.That(BotWorldEventLines.OrTalk(BotChatLines.World, BotChatLines.World, 100, random)).IsSameReferenceAs(BotWorldEventLines.Talk);
        await Assert.That(BotWorldEventLines.OrTalk(BotChatLines.World, BotChatLines.World, 0, random)).IsSameReferenceAs(BotChatLines.World);
        await Assert.That(BotWorldEventLines.OrTalk(offTopic, BotChatLines.World, 100, random)).IsSameReferenceAs(offTopic);
    }
}
