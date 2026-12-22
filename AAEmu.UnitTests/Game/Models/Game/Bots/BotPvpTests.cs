using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.World.Zones;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotPvpTests
{
    /// <summary>Every bot is a killer, which takes the name out of the picture</summary>
    private static readonly BotPvpRules s_rules = new(true, 100, 3, 5, false, false, false);

    private static bool May(BotPvpRules rules, int botLevel = 30, int targetLevel = 30, bool hostile = true,
        BotPvpZone zone = BotPvpZone.Conflict, bool targetProtected = false, bool botInOwnZone = false, bool sameParty = false,
        bool targetIsBot = false, string name = "Tester")
    {
        return BotPvp.MayAttackPlayer(rules, name, botLevel, targetLevel, hostile, zone, targetProtected, botInOwnZone, sameParty, targetIsBot);
    }

    [Test]
    public async Task MayAttackPlayer_HostilePlayerInConflictZone_Attacks()
    {
        await Assert.That(May(s_rules)).IsTrue();
        await Assert.That(May(s_rules, zone: BotPvpZone.War)).IsTrue();
    }

    [Test]
    public async Task MayAttackPlayer_SwitchedOff_NeverAttacks()
    {
        await Assert.That(May(s_rules with { Enabled = false })).IsFalse();
        await Assert.That(May(default)).IsFalse();
    }

    [Test]
    public async Task MayAttackPlayer_OwnOrNeutralFaction_NeverAttacks()
    {
        await Assert.That(May(s_rules, hostile: false)).IsFalse();
        await Assert.That(May(s_rules, hostile: false, zone: BotPvpZone.War)).IsFalse();
    }

    [Test]
    [Arguments(BotPvpZone.Peace)]
    [Arguments(BotPvpZone.NoData)]
    [Arguments(BotPvpZone.Building)]
    public async Task MayAttackPlayer_ZoneNotInConflict_LeavesPlayersAlone(BotPvpZone zone)
    {
        await Assert.That(May(s_rules, zone: zone)).IsFalse();
    }

    [Test]
    public async Task MayAttackPlayer_TensionZonesAllowed_AttacksWhileTensionBuildsButNotInPeace()
    {
        var rules = s_rules with { InTensionZones = true };

        await Assert.That(May(rules, zone: BotPvpZone.Building)).IsTrue();
        await Assert.That(May(rules, zone: BotPvpZone.Peace)).IsFalse();
        await Assert.That(May(rules, zone: BotPvpZone.NoData)).IsFalse();
    }

    [Test]
    public async Task MayAttackPlayer_PlayerInOwnSafeZone_NeverAttacks()
    {
        await Assert.That(May(s_rules, targetProtected: true)).IsFalse();
        await Assert.That(May(s_rules, targetProtected: true, zone: BotPvpZone.War)).IsFalse();
    }

    [Test]
    public async Task MayAttackPlayer_IntruderInTheBotsZone_OnlyWhenHomeZonesAreOn()
    {
        await Assert.That(May(s_rules, zone: BotPvpZone.NoData, botInOwnZone: true)).IsFalse();

        var rules = s_rules with { HomeZones = true };
        await Assert.That(May(rules, zone: BotPvpZone.NoData, botInOwnZone: true)).IsTrue();
        await Assert.That(May(rules, zone: BotPvpZone.Building, botInOwnZone: true)).IsTrue();
        await Assert.That(May(rules, zone: BotPvpZone.Peace, botInOwnZone: true)).IsFalse();
        await Assert.That(May(rules, zone: BotPvpZone.NoData, botInOwnZone: false)).IsFalse();
    }

    [Test]
    [Arguments(30, 33, true)]
    [Arguments(30, 34, false)]
    [Arguments(30, 25, true)]
    [Arguments(30, 24, false)]
    [Arguments(50, 10, false)]
    [Arguments(10, 50, false)]
    public async Task MayAttackPlayer_LevelGap_OnlyWithinTheLimits(int botLevel, int targetLevel, bool expected)
    {
        await Assert.That(May(s_rules, botLevel, targetLevel)).IsEqualTo(expected);
    }

    [Test]
    public async Task MayAttackPlayer_SameParty_NeverAttacks()
    {
        await Assert.That(May(s_rules, sameParty: true)).IsFalse();
    }

    [Test]
    public async Task MayAttackPlayer_OtherBot_OnlyWhenBotsFightBots()
    {
        await Assert.That(May(s_rules, targetIsBot: true)).IsFalse();
        await Assert.That(May(s_rules with { BotsFightBots = true }, targetIsBot: true)).IsTrue();
    }

    [Test]
    public async Task MayAttackPlayer_AggressionPercent_DecidesByName()
    {
        var name = "Tester";
        var roll = BotPvp.AggressionRoll(name);

        await Assert.That(May(s_rules with { AggressionPercent = roll }, name: name)).IsFalse();
        await Assert.That(May(s_rules with { AggressionPercent = roll + 1 }, name: name)).IsTrue();
        await Assert.That(May(s_rules with { AggressionPercent = 0 }, name: name)).IsFalse();
    }

    [Test]
    public async Task AggressionRoll_SameName_IsStableAndIgnoresCase()
    {
        await Assert.That(BotPvp.AggressionRoll("Arrowind")).IsEqualTo(BotPvp.AggressionRoll("Arrowind"));
        await Assert.That(BotPvp.AggressionRoll("Arrowind")).IsEqualTo(BotPvp.AggressionRoll("ARROWIND"));
        await Assert.That(BotPvp.AggressionRoll(null)).IsEqualTo(BotPvp.AggressionRoll(""));
    }

    [Test]
    public async Task AggressionRoll_ManyNames_SpreadsOverTheWholeRange()
    {
        var aggressive = 0;
        for (var i = 0; i < 2000; i++)
        {
            var roll = BotPvp.AggressionRoll($"Bot{i * 7919}x{i}");
            await Assert.That(roll is >= 0 and < 100).IsTrue();
            if (roll < 30)
                aggressive++;
        }

        // 30% of 2000 is 600
        await Assert.That(aggressive is > 480 and < 720).IsTrue();
    }

    [Test]
    public async Task IsAggressive_PercentZeroOrHundred_IsNobodyOrEverybody()
    {
        await Assert.That(BotPvp.IsAggressive("Anyone", 0)).IsFalse();
        await Assert.That(BotPvp.IsAggressive("Anyone", 100)).IsTrue();
    }

    [Test]
    [Arguments(ZoneConflictType.Tension, BotPvpZone.Building)]
    [Arguments(ZoneConflictType.Danger, BotPvpZone.Building)]
    [Arguments(ZoneConflictType.Dispute, BotPvpZone.Building)]
    [Arguments(ZoneConflictType.Unrest, BotPvpZone.Building)]
    [Arguments(ZoneConflictType.Crisis, BotPvpZone.Building)]
    [Arguments(ZoneConflictType.Conflict, BotPvpZone.Conflict)]
    [Arguments(ZoneConflictType.War, BotPvpZone.War)]
    [Arguments(ZoneConflictType.Peace, BotPvpZone.Peace)]
    public async Task ZoneOf_ConflictState_MapsToWhatItMeansForABot(ZoneConflictType state, BotPvpZone expected)
    {
        await Assert.That(BotPvp.ZoneOf(state, false)).IsEqualTo(expected);
    }

    [Test]
    public async Task ZoneOf_NoConflictCycleOrClosed_IsNoData()
    {
        await Assert.That(BotPvp.ZoneOf(null, false)).IsEqualTo(BotPvpZone.NoData);
        await Assert.That(BotPvp.ZoneOf(ZoneConflictType.War, true)).IsEqualTo(BotPvpZone.NoData);
    }

    [Test]
    public async Task IsProtectedByZone_ZoneOfThePlayersSide_Protects()
    {
        // Mother faction 148 in a zone that belongs to 148, or to a faction whose mother is 148
        await Assert.That(BotPvp.IsProtectedByZone(148, 148, 0)).IsTrue();
        await Assert.That(BotPvp.IsProtectedByZone(148, 101, 148)).IsTrue();
        await Assert.That(BotPvp.IsProtectedByZone(148, 149, 0)).IsFalse();
        await Assert.That(BotPvp.IsProtectedByZone(148, 2, 0)).IsFalse();
        await Assert.That(BotPvp.IsProtectedByZone(0, 0, 0)).IsFalse();
    }

    [Test]
    public async Task ShouldDefend_AttackedByAPlayer_FightsBackUnlessSwitchedOff()
    {
        await Assert.That(BotPvp.ShouldDefend(true, true, false, false)).IsTrue();
        await Assert.That(BotPvp.ShouldDefend(false, true, false, false)).IsFalse();
        await Assert.That(BotPvp.ShouldDefend(true, false, false, false)).IsFalse();
        await Assert.That(BotPvp.ShouldDefend(true, true, true, false)).IsFalse();
        await Assert.That(BotPvp.ShouldDefend(true, true, false, true)).IsFalse();
    }

    [Test]
    public async Task ChatLines_AllSets_OnlyUseTheNameSlot()
    {
        var slots = new Dictionary<string, string> { ["name"] = "Someone" };
        foreach (var line in BotPvp.KillLines.Concat(BotPvp.DeathLines).Concat(BotPvp.AttackedLines))
            await Assert.That(BotChatLines.TryFill(line, slots, out _)).IsTrue();
    }
}
