using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotLevelerTests
{
    private static BotGearCandidate Armor(uint id, int level, EquipmentItemSlot slot = EquipmentItemSlot.Chest, uint kind = 1, int requirement = 0, byte gender = 0)
    {
        return new BotGearCandidate(id, slot, false, kind, level, requirement, gender);
    }

    private static BotSpawnCandidate Place(uint npcId, int level)
    {
        return new BotSpawnCandidate(npcId, level, npcId * 10f, npcId * 20f, 100f);
    }

    [Test]
    public async Task PickLevel_DefaultRange_IsLevelOne()
    {
        await Assert.That(BotLeveler.PickLevel(1, 1, 55, 2.0, 0.99)).IsEqualTo(1);
    }

    [Test]
    [Arguments(0.0, 10)]
    [Arguments(0.5, 30)]
    [Arguments(0.999, 50)]
    public async Task PickLevel_EvenSpread_CoversTheWholeRange(double roll, int expected)
    {
        await Assert.That(BotLeveler.PickLevel(10, 50, 55, 1.0, roll)).IsEqualTo(expected);
    }

    [Test]
    public async Task PickLevel_AnyRoll_StaysInsideTheRange()
    {
        var random = new Random(3);
        for (var i = 0; i < 500; i++)
        {
            var level = BotLeveler.PickLevel(5, 40, 55, 2.0, random.NextDouble());

            await Assert.That(level >= 5 && level <= 40).IsTrue();
        }

        await Assert.That(BotLeveler.PickLevel(5, 40, 55, 2.0, 1.0)).IsEqualTo(40);
        await Assert.That(BotLeveler.PickLevel(5, 40, 55, 2.0, -1.0)).IsEqualTo(5);
    }

    [Test]
    public async Task PickLevel_BiasOfTwo_PutsHalfTheBotsInTheLowestQuarter()
    {
        var random = new Random(11);
        var low = 0;
        const int Total = 4000;
        for (var i = 0; i < Total; i++)
        {
            if (BotLeveler.PickLevel(1, 40, 55, 2.0, random.NextDouble()) <= 10)
                low++;
        }

        await Assert.That(low > Total * 0.45 && low < Total * 0.55).IsTrue();
    }

    [Test]
    public async Task PickLevel_RangeAboveTheLevelCap_StopsAtTheCap()
    {
        await Assert.That(BotLeveler.PickLevel(1, 90, 55, 1.0, 0.999)).IsEqualTo(55);
        await Assert.That(BotLeveler.PickLevel(70, 90, 55, 1.0, 0.5)).IsEqualTo(55);
    }

    [Test]
    public async Task PickLevel_LimitsTheWrongWayRoundOrBelowOne_AreSetRight()
    {
        await Assert.That(BotLeveler.PickLevel(30, 10, 55, 1.0, 0.0)).IsEqualTo(10);
        await Assert.That(BotLeveler.PickLevel(30, 10, 55, 1.0, 0.999)).IsEqualTo(30);
        await Assert.That(BotLeveler.PickLevel(-5, 0, 55, 1.0, 0.5)).IsEqualTo(1);
        await Assert.That(BotLeveler.PickLevel(1, 20, 0, 0.0, 0.999)).IsEqualTo(20);
    }

    [Test]
    [Arguments(1, 1)]
    [Arguments(4, 1)]
    [Arguments(5, 2)]
    [Arguments(9, 2)]
    [Arguments(10, 3)]
    [Arguments(55, 3)]
    public async Task TreeCount_Level_GivesTheTreesAPlayerHasChosenByThen(int level, int expected)
    {
        await Assert.That(BotLeveler.TreeCount(level)).IsEqualTo(expected);
    }

    [Test]
    public async Task PickTree_SomeTaken_NeverGivesATreeTwice()
    {
        AbilityType[] pool = [AbilityType.Fight, AbilityType.Magic, AbilityType.Love, AbilityType.None, AbilityType.General];
        AbilityType[] taken = [AbilityType.Fight];

        for (var pick = -3; pick < 10; pick++)
        {
            var tree = BotLeveler.PickTree(pool, taken, pick);

            await Assert.That(tree == AbilityType.Magic || tree == AbilityType.Love).IsTrue();
        }
    }

    [Test]
    public async Task PickTree_AllTaken_GivesNone()
    {
        AbilityType[] pool = [AbilityType.Fight, AbilityType.Magic];

        await Assert.That(BotLeveler.PickTree(pool, pool, 7)).IsNull();
    }

    [Test]
    public async Task IsSeedGear_OrdinaryArmor_IsUsable()
    {
        await Assert.That(BotLeveler.IsSeedGear(new ArmorTemplate { Level = 20, Sellable = true })).IsTrue();
    }

    [Test]
    public async Task IsSeedGear_QuestTimedUnsellableOrLevellessItem_IsNot()
    {
        await Assert.That(BotLeveler.IsSeedGear(null)).IsFalse();
        await Assert.That(BotLeveler.IsSeedGear(new ArmorTemplate { Level = 20, Sellable = false })).IsFalse();
        await Assert.That(BotLeveler.IsSeedGear(new ArmorTemplate { Level = 0, Sellable = true })).IsFalse();
        await Assert.That(BotLeveler.IsSeedGear(new ArmorTemplate { Level = 20, Sellable = true, LootQuestId = 5 })).IsFalse();
        await Assert.That(BotLeveler.IsSeedGear(new ArmorTemplate { Level = 20, Sellable = true, ExpOnlineLifetime = 60 })).IsFalse();
        await Assert.That(BotLeveler.IsSeedGear(new ArmorTemplate { Level = 20, Sellable = true, ExpAbsLifetime = 60 })).IsFalse();
        await Assert.That(BotLeveler.IsSeedGear(new ArmorTemplate { Level = 20, Sellable = true, ExpDate = new DateTime(2030, 1, 1) })).IsFalse();
    }

    [Test]
    public async Task PickGear_SeveralLevels_TakesTheHighestNotAboveTheBot()
    {
        BotGearCandidate[] candidates = [Armor(1, 10), Armor(2, 20), Armor(3, 28), Armor(4, 34), Armor(5, 50)];

        var choice = BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, 0);

        await Assert.That(choice?.TemplateId).IsEqualTo(3u);
    }

    [Test]
    public async Task PickGear_OtherSlotKindOrWeapon_IsLeftOut()
    {
        BotGearCandidate[] candidates =
        [
            Armor(1, 30, EquipmentItemSlot.Legs),
            Armor(2, 30, kind: 3),
            new(3, EquipmentItemSlot.Chest, true, 1, 30, 0, 0),
            Armor(4, 12)
        ];

        var choice = BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, 0);

        await Assert.That(choice?.TemplateId).IsEqualTo(4u);
    }

    [Test]
    public async Task PickGear_LevelRequirementAboveTheBot_IsLeftOut()
    {
        BotGearCandidate[] candidates = [Armor(1, 25, requirement: 40), Armor(2, 20, requirement: 20)];

        var choice = BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, 0);

        await Assert.That(choice?.TemplateId).IsEqualTo(2u);
    }

    [Test]
    public async Task PickGear_NothingBetterThanWorn_KeepsWhatIsWorn()
    {
        BotGearCandidate[] candidates = [Armor(1, 10), Armor(2, 20)];

        await Assert.That(BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 20, 1, 0)).IsNull();
        await Assert.That(BotLeveler.PickGear([], EquipmentItemSlot.Chest, false, 1, 30, 0, 1, 0)).IsNull();
    }

    [Test]
    public async Task PickGear_ForTheOtherGender_IsLeftOut()
    {
        BotGearCandidate[] candidates = [Armor(1, 30, gender: 2), Armor(2, 20, gender: 1), Armor(3, 10)];

        await Assert.That(BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, 0)?.TemplateId).IsEqualTo(2u);
        await Assert.That(BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 2, 0)?.TemplateId).IsEqualTo(1u);
    }

    [Test]
    public async Task PickGear_SeveralOfTheBestLevel_PickDecidesAndNeverLeavesThem()
    {
        BotGearCandidate[] candidates = [Armor(9, 30), Armor(7, 30), Armor(8, 30), Armor(1, 29)];

        await Assert.That(BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, 0)?.TemplateId).IsEqualTo(7u);
        await Assert.That(BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, 1)?.TemplateId).IsEqualTo(8u);
        await Assert.That(BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, 5)?.TemplateId).IsEqualTo(9u);
        await Assert.That(BotLeveler.PickGear(candidates, EquipmentItemSlot.Chest, false, 1, 30, 1, 1, -1)?.Level).IsEqualTo(30);
    }

    [Test]
    public async Task PickSpawn_QuestsOfTheBotsLevel_PicksOnlyAmongThose()
    {
        BotSpawnCandidate[] candidates = [Place(1, 5), Place(2, 28), Place(3, 30), Place(4, 31), Place(5, 26), Place(6, 0)];

        for (var pick = 0; pick < 20; pick++)
        {
            var index = BotLeveler.PickSpawn(candidates, 30, 3, pick);

            await Assert.That(index == 1 || index == 2).IsTrue();
        }

        await Assert.That(BotLeveler.PickSpawn(candidates, 30, 3, 0)).IsEqualTo(1);
        await Assert.That(BotLeveler.PickSpawn(candidates, 30, 3, 1)).IsEqualTo(2);
    }

    [Test]
    public async Task PickSpawn_NoQuestNearTheBotsLevel_TakesTheHighestBelow()
    {
        BotSpawnCandidate[] candidates = [Place(1, 5), Place(2, 20), Place(3, 60), Place(4, 20), Place(5, 12)];

        await Assert.That(BotLeveler.PickSpawn(candidates, 50, 3, 0)).IsEqualTo(1);
        await Assert.That(BotLeveler.PickSpawn(candidates, 50, 3, 1)).IsEqualTo(3);
        await Assert.That(BotLeveler.PickSpawn(candidates, 50, 3, -1)).IsEqualTo(3);
    }

    [Test]
    public async Task PickSpawn_OnlyQuestsAboveTheBot_GivesNoPlace()
    {
        BotSpawnCandidate[] candidates = [Place(1, 31), Place(2, 50), Place(3, 0)];

        await Assert.That(BotLeveler.PickSpawn(candidates, 30, 3, 4)).IsEqualTo(-1);
        await Assert.That(BotLeveler.PickSpawn([], 30, 3, 4)).IsEqualTo(-1);
    }

    [Test]
    [Arguments(AbilityType.Illusion)]
    [Arguments(AbilityType.Adamant)]
    [Arguments(AbilityType.Will)]
    [Arguments(AbilityType.Romance)]
    [Arguments(AbilityType.Fight)]
    [Arguments(AbilityType.Love)]
    public async Task WeaponsOf_AnyTree_IsOneThatPlayersStartWith(AbilityType tree)
    {
        AbilityType[] withWeapons = [AbilityType.Fight, AbilityType.Death, AbilityType.Wild, AbilityType.Magic, AbilityType.Vocation, AbilityType.Love];

        await Assert.That(withWeapons).Contains(BotLeveler.WeaponsOf(tree));
    }

    [Test]
    public async Task Diagnostics_BeforeAnyBot_ReadsWithoutGameData()
    {
        await Assert.That(BotLeveler.Diagnostics).Contains("bots made above level 1");
    }
}
