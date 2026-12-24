using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotPackMakerRulesTests
{
    private static readonly (int Need, int Have, long UnitValue)[] s_nothingOwned = [(10, 0, 100), (5, 0, 200)];
    private static readonly (int Need, int Have, long UnitValue)[] s_oneKindOwned = [(10, 25, 100), (5, 0, 200)];
    private static readonly (int Need, int Have, long UnitValue)[] s_everythingOwned = [(10, 10, 100), (5, 9, 200)];
    private static readonly (int Need, int Have, long UnitValue)[] s_withoutValue = [(3, 1, 0), (1, 0, 0)];

    [Test]
    public async Task MaterialCost_NothingOwned_IsTheFullPrice()
    {
        await Assert.That(BotPackMakerRules.MaterialCost(6000, s_nothingOwned)).IsEqualTo(6000);
    }

    [Test]
    public async Task MaterialCost_OneKindOwned_LeavesOutItsShareAndNoMore()
    {
        await Assert.That(BotPackMakerRules.MaterialCost(6000, s_oneKindOwned)).IsEqualTo(3000);
    }

    [Test]
    public async Task MaterialCost_EverythingOwned_IsFree()
    {
        await Assert.That(BotPackMakerRules.MaterialCost(6000, s_everythingOwned)).IsEqualTo(0);
    }

    [Test]
    public async Task MaterialCost_MaterialsWithoutAValue_CountsThePieces()
    {
        await Assert.That(BotPackMakerRules.MaterialCost(400, s_withoutValue)).IsEqualTo(300);
    }

    [Test]
    public async Task MaterialCost_NoPriceOrNoMaterials_IsFree()
    {
        await Assert.That(BotPackMakerRules.MaterialCost(0, s_nothingOwned)).IsEqualTo(0);
        await Assert.That(BotPackMakerRules.MaterialCost(6000, [])).IsEqualTo(0);
    }
}
