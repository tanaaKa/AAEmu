using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotOutingTests
{
    [Test]
    public async Task IsSpent_HealerWithoutMana_HoldsThePartyBack()
    {
        await Assert.That(BotOutingRules.IsSpent(BotRole.Healer, 39)).IsTrue();
        await Assert.That(BotOutingRules.IsSpent(BotRole.Healer, 40)).IsFalse();
        await Assert.That(BotOutingRules.IsSpent(BotRole.Tank, 5)).IsFalse();
    }

    [Test]
    [Arguments(BotRole.Healer, 95, 80, true)]
    [Arguments(BotRole.Healer, 95, 60, false)]
    [Arguments(BotRole.Tank, 95, 45, true)]
    [Arguments(BotRole.Damage, 80, 100, false)]
    public async Task IsRested_HealthAndMana_HealerNeedsMoreMana(BotRole role, int health, int mana, bool expected)
    {
        await Assert.That(BotOutingRules.IsRested(role, health, mana)).IsEqualTo(expected);
    }

    private static readonly DateTime s_start = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A task that remembers for whom it was made</summary>
    private sealed class FakeTask(Bot leader, int size) : BotOutingTask(leader, size)
    {
        public Bot Leader => leader;
        public int Size => size;
        public override string Status => "testing";

        public override bool Update(Character character, DateTime now) => false;
        public override Unit FindPrey(Character character, IReadOnlyList<Npc> nearby) => null;
        public override void Stop(string reason) => Result = reason;
    }

    private static List<Bot> Bots(int count)
    {
        return Enumerable.Range(1, count).Select(number => new Bot($"Bot{number}", (uint)number, (uint)(100 + number))).ToList();
    }

    private static BotOuting Outing(List<Bot> members, int minSize)
    {
        return new BotOuting("the test", new JVector(1, 2, 3), members, minSize, s_start.AddMinutes(10), TimeSpan.FromMinutes(30),
            (leader, size) => new FakeTask(leader, size));
    }

    #region Rules

    [Test]
    public async Task PickParty_TankAndHealerThere_TankLeadsAndHealerComes()
    {
        var party = BotOutingRules.PickParty(
        [
            (BotRole.Damage, 30, 10f),
            (BotRole.Damage, 30, 20f),
            (BotRole.Damage, 30, 30f),
            (BotRole.Healer, 25, 900f),
            (BotRole.Tank, 24, 800f)
        ], 3);

        await Assert.That(string.Join(",", party)).IsEqualTo("4,3,0");
    }

    [Test]
    public async Task PickParty_NoTank_StrongestWhoDoesNotHealLeads()
    {
        var party = BotOutingRules.PickParty([(BotRole.Healer, 35, 5f), (BotRole.Damage, 28, 10f), (BotRole.Damage, 31, 20f)], 3);

        await Assert.That(party[0]).IsEqualTo(2);
        await Assert.That(party.Count).IsEqualTo(3);
        await Assert.That(party.Distinct().Count()).IsEqualTo(3);
    }

    [Test]
    public async Task PickParty_SeveralHealers_SecondOneOnlyWhenNobodyElseIsLeft()
    {
        (BotRole, int, float)[] candidates = [(BotRole.Healer, 30, 1f), (BotRole.Healer, 30, 2f), (BotRole.Damage, 30, 500f), (BotRole.Damage, 30, 600f)];

        await Assert.That(string.Join(",", BotOutingRules.PickParty(candidates, 3).Order())).IsEqualTo("0,2,3");
        await Assert.That(BotOutingRules.PickParty(candidates, 5).Count).IsEqualTo(4);
    }

    [Test]
    public async Task PickParty_GroupOfTen_TakesTwoHealers()
    {
        var candidates = new List<(BotRole, int, float)> { (BotRole.Healer, 30, 900f), (BotRole.Healer, 30, 910f), (BotRole.Healer, 30, 920f), (BotRole.Tank, 30, 930f) };
        candidates.AddRange(Enumerable.Range(1, 20).Select(number => (BotRole.Damage, 30, (float)number)));

        var party = BotOutingRules.PickParty(candidates, 10);

        await Assert.That(string.Join(",", party)).IsEqualTo("3,0,1,4,5,6,7,8,9,10");
    }

    [Test]
    public async Task PickParty_NobodyThere_ReturnsNobody()
    {
        await Assert.That(BotOutingRules.PickParty([], 5).Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(5, 5, 4, false, true)]
    [Arguments(4, 5, 4, false, null)]
    [Arguments(4, 5, 4, true, true)]
    [Arguments(3, 5, 4, true, false)]
    [Arguments(3, 3, 4, false, false)]
    [Arguments(0, 0, 1, false, false)]
    public async Task IsGo_WhoIsThere_DecidesWhenThePartySetsOff(int there, int coming, int minSize, bool isTimeUp, bool? expected)
    {
        await Assert.That(BotOutingRules.IsGo(there, coming, minSize, isTimeUp)).IsEqualTo(expected);
    }

    #endregion

    #region Plan

    [Test]
    public async Task Outing_EverybodyThere_LeaderTakesTheOthersAlong()
    {
        var bots = Bots(3);
        var outing = Outing(bots, 2);

        outing.Arrived(bots[1]);
        await Assert.That(outing.IsGo(s_start)).IsNull();
        outing.Arrived(bots[0]);
        outing.Arrived(bots[2]);
        await Assert.That(outing.IsGo(s_start)).IsEqualTo(true);

        var (others, task) = outing.Start(s_start);
        await Assert.That(outing.Stage).IsEqualTo(BotOutingStage.Underway);
        await Assert.That(outing.EndsAt).IsEqualTo(s_start.AddMinutes(30));
        await Assert.That(others.Count).IsEqualTo(2);
        await Assert.That(((FakeTask)task).Leader).IsSameReferenceAs(bots[0]);
        await Assert.That(((FakeTask)task).Size).IsEqualTo(3);
    }

    [Test]
    public async Task Outing_LeaderIsLate_SomebodyWhoIsThereLeads()
    {
        var bots = Bots(3);
        var outing = Outing(bots, 2);
        outing.Arrived(bots[1]);
        outing.Arrived(bots[2]);

        await Assert.That(outing.IsGo(s_start.AddMinutes(11))).IsEqualTo(true);
        await Assert.That(outing.Leader).IsNotSameReferenceAs(bots[0]);

        var (others, _) = outing.Start(s_start);
        await Assert.That(others.Count).IsEqualTo(1);
        await Assert.That(outing.Includes(bots[0])).IsFalse();
    }

    [Test]
    public async Task Outing_NotEnoughCame_IsCalledOff()
    {
        var bots = Bots(3);
        var outing = Outing(bots, 2);
        outing.Arrived(bots[0]);

        await Assert.That(outing.IsGo(s_start.AddMinutes(11))).IsEqualTo(false);
        await Assert.That(outing.Stage).IsEqualTo(BotOutingStage.Over);
        await Assert.That(outing.Result).IsEqualTo("not enough came");
    }

    [Test]
    public async Task Outing_SomebodyWhoWasNotAskedArrives_DoesNotCount()
    {
        var bots = Bots(3);
        var outing = Outing(bots.Take(2).ToList(), 2);
        outing.Arrived(bots[0]);
        outing.Arrived(bots[2]);

        await Assert.That(outing.IsGo(s_start)).IsNull();
    }

    [Test]
    public async Task Left_LeaderWhileUnderway_EndsTheOuting()
    {
        var bots = Bots(2);
        var outing = Outing(bots, 2);
        outing.Arrived(bots[0]);
        outing.Arrived(bots[1]);
        _ = outing.IsGo(s_start);
        _ = outing.Start(s_start);

        outing.Left(bots[1]);
        await Assert.That(outing.Stage).IsEqualTo(BotOutingStage.Underway);
        outing.Left(bots[0]);
        await Assert.That(outing.Stage).IsEqualTo(BotOutingStage.Over);
    }

    [Test]
    public async Task End_CalledTwice_KeepsTheFirstResult()
    {
        var outing = Outing(Bots(2), 2);
        outing.End("cleared");
        outing.End("ran out of time");

        await Assert.That(outing.Result).IsEqualTo("cleared");
    }

    #endregion
}
