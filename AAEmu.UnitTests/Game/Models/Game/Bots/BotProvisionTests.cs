using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotProvisionTests
{
    private static BotProvision Item(uint id, BotProvisionKind kind, int level, int price, UnitAttribute gain, int amount)
    {
        return new BotProvision(id, kind, id + 1000, level, price, true, new Dictionary<UnitAttribute, int> { [gain] = amount });
    }

    [Test]
    [Arguments(13, BotProvisionKind.Meal)]
    [Arguments(12, BotProvisionKind.Potion)]
    [Arguments(114, BotProvisionKind.Potion)]
    [Arguments(120, BotProvisionKind.Scroll)]
    public async Task KindOf_KnownCategories_GivesTheKind(int category, BotProvisionKind expected)
    {
        await Assert.That(BotProvisionRules.KindOf(category)).IsEqualTo(expected);
        await Assert.That(BotProvisionRules.KindOf(1)).IsNull();
    }

    [Test]
    public async Task Pick_StrongestPotionIsForAHigherLevel_TakesTheBestOneForItsLevel()
    {
        BotProvision[] potions =
        [
            Item(1, BotProvisionKind.Potion, 30, 100, UnitAttribute.Armor, 100),
            Item(2, BotProvisionKind.Potion, 40, 200, UnitAttribute.Armor, 200),
            Item(3, BotProvisionKind.Potion, 50, 300, UnitAttribute.Armor, 300)
        ];

        await Assert.That(BotProvisionRules.Pick(potions, BotProvisionKind.Potion, [UnitAttribute.Armor], 42, 2000)?.ItemId).IsEqualTo(2u);
        await Assert.That(BotProvisionRules.Pick(potions, BotProvisionKind.Potion, [UnitAttribute.Armor], 55, 200)?.ItemId).IsEqualTo(2u);
        await Assert.That(BotProvisionRules.Pick(potions, BotProvisionKind.Potion, [UnitAttribute.Armor], 20, 2000)).IsNull();
    }

    [Test]
    public async Task Pick_Meals_GetBetterWithTheLevel()
    {
        var meals = Enumerable.Range(1, 5).Select(i => Item((uint)i, BotProvisionKind.Meal, 1, 100, UnitAttribute.Str, i * 10)).ToList();

        await Assert.That(BotProvisionRules.Pick(meals, BotProvisionKind.Meal, [UnitAttribute.Str], 5, 2000)?.ItemId).IsEqualTo(1u);
        await Assert.That(BotProvisionRules.Pick(meals, BotProvisionKind.Meal, [UnitAttribute.Str], 55, 2000)?.ItemId).IsEqualTo(5u);
    }

    [Test]
    public async Task Pick_FirstWishIsNotOffered_TakesWhatHelpsWithTheNext()
    {
        BotProvision[] scrolls = [Item(1, BotProvisionKind.Scroll, 1, 100, UnitAttribute.Str, 5), Item(2, BotProvisionKind.Scroll, 1, 100, UnitAttribute.Armor, 5)];

        await Assert.That(BotProvisionRules.Pick(scrolls, BotProvisionKind.Scroll, [UnitAttribute.Spi, UnitAttribute.Armor], 50, 2000)?.ItemId).IsEqualTo(2u);
    }

    [Test]
    public async Task Wishes_EveryRole_WantsWhatItsRoleNeedsFirst()
    {
        await Assert.That(BotProvisionRules.Wishes(BotRole.Healer, AbilityType.Love)[0]).IsEqualTo(UnitAttribute.Spi);
        await Assert.That(BotProvisionRules.Wishes(BotRole.Damage, AbilityType.Wild)[0]).IsEqualTo(UnitAttribute.Dex);
        await Assert.That(BotProvisionRules.Wishes(BotRole.Damage, AbilityType.Magic)[0]).IsEqualTo(UnitAttribute.Int);
        await Assert.That(BotProvisionRules.Wishes(BotRole.Tank, AbilityType.Adamant)[0]).IsNotEqualTo(UnitAttribute.Str);
    }

    [Test]
    public async Task HelpsInFight_VocationScroll_IsNotForFights()
    {
        await Assert.That(BotProvisionRules.HelpsInFight([UnitAttribute.Str])).IsTrue();
        await Assert.That(BotProvisionRules.HelpsInFight([UnitAttribute.MoveSpeedMul])).IsFalse();
        await Assert.That(BotProvisionRules.HelpsInFight([])).IsFalse();
    }
}
