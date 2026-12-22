using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Items.Templates;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotTraderTests
{
    [Test]
    public async Task FairValue_RefundKnown_IsFourTimesTheRefund()
    {
        await Assert.That(BotTrader.FairValue(25, 9999)).IsEqualTo(100);
        await Assert.That(BotTrader.FairValue(0, 80)).IsEqualTo(80);
        await Assert.That(BotTrader.FairValue(0, 0)).IsEqualTo(0);
    }

    [Test]
    public async Task AskingPrice_AnyRoll_StartIsBelowBuyoutAndBuyoutNearValue()
    {
        var random = new Random(5);
        for (var i = 0; i < 200; i++)
        {
            var (start, buyout) = BotTrader.AskingPrice(100, 10, random);

            await Assert.That(start >= 1 && start < buyout).IsTrue();
            await Assert.That(buyout >= 600 && buyout <= 1600).IsTrue();
        }
    }

    [Test]
    public async Task AskingPrice_WorthlessItem_StillHasTwoPrices()
    {
        var (start, buyout) = BotTrader.AskingPrice(0, 1, new Random(1));

        await Assert.That(start).IsEqualTo(1);
        await Assert.That(buyout).IsEqualTo(2);
    }

    [Test]
    [Arguments(100L, 200L, 10000L, 0.9)]
    [Arguments(300L, 200L, 10000L, 0.5)]
    [Arguments(700L, 200L, 10000L, 0.15)]
    [Arguments(900L, 200L, 10000L, 0.0)]
    [Arguments(100L, 200L, 150L, 0.0)]
    [Arguments(50L, 0L, 10000L, 0.2)]
    [Arguments(5000L, 0L, 10000L, 0.0)]
    [Arguments(0L, 200L, 10000L, 0.0)]
    public async Task BuyChance_PriceValueAndMoney_GiveHowKeenTheBotIs(long price, long fair, long money, double expected)
    {
        await Assert.That(BotTrader.BuyChance(price, fair, money)).IsEqualTo(expected);
    }

    [Test]
    public async Task NextBid_NoBidYet_IsTheStartPrice()
    {
        await Assert.That(BotTrader.NextBid(40, 0)).IsEqualTo(40);
        await Assert.That(BotTrader.NextBid(40, 200)).IsEqualTo(210);
        await Assert.That(BotTrader.NextBid(40, 3)).IsEqualTo(4);
    }

    [Test]
    public async Task CanSell_BoundQuestOrWorthless_IsRefused()
    {
        var ore = new ItemTemplate { Sellable = true, Refund = 5, BindType = ItemBindType.Normal };

        await Assert.That(BotTrader.CanSell(ore, false, false)).IsTrue();
        await Assert.That(BotTrader.CanSell(ore, true, false)).IsFalse();
        await Assert.That(BotTrader.CanSell(ore, false, true)).IsFalse();
        await Assert.That(BotTrader.CanSell(null, false, false)).IsFalse();
        await Assert.That(BotTrader.CanSell(new ItemTemplate { Sellable = false, Refund = 5, BindType = ItemBindType.Normal }, false, false)).IsFalse();
        await Assert.That(BotTrader.CanSell(new ItemTemplate { Sellable = true, Refund = 5, BindType = ItemBindType.BindOnPickup }, false, false)).IsFalse();
        await Assert.That(BotTrader.CanSell(new ItemTemplate { Sellable = true, Refund = 5, BindType = ItemBindType.Normal, LootQuestId = 7 }, false, false)).IsFalse();
        await Assert.That(BotTrader.CanSell(new ItemTemplate { Sellable = true, BindType = ItemBindType.Normal }, false, false)).IsFalse();
    }

    [Test]
    [Arguments(true, 10, 5, 400f, 150f, true)]
    [Arguments(false, 10, 5, 400f, 150f, false)]
    [Arguments(true, 3, 5, 400f, 150f, false)]
    [Arguments(true, 10, 5, 100f, 150f, false)]
    public async Task ShouldMount_LevelAndDistance_DecideWhetherToRide(bool enabled, int level, int minLevel, float remaining,
        float minDistance, bool expected)
    {
        await Assert.That(BotRider.ShouldMount(enabled, level, minLevel, remaining, minDistance)).IsEqualTo(expected);
    }

    [Test]
    public async Task PickMountItem_SameBot_AlwaysGetsTheSameMount()
    {
        uint[] candidates = [100, 101, 102, 103];

        await Assert.That(BotRider.PickMountItem(candidates, "Mirabel")).IsEqualTo(BotRider.PickMountItem(candidates, "mirabel"));
        await Assert.That(BotRider.PickMountItem([], "Mirabel")).IsEqualTo(0u);
        await Assert.That(BotRider.PickMountItem(null, "Mirabel")).IsEqualTo(0u);

        var picked = Enumerable.Range(0, 100).Select(i => BotRider.PickMountItem(candidates, $"Bot{i}")).Distinct().Count();
        await Assert.That(picked).IsEqualTo(4);
    }

    [Test]
    [Arguments(BotSkillUse.SelfBuff, true, BotSkillUse.Toggle)]
    [Arguments(BotSkillUse.SelfHeal, true, BotSkillUse.Toggle)]
    [Arguments(BotSkillUse.Attack, true, BotSkillUse.Avoid)]
    [Arguments(BotSkillUse.Avoid, true, BotSkillUse.Avoid)]
    [Arguments(BotSkillUse.SelfBuff, false, BotSkillUse.SelfBuff)]
    [Arguments(BotSkillUse.Attack, false, BotSkillUse.Attack)]
    public async Task EffectiveUse_ToggleInTheGameData_TurnsBuffsIntoToggles(BotSkillUse listed, bool isToggle, BotSkillUse expected)
    {
        await Assert.That(BotRotations.EffectiveUse(listed, isToggle)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(true, 50, false, true)]
    [Arguments(true, 30, false, false)]
    [Arguments(true, 30, true, true)]
    [Arguments(true, 10, true, false)]
    [Arguments(false, 90, true, false)]
    public async Task WantsToggleOn_FightAndMana_DecideWhetherASongPlays(bool fighting, int manaPercent, bool isOn, bool expected)
    {
        await Assert.That(BotRotations.WantsToggleOn(fighting, manaPercent, isOn, 40, 15)).IsEqualTo(expected);
    }

    [Test]
    public async Task ThinksThisPass_UnwatchedBots_TakeTurns()
    {
        await Assert.That(AAEmu.Game.Core.Managers.BotManager.ThinksThisPass(true, 1, 7, 2)).IsTrue();
        await Assert.That(AAEmu.Game.Core.Managers.BotManager.ThinksThisPass(false, 1, 7, 1)).IsTrue();
        await Assert.That(AAEmu.Game.Core.Managers.BotManager.ThinksThisPass(false, 1, 7, 2)).IsTrue();
        await Assert.That(AAEmu.Game.Core.Managers.BotManager.ThinksThisPass(false, 2, 7, 2)).IsFalse();

        // Over any stretch of passes each bot thinks its share, and the two bots on different passes
        var first = Enumerable.Range(0, 10).Count(pass => AAEmu.Game.Core.Managers.BotManager.ThinksThisPass(false, pass, 7, 2));
        var second = Enumerable.Range(0, 10).Count(pass => AAEmu.Game.Core.Managers.BotManager.ThinksThisPass(false, pass, 8, 2));
        await Assert.That(first).IsEqualTo(5);
        await Assert.That(second).IsEqualTo(5);
    }

    [Test]
    [Arguments(true, false, false, false, false, 3f, true)]
    [Arguments(false, false, false, false, false, 3f, false)]
    [Arguments(true, true, false, false, false, 3f, false)]
    [Arguments(true, false, true, false, false, 3f, false)]
    [Arguments(true, false, false, true, false, 3f, false)]
    [Arguments(true, false, false, false, true, 3f, false)]
    [Arguments(true, false, false, false, false, 40f, false)]
    public async Task ShouldAcceptTrade_BusyFarOrABot_IsTurnedDown(bool enabled, bool fighting, bool inDuel, bool trading, bool fromBot,
        float distance, bool expected)
    {
        await Assert.That(BotSocial.ShouldAcceptTrade(enabled, fighting, inDuel, trading, fromBot, distance)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsJunk_QuestItemsAndMounts_AreKept()
    {
        var ore = new ItemTemplate { Sellable = true, Refund = 5 };

        await Assert.That(BotOutfitter.IsJunk(ore, false)).IsTrue();
        await Assert.That(BotOutfitter.IsJunk(ore, true)).IsFalse();
        await Assert.That(BotOutfitter.IsJunk(null, false)).IsFalse();
        await Assert.That(BotOutfitter.IsJunk(new ItemTemplate { Sellable = false }, false)).IsFalse();
        await Assert.That(BotOutfitter.IsJunk(new ItemTemplate { Sellable = true, LootQuestId = 3 }, false)).IsFalse();
        await Assert.That(BotOutfitter.IsJunk(new SummonMateTemplate { Sellable = true }, false)).IsFalse();
    }
}
