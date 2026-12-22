using System.Text.RegularExpressions;
using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Chat;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotExpeditionsTests
{
    private const uint Nuia = 1;
    private const uint Haranya = 2;

    /// <summary>The first character id from 1 upwards that is, or is not, one of the bots that stay without an expedition</summary>
    private static uint IdThatStaysUnguilded(bool stays, int percent)
    {
        for (uint id = 1; id < 10000; id++)
        {
            if (BotExpeditionsRules.StaysUnguilded(id, percent) == stays)
                return id;
        }

        throw new InvalidOperationException("No such id");
    }

    [Test]
    public async Task GenerateName_ManyRolls_AreTwoWordsTheServerAccepts()
    {
        var rule = new Regex(BotExpeditionsRules.DefaultNamePattern);
        var random = new Random(7);
        for (var i = 0; i < 2000; i++)
        {
            var name = BotExpeditionsRules.GenerateName(random);

            await Assert.That(rule.IsMatch(name)).IsTrue();
            await Assert.That(name.Split(' ').Length).IsEqualTo(2);
            await Assert.That(name.Split(' ').All(word => word.Length > 1 && char.IsUpper(word[0]))).IsTrue();
        }
    }

    [Test]
    public async Task GenerateName_ManyRolls_GivesVariety()
    {
        var random = new Random(11);
        var names = new HashSet<string>();
        for (var i = 0; i < 500; i++)
            names.Add(BotExpeditionsRules.GenerateName(random));

        await Assert.That(names.Count > 350).IsTrue();
        await Assert.That(names.Any(name => name.StartsWith("The ", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task NextName_NameTaken_GivesAnotherOne()
    {
        var first = BotExpeditionsRules.GenerateName(new Random(3));

        // The same seed would give the same name again, in any casing it counts as taken
        var next = BotExpeditionsRules.NextName(new Random(3), [first.ToUpperInvariant()]);

        await Assert.That(next).IsNotNull();
        await Assert.That(string.Equals(next, first, StringComparison.OrdinalIgnoreCase)).IsFalse();
    }

    [Test]
    public async Task NextName_RuleRefusesEverything_GivesNull()
    {
        await Assert.That(BotExpeditionsRules.NextName(new Random(1), [], _ => false)).IsNull();
    }

    [Test]
    public async Task StaysUnguilded_ManyBots_ShareIsAboutTheSetting()
    {
        var staying = 0;
        for (uint id = 1; id <= 10000; id++)
        {
            if (BotExpeditionsRules.StaysUnguilded(id, 30))
                staying++;
        }

        await Assert.That(staying > 2700 && staying < 3300).IsTrue();
        await Assert.That(BotExpeditionsRules.StaysUnguilded(5, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.StaysUnguilded(5, 100)).IsTrue();
    }

    [Test]
    public async Task StaysUnguilded_SameBot_AlwaysTheSameAnswerAndNotTiedToOfficerOrFamily()
    {
        await Assert.That(BotExpeditionsRules.StaysUnguilded(1234, 30)).IsEqualTo(BotExpeditionsRules.StaysUnguilded(1234, 30));

        // The three shares use different numbers, or every officer would also be a family bot
        var same = 0;
        for (uint id = 1; id <= 2000; id++)
        {
            if (BotExpeditionsRules.IsOfficer(id, 50) == BotExpeditionsRules.WantsFamily(id, 50))
                same++;
        }

        await Assert.That(same > 800 && same < 1200).IsTrue();
    }

    [Test]
    public async Task TargetSize_AnyGroup_IsWithinTheLimitsAndVaries()
    {
        var sizes = new HashSet<int>();
        for (uint id = 1; id <= 300; id++)
        {
            var size = BotExpeditionsRules.TargetSize(id, 8, 40);
            await Assert.That(size >= 8 && size <= 40).IsTrue();
            sizes.Add(size);
        }

        await Assert.That(sizes.Count > 20).IsTrue();
        await Assert.That(BotExpeditionsRules.TargetSize(9, 12, 12)).IsEqualTo(12);
        await Assert.That(BotExpeditionsRules.TargetSize(9, 12, 3)).IsEqualTo(12);
    }

    [Test]
    [Arguments(true, true, 5, 5, true)]
    [Arguments(true, true, 1, 9, true)]
    [Arguments(false, true, 8, 9, false)]
    [Arguments(false, false, 4, 4, true)]
    [Arguments(false, false, 3, 4, false)]
    [Arguments(false, false, 0, 0, false)]
    public async Task IsBotExpedition_OwnerAndMembers_TellsWhoRunsIt(bool ownerIsBot, bool ownerIsMember, int botMembers, int members, bool expected)
    {
        await Assert.That(BotExpeditionsRules.IsBotExpedition(ownerIsBot, ownerIsMember, botMembers, members)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(3, 4, 8, 5, 0)]
    [Arguments(3, 5, 8, 5, 1)]
    [Arguments(3, 17, 8, 5, 2)]
    [Arguments(3, 500, 8, 5, 3)]
    [Arguments(0, 500, 8, 5, 0)]
    [Arguments(3, 1, 8, 1, 0)]
    public async Task WantedExpeditions_BotsAvailable_NeverMoreThanTheyCanFill(int configured, int bots, int sizeMin, int partySize, int expected)
    {
        await Assert.That(BotExpeditionsRules.WantedExpeditions(configured, bots, sizeMin, partySize)).IsEqualTo(expected);
    }

    [Test]
    public async Task PickFounders_EnoughBots_RichestFoundsAndLowLevelsStayOut()
    {
        var candidates = new List<BotExpeditionCandidate>
        {
            new(1, 10, 50), new(2, 3, 99999), new(3, 12, 20000), new(4, 5, 0), new(5, 30, 100), new(6, 7, 100), new(7, 8, 100)
        };

        var party = BotExpeditionsRules.PickFounders(candidates, 5, 5);

        await Assert.That(party.Count).IsEqualTo(5);
        await Assert.That(party[0]).IsEqualTo(3u);
        await Assert.That(party.Contains(2u)).IsFalse();
        await Assert.That(party.Distinct().Count()).IsEqualTo(5);
    }

    [Test]
    public async Task PickFounders_TooFewOrPartyTooLarge_GivesNobody()
    {
        var four = Enumerable.Range(1, 4).Select(id => new BotExpeditionCandidate((uint)id, 10, 0)).ToList();
        var many = Enumerable.Range(1, 20).Select(id => new BotExpeditionCandidate((uint)id, 10, 0)).ToList();

        await Assert.That(BotExpeditionsRules.PickFounders(four, 5, 5).Count).IsEqualTo(0);
        await Assert.That(BotExpeditionsRules.PickFounders(many, 6, 5).Count).IsEqualTo(0);

        // The server wants the founder in a party even when it asks for one member
        await Assert.That(BotExpeditionsRules.PickFounders(many, 1, 5).Count).IsEqualTo(2);
    }

    [Test]
    public async Task AssignMembers_TwoFactions_OnlyJoinTheirOwn()
    {
        var bots = new List<(uint, uint)> { (11, Nuia), (12, Haranya), (13, Nuia), (14, Haranya) };
        var expeditions = new List<BotExpeditionSlot> { new(100, Nuia, 5, true), new(200, Haranya, 5, true) };

        var plan = BotExpeditionsRules.AssignMembers(bots, expeditions, 20, 20, 0, 10);

        await Assert.That(plan.Count).IsEqualTo(4);
        await Assert.That(plan.Where(join => join.ExpeditionId == 100).Select(join => join.BotId).OrderBy(id => id).ToArray()).IsEquivalentTo(new uint[] { 11, 13 });
        await Assert.That(plan.Where(join => join.ExpeditionId == 200).Select(join => join.BotId).OrderBy(id => id).ToArray()).IsEquivalentTo(new uint[] { 12, 14 });
    }

    [Test]
    public async Task AssignMembers_ExpeditionFull_NobodyJoinsBeyondItsSize()
    {
        var bots = Enumerable.Range(1, 30).Select(id => ((uint)id, Nuia)).ToList();
        var expeditions = new List<BotExpeditionSlot> { new(100, Nuia, 7, true), new(101, Nuia, 10, true) };

        var plan = BotExpeditionsRules.AssignMembers(bots, expeditions, 10, 10, 0, 100);

        await Assert.That(plan.Count).IsEqualTo(3);
        await Assert.That(plan.All(join => join.ExpeditionId == 100)).IsTrue();
    }

    [Test]
    public async Task AssignMembers_SeveralWithRoom_EmptiestIsFilledFirst()
    {
        var bots = Enumerable.Range(1, 4).Select(id => ((uint)id, Nuia)).ToList();
        var expeditions = new List<BotExpeditionSlot> { new(100, Nuia, 9, true), new(101, Nuia, 5, true) };

        var plan = BotExpeditionsRules.AssignMembers(bots, expeditions, 20, 20, 0, 100);

        await Assert.That(plan.Count(join => join.ExpeditionId == 101)).IsEqualTo(4);
    }

    [Test]
    public async Task AssignMembers_NobodyOnlineToInvite_ExpeditionIsSkipped()
    {
        var bots = new List<(uint, uint)> { (1, Nuia), (2, Nuia) };
        var expeditions = new List<BotExpeditionSlot> { new(100, Nuia, 5, false) };

        await Assert.That(BotExpeditionsRules.AssignMembers(bots, expeditions, 20, 20, 0, 10).Count).IsEqualTo(0);
    }

    [Test]
    public async Task AssignMembers_ShareStaysUnguilded_ThoseBotsAreLeftOut()
    {
        var loner = IdThatStaysUnguilded(true, 30);
        var joiner = IdThatStaysUnguilded(false, 30);
        var bots = new List<(uint, uint)> { (loner, Nuia), (joiner, Nuia) };
        var expeditions = new List<BotExpeditionSlot> { new(100, Nuia, 5, true) };

        var plan = BotExpeditionsRules.AssignMembers(bots, expeditions, 20, 20, 30, 10);

        await Assert.That(plan.Count).IsEqualTo(1);
        await Assert.That(plan[0].BotId).IsEqualTo(joiner);
    }

    [Test]
    public async Task AssignMembers_ManyBots_AboutTheShareIsLeftAndBudgetIsKept()
    {
        var bots = Enumerable.Range(1, 1000).Select(id => ((uint)id, Nuia)).ToList();
        var expeditions = new List<BotExpeditionSlot> { new(100, Nuia, 0, true) };

        var all = BotExpeditionsRules.AssignMembers(bots, expeditions, 5000, 5000, 30, int.MaxValue);
        var two = BotExpeditionsRules.AssignMembers(bots, expeditions, 5000, 5000, 30, 2);

        await Assert.That(all.Count > 650 && all.Count < 750).IsTrue();
        await Assert.That(two.Count).IsEqualTo(2);
    }

    [Test]
    public async Task OfficerRole_DefaultPolicies_IsTheLowestThatMayInvite()
    {
        var policies = new List<(byte, bool)> { (0, false), (1, false), (2, true), (3, true), (255, true) };

        await Assert.That(BotExpeditionsRules.OfficerRole(policies)).IsEqualTo((byte)2);
        await Assert.That(BotExpeditionsRules.OfficerRole([(0, true), (1, false), (255, true)])).IsEqualTo((byte)0);
    }

    [Test]
    [Arguments(true, false, true, false, 80, 79, true)]
    [Arguments(true, false, true, false, 80, 80, false)]
    [Arguments(false, false, true, false, 100, 0, false)]
    [Arguments(true, true, true, false, 100, 0, false)]
    [Arguments(true, false, false, false, 100, 0, false)]
    [Arguments(true, false, true, true, 100, 0, false)]
    public async Task ShouldAcceptExpeditionInvite_Situation_UnguildedBotMostlyAccepts(bool enabled, bool fromBot, bool sameFaction, bool inExpedition,
        int acceptPercent, int roll, bool expected)
    {
        await Assert.That(BotExpeditionsRules.ShouldAcceptExpeditionInvite(enabled, fromBot, sameFaction, inExpedition, acceptPercent, roll)).IsEqualTo(expected);
    }

    [Test]
    public async Task ShouldAcceptFamilyInvite_KnownInviter_AcceptsMoreOftenThanAStranger()
    {
        // Rolled 50: above the 20 for strangers, below the 85 for someone the bot knows
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(true, false, true, false, true, 1, 20, 85, 50)).IsTrue();
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(true, false, true, false, false, 1, 20, 85, 50)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(true, false, true, false, false, 1, 20, 85, 10)).IsTrue();
    }

    [Test]
    public async Task ShouldAcceptFamilyInvite_NotPossible_Declines()
    {
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(false, false, true, false, true, 1, 100, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(true, true, true, false, true, 1, 100, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(true, false, false, false, true, 1, 100, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(true, false, true, true, true, 1, 100, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldAcceptFamilyInvite(true, false, true, false, true, BotExpeditionsRules.MaxFamilySize, 100, 100, 0)).IsFalse();
    }

    [Test]
    public async Task ShouldRecruit_PlayerNearWithoutExpedition_OnlyOnTheRollAndAfterTheCooldown()
    {
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, false, false, true, 10f, 30f, double.MaxValue, 120, 10, 9)).IsTrue();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, false, false, true, 10f, 30f, double.MaxValue, 120, 10, 10)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, false, false, true, 10f, 30f, 119, 120, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, false, false, true, 10f, 30f, 121, 120, 100, 0)).IsTrue();
    }

    [Test]
    public async Task ShouldRecruit_NotAllowed_Never()
    {
        await Assert.That(BotExpeditionsRules.ShouldRecruit(false, true, false, false, true, 1f, 30f, double.MaxValue, 0, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, false, false, false, true, 1f, 30f, double.MaxValue, 0, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, true, false, true, 1f, 30f, double.MaxValue, 0, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, false, true, true, 1f, 30f, double.MaxValue, 0, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, false, false, false, 1f, 30f, double.MaxValue, 0, 100, 0)).IsFalse();
        await Assert.That(BotExpeditionsRules.ShouldRecruit(true, true, false, false, true, 31f, 30f, double.MaxValue, 0, 100, 0)).IsFalse();
    }

    [Test]
    public async Task PlanFamily_NoFamilies_TwoBotsOfOneFactionStartOne()
    {
        var candidates = new List<(uint, uint)> { (1, Nuia), (2, Haranya), (3, Nuia) };

        var plan = BotExpeditionsRules.PlanFamily([], candidates, 2, 6);

        await Assert.That(plan.HasValue).IsTrue();
        await Assert.That(plan.Value.Inviter).IsEqualTo(1u);
        await Assert.That(plan.Value.Invited).IsEqualTo(3u);
    }

    [Test]
    public async Task PlanFamily_FamilyBelowItsSize_HeadInvitesBeforeANewFamilyStarts()
    {
        var families = new List<BotFamilySlot> { new(50, Nuia, 2, 9) };
        var candidates = new List<(uint, uint)> { (1, Haranya), (2, Nuia), (3, Nuia) };

        var plan = BotExpeditionsRules.PlanFamily(families, candidates, 6, 6);

        await Assert.That(plan.HasValue).IsTrue();
        await Assert.That(plan.Value.Inviter).IsEqualTo(9u);
        await Assert.That(plan.Value.Invited).IsEqualTo(2u);
    }

    [Test]
    public async Task PlanFamily_FamilyFullOrHeadAway_IsLeftAlone()
    {
        var full = new List<BotFamilySlot> { new(50, Nuia, 6, 9) };
        var headAway = new List<BotFamilySlot> { new(50, Nuia, 2, 0) };
        var one = new List<(uint, uint)> { (2, Nuia) };

        await Assert.That(BotExpeditionsRules.PlanFamily(full, one, 2, 6).HasValue).IsFalse();
        await Assert.That(BotExpeditionsRules.PlanFamily(headAway, one, 6, 6).HasValue).IsFalse();
    }

    [Test]
    public async Task PlanFamily_SizeSettingsOutOfRange_NeverBeyondWhatTheClientShows()
    {
        var families = new List<BotFamilySlot> { new(50, Nuia, BotExpeditionsRules.MaxFamilySize, 9) };

        await Assert.That(BotExpeditionsRules.PlanFamily(families, [(2, Nuia)], 50, 99).HasValue).IsFalse();
    }

    [Test]
    [Arguments(false, false, 0, true, 10, BotExpeditionChange.Joined)]
    [Arguments(true, false, 10, true, 10, BotExpeditionChange.CameOnline)]
    [Arguments(true, true, 10, true, 11, BotExpeditionChange.LeveledUp)]
    [Arguments(true, true, 10, true, 10, BotExpeditionChange.None)]
    [Arguments(true, true, 10, false, 11, BotExpeditionChange.None)]
    [Arguments(true, false, 10, false, 10, BotExpeditionChange.None)]
    public async Task Change_MemberBeforeAndNow_TellsWhatHappened(bool known, bool wasOnline, int oldLevel, bool isOnline, int level, BotExpeditionChange expected)
    {
        await Assert.That(BotExpeditionsRules.Change(known, wasOnline, oldLevel, isOnline, level)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(BotChatTopic.None, 100, 10, 0, 0, 0)]
    [Arguments(BotChatTopic.Greeting, 70, 10, 70, 0, 0)]
    [Arguments(BotChatTopic.Greeting, 70, 10, 69, 39, 2)]
    [Arguments(BotChatTopic.Greeting, 70, 10, 69, 40, 1)]
    [Arguments(BotChatTopic.Greeting, 70, 1, 0, 0, 1)]
    [Arguments(BotChatTopic.Question, 70, 10, 0, 0, 1)]
    [Arguments(BotChatTopic.Thanks, 70, 0, 0, 0, 0)]
    public async Task ReplyCount_TopicAndRolls_GivesHowManyBotsAnswer(BotChatTopic topic, int percent, int listeners, int roll, int secondRoll, int expected)
    {
        await Assert.That(BotExpeditionsRules.ReplyCount(topic, percent, listeners, roll, secondRoll)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsGroupChat_Channels_OnlyExpeditionAndFamily()
    {
        await Assert.That(BotExpeditionsRules.IsGroupChat(ChatType.Clan)).IsTrue();
        await Assert.That(BotExpeditionsRules.IsGroupChat(ChatType.Family)).IsTrue();
        await Assert.That(BotExpeditionsRules.IsGroupChat(ChatType.Ally)).IsFalse();
        await Assert.That(BotExpeditionsRules.IsGroupChat(ChatType.Whisper)).IsFalse();
    }

    [Test]
    public async Task Lines_EveryLine_UsesOnlyKnownSlotsAndCanBeFilled()
    {
        var slots = BotExpeditionsLines.Slots("Kyprosa", 12, "Crimson Wolves");
        var lines = BotExpeditionsLines.Events.Values.SelectMany(list => list)
            .Concat(BotExpeditionsLines.Replies.Values.SelectMany(list => list))
            .Concat(BotExpeditionsLines.SmallTalk.Concat(BotExpeditionsLines.FamilyTalk).SelectMany(thread => thread.Answers.Prepend(thread.Opener)))
            .ToList();

        await Assert.That(lines.Count > 150).IsTrue();
        await Assert.That(slots.Keys.OrderBy(key => key).ToArray()).IsEquivalentTo(BotExpeditionsLines.KnownSlots.OrderBy(key => key).ToArray());
        foreach (var line in lines)
        {
            await Assert.That(BotChatLines.TryFill(line, slots, out var text)).IsTrue();
            await Assert.That(text.Contains('{') || text.Contains('}')).IsFalse();
            await Assert.That(text.Length <= 100).IsTrue();
        }
    }

    [Test]
    public async Task Lines_EveryEventAndTopic_HasLines()
    {
        foreach (var what in Enum.GetValues<BotExpeditionEvent>())
            await Assert.That(BotExpeditionsLines.Events[what].Count > 0).IsTrue();
        foreach (var topic in Enum.GetValues<BotChatTopic>().Where(topic => topic != BotChatTopic.None))
            await Assert.That(BotExpeditionsLines.Replies[topic].Count > 0).IsTrue();
    }

    [Test]
    public async Task Lines_FamilyTalkAndFamilyEvents_NeverNeedAnExpeditionName()
    {
        // A family has no name, a line with {guild} could never be said there
        var slots = BotExpeditionsLines.Slots("Kyprosa", 12, null);
        foreach (var thread in BotExpeditionsLines.FamilyTalk)
            await Assert.That(BotChatLines.TryFill(thread.Opener, slots, out _)).IsTrue();

        var random = new Random(2);
        await Assert.That(BotExpeditionsLines.Pick(BotExpeditionEvent.FamilyJoined, "Kyprosa", 12, null, random)).IsNotNull();
        await Assert.That(BotExpeditionsLines.Pick(BotExpeditionEvent.FamilyDeclined, null, 0, null, random)).IsNotNull();
    }

    [Test]
    public async Task Pick_NobodyToName_SkipsLinesThatNeedAName()
    {
        var random = new Random(4);
        for (var i = 0; i < 100; i++)
        {
            var text = BotExpeditionsLines.Pick(BotExpeditionEvent.WelcomeBack, null, 0, null, random);

            await Assert.That(text).IsNotNull();
            await Assert.That(text.Contains('{')).IsFalse();
        }
    }

    [Test]
    public async Task Titles_All_AreSingleWordsOfLetters()
    {
        await Assert.That(BotExpeditionsLines.Titles.All(title => title.Length > 2 && title.All(char.IsLetter))).IsTrue();
    }
}
