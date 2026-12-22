using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Crime;
using AAEmu.Game.Models.Game.World.Zones;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotJusticeRulesTests
{
    [Test]
    public async Task IsThief_NobodyOrEverybody_FollowsThePercent()
    {
        await Assert.That(BotJusticeRules.IsThief("Zelona", 0)).IsFalse();
        await Assert.That(BotJusticeRules.IsThief("Zelona", 100)).IsTrue();
    }

    [Test]
    public async Task IsJuror_BelowTheLevelOrTurnedOff_No()
    {
        await Assert.That(BotJusticeRules.IsJuror(true, "Zelona", 100, 20, 30)).IsFalse();
        await Assert.That(BotJusticeRules.IsJuror(false, "Zelona", 100, 40, 30)).IsFalse();
        await Assert.That(BotJusticeRules.IsJuror(true, "Zelona", 100, 40, 30)).IsTrue();
    }

    [Test]
    public async Task MaySteal_FromAnotherBot_Yes()
    {
        await Assert.That(BotJusticeRules.MaySteal(true, true, 7, 3, true, false)).IsTrue();
    }

    [Test]
    public async Task MaySteal_FromAPlayerOrSomeoneOffline_OnlyWhenPlayersMayBeRobbed()
    {
        await Assert.That(BotJusticeRules.MaySteal(true, true, 7, 3, false, false)).IsFalse();
        await Assert.That(BotJusticeRules.MaySteal(true, true, 7, 3, null, false)).IsFalse();
        await Assert.That(BotJusticeRules.MaySteal(true, true, 7, 3, false, true)).IsTrue();
    }

    [Test]
    public async Task MaySteal_NotAThiefOrItsOwnPlant_No()
    {
        await Assert.That(BotJusticeRules.MaySteal(false, true, 7, 3, true, true)).IsFalse();
        await Assert.That(BotJusticeRules.MaySteal(true, true, 3, 3, true, true)).IsFalse();
        await Assert.That(BotJusticeRules.MaySteal(true, false, 7, 3, true, true)).IsFalse();
    }

    [Test]
    public async Task Verdict_MercifulRoll_NotGuilty()
    {
        await Assert.That(BotJusticeRules.Verdict(9, 10, 25, 1)).IsEqualTo(TrialSentenceResult.NotGuilty);
    }

    [Test]
    public async Task Verdict_NoMercy_AlwaysAGuiltySentence()
    {
        for (var mood = 0; mood < 6; mood++)
        {
            var verdict = BotJusticeRules.Verdict(0, 99, 25, mood);

            await Assert.That(verdict >= TrialSentenceResult.Guilty1 && verdict <= TrialSentenceResult.Guilty5).IsTrue();
        }
    }

    [Test]
    public async Task Verdict_ManyCrimes_HarderThanFew()
    {
        var few = BotJusticeRules.Verdict(1, 99, 25, 1);
        var many = BotJusticeRules.Verdict(12, 99, 25, 1);

        await Assert.That(many > few).IsTrue();
        await Assert.That(many).IsEqualTo(TrialSentenceResult.Guilty5);
    }

    [Test]
    public async Task MayJoinJury_FullOrEnoughBots_No()
    {
        await Assert.That(BotJusticeRules.MayJoinJury(0, 3, 5)).IsTrue();
        await Assert.That(BotJusticeRules.MayJoinJury(3, 3, 5)).IsFalse();
        await Assert.That(BotJusticeRules.MayJoinJury(0, 3, 0)).IsFalse();
    }

    [Test]
    public async Task BystanderMoment_EndOfTrial_DependsOnWhetherTheDefendantWasJailed()
    {
        await Assert.That(BotJusticeLines.BystanderMoment(TrialStep.EndTrial, true)).IsEqualTo(BotTrialChat.Guilty);
        await Assert.That(BotJusticeLines.BystanderMoment(TrialStep.EndTrial, false)).IsEqualTo(BotTrialChat.NotGuilty);
    }

    [Test]
    public async Task BystanderMoment_StagesOfATrial_EachHasItsOwnLines()
    {
        await Assert.That(BotJusticeLines.BystanderMoment(TrialStep.AwaitingJurySummons, false)).IsEqualTo(BotTrialChat.TrialCalled);
        await Assert.That(BotJusticeLines.BystanderMoment(TrialStep.ConfirmCriminalRecord, false)).IsEqualTo(BotTrialChat.TrialStarted);
        await Assert.That(BotJusticeLines.BystanderMoment(TrialStep.JuryVerdict, false)).IsEqualTo(BotTrialChat.Voting);
        await Assert.That(BotJusticeLines.BystanderMoment(TrialStep.PleadGuilty, true)).IsEqualTo(BotTrialChat.Pleaded);
        await Assert.That(BotJusticeLines.BystanderMoment(TrialStep.DefendantAwaitingTrial, false)).IsNull();
    }

    [Test]
    public async Task MayChime_StopsAtTheMostLinesForOneStage()
    {
        await Assert.That(BotJusticeLines.MayChime(2, 4, 0, 10)).IsTrue();
        await Assert.That(BotJusticeLines.MayChime(2, 4, 10, 10)).IsFalse();
        await Assert.That(BotJusticeLines.MayChime(50, 4, 0, 10)).IsFalse();
    }

    [Test]
    public async Task Lines_EveryMomentHasLinesThatFillWithANameAndMinutes()
    {
        var slots = new Dictionary<string, string> { ["name"] = "Zelona", ["minutes"] = "40" };

        foreach (var moment in Enum.GetValues<BotTrialChat>())
        {
            await Assert.That(BotJusticeLines.Lines.ContainsKey(moment)).IsTrue();
            foreach (var line in BotJusticeLines.Lines[moment])
            {
                await Assert.That(BotChatLines.TryFill(line, slots, out var text)).IsTrue();
                await Assert.That(text.Contains('{')).IsFalse();
            }
        }
    }

    [Test]
    public async Task Leaves_PeacefulBotInAWar_Leaves()
    {
        await Assert.That(BotWarZoneRules.Leaves(true, ZoneConflictType.War, false, 20, 45, "Zelona", 100)).IsTrue();
    }

    [Test]
    public async Task Leaves_FighterOrHighLevel_Stays()
    {
        await Assert.That(BotWarZoneRules.Leaves(true, ZoneConflictType.War, true, 20, 45, "Zelona", 100)).IsFalse();
        await Assert.That(BotWarZoneRules.Leaves(true, ZoneConflictType.War, false, 50, 45, "Zelona", 100)).IsFalse();
    }

    [Test]
    public async Task Leaves_NotAtWarOrTurnedOff_Stays()
    {
        await Assert.That(BotWarZoneRules.Leaves(true, ZoneConflictType.Conflict, false, 20, 45, "Zelona", 100)).IsFalse();
        await Assert.That(BotWarZoneRules.Leaves(true, null, false, 20, 45, "Zelona", 100)).IsFalse();
        await Assert.That(BotWarZoneRules.Leaves(false, ZoneConflictType.War, false, 20, 45, "Zelona", 100)).IsFalse();
        await Assert.That(BotWarZoneRules.Leaves(true, ZoneConflictType.War, false, 20, 45, "Zelona", 0)).IsFalse();
    }
}
