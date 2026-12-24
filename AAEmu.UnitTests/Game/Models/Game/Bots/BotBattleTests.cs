using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.World.Zones;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotBattleTests
{
    [Test]
    [Arguments(ZoneConflictType.Tension, true, false)]
    [Arguments(ZoneConflictType.Crisis, true, false)]
    [Arguments(ZoneConflictType.Conflict, true, true)]
    [Arguments(ZoneConflictType.War, true, true)]
    [Arguments(ZoneConflictType.Peace, false, false)]
    public async Task ZoneState_OfAContestedZone_DecidesAboutBattles(ZoneConflictType state, bool mayMeet, bool isOpenWar)
    {
        await Assert.That(BotBattleRules.MayMeet(state)).IsEqualTo(mayMeet);
        await Assert.That(BotBattleRules.IsOpenWar(state)).IsEqualTo(isOpenWar);
    }

    [Test]
    public async Task MayMeet_ZoneWithoutConflicts_IsFalse()
    {
        await Assert.That(BotBattleRules.MayMeet(null)).IsFalse();
    }

    [Test]
    public async Task Pause_DuringOpenWar_IsHalfAsLong()
    {
        await Assert.That(BotBattleRules.Pause(30, false)).IsEqualTo(TimeSpan.FromMinutes(30));
        await Assert.That(BotBattleRules.Pause(30, true)).IsEqualTo(TimeSpan.FromMinutes(15));
        await Assert.That(BotBattleRules.Pause(0, false)).IsEqualTo(TimeSpan.FromMinutes(1));
    }

    [Test]
    public async Task PickBand_SidesOfDifferentLevels_TakesLevelsBothHave()
    {
        int[] first = [30, 31, 33, 50, 50, 50];
        int[] second = [12, 32, 34, 35, 38];

        var (level, size) = BotBattleRules.PickBand(first, second, 28, 10);

        await Assert.That(size).IsEqualTo(3);
        await Assert.That(level).IsEqualTo(30);
    }

    [Test]
    public async Task PickBand_MoreThanWanted_KeepsTheRaidsEqual()
    {
        var first = Enumerable.Repeat(40, 60).ToArray();
        var second = Enumerable.Repeat(41, 25).ToArray();

        await Assert.That(BotBattleRules.PickBand(first, second, 1, 10).Size).IsEqualTo(10);
    }

    [Test]
    [Arguments(new[] { 50, 50 }, new[] { 20, 20 }, 1)]
    [Arguments(new[] { 20, 20 }, new[] { 20, 20 }, 30)]
    [Arguments(new[] { 20, 20 }, new int[0], 1)]
    public async Task PickBand_NobodyToFight_IsEmpty(int[] first, int[] second, int minLevel)
    {
        await Assert.That(BotBattleRules.PickBand(first, second, minLevel, 10).Size).IsEqualTo(0);
    }

    [Test]
    [Arguments(10, 10, false)]
    [Arguments(4, 10, false)]
    [Arguments(3, 10, true)]
    [Arguments(0, 5, true)]
    public async Task IsBeaten_AThirdLeft_GivesUp(int standing, int size, bool expected)
    {
        await Assert.That(BotBattleRules.IsBeaten(standing, size)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(true, true, false, false, 0, true)]
    [Arguments(true, false, false, false, 30, true)]
    [Arguments(false, true, true, true, 0, false)]
    [Arguments(false, false, false, true, 0, false)]
    [Arguments(false, false, true, false, 0, false)]
    [Arguments(false, false, true, true, 0, true)]
    [Arguments(false, false, true, true, 6, false)]
    public async Task IsFoe_SomebodyOutsideOfTheRaid_IsLeftAloneUnlessBotsStartFights(bool isRaider, bool isBot, bool startsFights,
        bool zoneAllows, int levelsBelow, bool expected)
    {
        await Assert.That(BotBattleRules.IsFoe(isRaider, isBot, startsFights, zoneAllows, levelsBelow, 5)).IsEqualTo(expected);
    }

    [Test]
    public async Task FoeScore_LeadersTarget_IsPreferredWhenItIsNear()
    {
        await Assert.That(BotBattleRules.FoeScore(15f, 100, true)).IsLessThan(BotBattleRules.FoeScore(5f, 100, false));
        await Assert.That(BotBattleRules.FoeScore(40f, 100, true)).IsGreaterThan(BotBattleRules.FoeScore(5f, 100, false));
        await Assert.That(BotBattleRules.FoeScore(10f, 20, false)).IsLessThan(BotBattleRules.FoeScore(10f, 90, false));
    }

    [Test]
    public async Task OnTheRoad_RoadWithACorner_MeasuresAlongIt()
    {
        var road = BotBattleRules.OnTheRoad(new JVector(0, 0, 0), [new JVector(200, 0, 0), new JVector(200, 200, 0)], 60f);

        await Assert.That(road).IsNotNull();
        await Assert.That((road.Value.Middle - new JVector(200, 0, 0)).Length()).IsLessThan(0.1f);
        await Assert.That((road.Value.First - new JVector(140, 0, 0)).Length()).IsLessThan(0.1f);
        await Assert.That((road.Value.Second - new JVector(200, 60, 0)).Length()).IsLessThan(0.1f);
    }

    [Test]
    public async Task OnTheRoad_ShortRoad_IsOfNoUse()
    {
        await Assert.That(BotBattleRules.OnTheRoad(new JVector(0, 0, 0), [new JVector(100, 0, 0)], 60f)).IsNull();
    }

    [Test]
    public async Task OnTheRoad_RoadThatComesBack_IsOfNoUse()
    {
        await Assert.That(BotBattleRules.OnTheRoad(new JVector(0, 0, 0), [new JVector(200, 0, 0), new JVector(200, 5, 0), new JVector(0, 5, 0)], 60f)).IsNull();
    }

    [Test]
    public async Task ZoneLevel_OneQuestForBeginners_DoesNotCount()
    {
        await Assert.That(BotBattleRules.ZoneLevel([7, 41, 38, 40, 42])).IsEqualTo(40);
        await Assert.That(BotBattleRules.ZoneLevel([])).IsEqualTo(1);
    }

    [Test]
    [Arguments("inv", true)]
    [Arguments("Can I join?", true)]
    [Arguments("+1 for the rift", true)]
    [Arguments("me!", true)]
    [Arguments("where do i find a mount", false)]
    [Arguments("hello", false)]
    [Arguments("", false)]
    public async Task WantsToJoin_WhisperToARaidingBot_IsUnderstood(string message, bool expected)
    {
        await Assert.That(BotOutingRules.WantsToJoin(message)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(true, 50, 47, false, true, BotJoinAnswer.Later)]
    [Arguments(true, 50, 47, false, false, BotJoinAnswer.Now)]
    [Arguments(true, 30, 47, false, true, BotJoinAnswer.TooLow)]
    [Arguments(true, 50, 47, true, true, BotJoinAnswer.HasTeam)]
    [Arguments(false, 50, 47, false, true, BotJoinAnswer.Full)]
    public async Task AnswerJoin_PlayerAsks_GetsTheRightAnswer(bool takesPlayers, int level, int minLevel, bool hasTeam, bool isGathering, BotJoinAnswer expected)
    {
        await Assert.That(BotOutingRules.AnswerJoin(takesPlayers, level, minLevel, hasTeam, isGathering)).IsEqualTo(expected);
    }

    [Test]
    public async Task JoinAnswers_EveryAnswer_HasALineWithTheUsualValues()
    {
        var facts = new Dictionary<string, string> { ["zone"] = "Ynystere", ["minutes"] = "4", ["level"] = "47", ["name"] = "Someone" };
        foreach (var answer in Enum.GetValues<BotJoinAnswer>())
        {
            foreach (var line in BotChatLines.JoinAnswers[answer])
                await Assert.That(BotChatLines.Pick([line], facts, new Random(1))).IsNotNull();
        }
    }
}
