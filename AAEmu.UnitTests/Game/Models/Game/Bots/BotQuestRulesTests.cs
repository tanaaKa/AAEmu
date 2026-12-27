using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Quests.Acts;
using AAEmu.Game.Models.Game.Quests.Static;
using AAEmu.Game.Models.Game.Quests.Templates;
using Jitter2.LinearMath;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotQuestRulesTests
{
    private const uint GiverNpc = 100;
    private const uint ReportNpc = 101;
    private const uint WolfNpc = 200;
    private const uint PeltItem = 300;

    private static uint s_nextId = 1;

    private static QuestTemplate NewQuest()
    {
        return new QuestTemplate { Id = 1, Level = 5 };
    }

    private static QuestComponentTemplate AddComponent(QuestTemplate quest, QuestComponentKind kind)
    {
        var component = new QuestComponentTemplate(quest) { Id = s_nextId++, KindId = kind };
        quest.Components.Add(component.Id, component);
        return component;
    }

    private static T AddAct<T>(QuestComponentTemplate component, T act) where T : QuestActTemplate
    {
        act.ActId = s_nextId++;
        component.ActTemplates.Add(act);
        return act;
    }

    /// <summary>
    /// A quest taken from one NPC and handed in at another, with nothing to do in between
    /// </summary>
    private static QuestTemplate DeliveryQuest()
    {
        var quest = NewQuest();
        var start = AddComponent(quest, QuestComponentKind.Start);
        AddAct(start, new QuestActConAcceptNpc(start) { NpcId = GiverNpc });
        var ready = AddComponent(quest, QuestComponentKind.Ready);
        AddAct(ready, new QuestActConReportNpc(ready) { NpcId = ReportNpc });
        return quest;
    }

    [Test]
    [Arguments(5, 5, 8, true)]
    [Arguments(5, 13, 8, true)]
    [Arguments(5, 14, 8, false)]
    [Arguments(6, 5, 8, false)]
    [Arguments(0, 30, 8, true)]
    public async Task IsLevelFit_QuestAndCharacterLevel_AllowsQuestsAtOrSomewhatBelowTheCharacter(int questLevel, int characterLevel, int maxBelow, bool expected)
    {
        await Assert.That(BotQuestRules.IsLevelFit(questLevel, characterLevel, maxBelow)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsSupported_DeliveryQuest_IsSupported()
    {
        var quest = DeliveryQuest();

        await Assert.That(BotQuestRules.IsSupported(quest, _ => false)).IsTrue();
        await Assert.That(BotQuestRules.GiverNpcIds(quest)).IsEquivalentTo([GiverNpc]);
    }

    [Test]
    public async Task NpcsToVisit_TalkAndReport_AreBothOnTheWay()
    {
        var quest = DeliveryQuest();
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        AddAct(progress, new QuestActObjTalk(progress) { NpcId = GiverNpc });

        await Assert.That(BotQuestRules.NpcsToVisit(quest, _ => true)).IsEquivalentTo([GiverNpc, ReportNpc]);
        await Assert.That(BotQuestRules.NpcsToVisit(quest, component => component != progress)).IsEquivalentTo([ReportNpc]);
    }

    [Test]
    [Arguments(40f, false, 60f, 20f)]
    [Arguments(40f, true, 60f, 65f)]
    [Arguments(200f, true, 60f, 100f)]
    public async Task HuntReach_BotThatRoams_IsNotCalledBackFromItsRound(float grindRadius, bool roams, float roamRadius, float expected)
    {
        await Assert.That(BotQuestRules.HuntReach(grindRadius, roams, roamRadius)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsSupported_KillQuest_IsSupported()
    {
        var quest = DeliveryQuest();
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        AddAct(progress, new QuestActObjMonsterHunt(progress) { NpcId = WolfNpc, Count = 5 });

        await Assert.That(BotQuestRules.IsSupported(quest, _ => false)).IsTrue();
    }

    [Test]
    public async Task IsSupported_QuestNotStartedByNpc_IsNotSupported()
    {
        var quest = NewQuest();
        var start = AddComponent(quest, QuestComponentKind.Start);
        AddAct(start, new QuestActConAcceptItem(start));

        await Assert.That(BotQuestRules.IsSupported(quest, _ => true)).IsFalse();
    }

    [Test]
    public async Task IsSupported_RepeatableQuest_IsNotSupported()
    {
        var quest = DeliveryQuest();
        quest.Repeatable = true;

        await Assert.That(BotQuestRules.IsSupported(quest, _ => true)).IsFalse();
    }

    [Test]
    public async Task IsSupported_ObjectiveTheBotsDoNotKnow_IsNotSupported()
    {
        var quest = DeliveryQuest();
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        AddAct(progress, new QuestActObjCraft(progress));

        await Assert.That(BotQuestRules.IsSupported(quest, _ => true)).IsFalse();
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(false, false)]
    public async Task IsSupported_ItemFromKills_DependsOnAKnownDropper(bool dropperKnown, bool expected)
    {
        var quest = DeliveryQuest();
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        AddAct(progress, new QuestActObjItemGather(progress) { ItemId = PeltItem, Count = 3 });

        await Assert.That(BotQuestRules.IsSupported(quest, item => dropperKnown && item == PeltItem)).IsEqualTo(expected);
    }

    [Test]
    public async Task IsSupported_ItemHandedOutByTheQuest_NeedsNoDropper()
    {
        var quest = DeliveryQuest();
        var supply = AddComponent(quest, QuestComponentKind.Supply);
        AddAct(supply, new QuestActSupplyItem(supply) { ItemId = PeltItem, Count = 1 });
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        var gather = AddAct(progress, new QuestActObjItemGather(progress) { ItemId = PeltItem, Count = 1 });

        await Assert.That(BotQuestRules.IsSupported(quest, _ => false)).IsTrue();
        await Assert.That(BotQuestRules.ObjectiveTask(quest, gather).Kind).IsEqualTo(BotQuestTaskKind.Wait);
    }

    [Test]
    public async Task ObjectiveTask_KillObjective_HuntsThatNpc()
    {
        var quest = DeliveryQuest();
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        var hunt = AddAct(progress, new QuestActObjMonsterHunt(progress) { NpcId = WolfNpc, Count = 5 });

        var task = BotQuestRules.ObjectiveTask(quest, hunt);

        await Assert.That(task.Kind).IsEqualTo(BotQuestTaskKind.Hunt);
        await Assert.That(task.TargetId).IsEqualTo(WolfNpc);
        await Assert.That(task.ComponentId).IsEqualTo(progress.Id);
        await Assert.That(task.ActId).IsEqualTo(hunt.ActId);
        await Assert.That(BotQuestRules.ObjectiveGoal(quest, hunt)).IsEqualTo(5);
    }

    [Test]
    public async Task ObjectiveTask_ItemWithHighlightedDoodad_UsesTheDoodad()
    {
        var quest = DeliveryQuest();
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        var gather = AddAct(progress, new QuestActObjItemGather(progress) { ItemId = PeltItem, HighlightDoodadId = 77, Count = 2 });

        var task = BotQuestRules.ObjectiveTask(quest, gather);

        await Assert.That(task.Kind).IsEqualTo(BotQuestTaskKind.UseDoodad);
        await Assert.That(task.TargetId).IsEqualTo(77u);
    }

    [Test]
    public async Task ObjectiveTask_ItemWithoutDoodad_HuntsForTheItem()
    {
        var quest = DeliveryQuest();
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        var gather = AddAct(progress, new QuestActObjItemGather(progress) { ItemId = PeltItem, Count = 2 });

        var task = BotQuestRules.ObjectiveTask(quest, gather);

        await Assert.That(task.Kind).IsEqualTo(BotQuestTaskKind.Hunt);
        await Assert.That(task.TargetId).IsEqualTo(0u);
        await Assert.That(task.ItemId).IsEqualTo(PeltItem);
    }

    [Test]
    public async Task ObjectiveGoal_ScoreQuest_IsNeverReachedByOneObjective()
    {
        var quest = DeliveryQuest();
        quest.Score = 10;
        var progress = AddComponent(quest, QuestComponentKind.Progress);
        var hunt = AddAct(progress, new QuestActObjMonsterHunt(progress) { NpcId = WolfNpc, Count = 2 });

        await Assert.That(BotQuestRules.ObjectiveGoal(quest, hunt)).IsEqualTo(int.MaxValue);
    }

    [Test]
    public async Task ReportTask_QuestHandedInAtNpc_GoesToThatNpc()
    {
        var task = BotQuestRules.ReportTask(DeliveryQuest(), _ => true);

        await Assert.That(task.Kind).IsEqualTo(BotQuestTaskKind.ReportNpc);
        await Assert.That(task.TargetId).IsEqualTo(ReportNpc);
    }

    [Test]
    public async Task ReportTask_TwoEndingsOneForAnotherRace_TakesTheOneThatApplies()
    {
        var quest = DeliveryQuest();
        var other = AddComponent(quest, QuestComponentKind.Ready);
        AddAct(other, new QuestActConReportNpc(other) { NpcId = 999 });

        var task = BotQuestRules.ReportTask(quest, component => component.Id == other.Id);

        await Assert.That(task.TargetId).IsEqualTo(999u);
    }

    [Test]
    public async Task ReportTask_QuestThatEndsByItself_Waits()
    {
        var quest = NewQuest();
        var start = AddComponent(quest, QuestComponentKind.Start);
        AddAct(start, new QuestActConAcceptNpc(start) { NpcId = GiverNpc });
        var ready = AddComponent(quest, QuestComponentKind.Ready);
        AddAct(ready, new QuestActConAutoComplete(ready));

        await Assert.That(BotQuestRules.ReportTask(quest, _ => true).Kind).IsEqualTo(BotQuestTaskKind.Wait);
    }

    [Test]
    public async Task SelectedReward_QuestWithAChoice_TakesTheFirst()
    {
        var quest = DeliveryQuest();
        await Assert.That(BotQuestRules.SelectedReward(quest)).IsEqualTo(0);

        var reward = AddComponent(quest, QuestComponentKind.Reward);
        AddAct(reward, new QuestActSupplySelectiveItem(reward) { ItemId = 1 });
        AddAct(reward, new QuestActSupplySelectiveItem(reward) { ItemId = 2 });

        await Assert.That(BotQuestRules.SelectedReward(quest)).IsEqualTo(1);
    }

    [Test]
    [Arguments("DoodadFuncOreMine", true)]
    [Arguments("DoodadFuncCutdown", true)]
    [Arguments("DoodadFuncFruitPick", true)]
    [Arguments("DoodadFuncLootItem", false)]
    [Arguments("DoodadFuncBuyFish", false)]
    [Arguments("doodadfuncoremine", false)]
    [Arguments(null, false)]
    public async Task IsGatherFunc_DoodadFuncType_OnlyGatheringCounts(string funcType, bool expected)
    {
        await Assert.That(BotGatherer.IsGatherFunc(funcType)).IsEqualTo(expected);
    }

    [Test]
    public async Task ApproachPoint_FarFromTarget_StopsTheStandOffShortOnTheWalkersSide()
    {
        var point = BotSteering.ApproachPoint(new JVector(10, 0, 5), new JVector(0, 0, 7), 2f);

        await Assert.That(point.X).IsEqualTo(2f).Within(0.001f);
        await Assert.That(point.Y).IsEqualTo(0f).Within(0.001f);
        await Assert.That(point.Z).IsEqualTo(7f).Within(0.001f);
    }

    [Test]
    [Arguments(true, false, false, 100, 5f, true)]
    [Arguments(false, false, false, 100, 5f, false)]
    [Arguments(true, true, false, 100, 5f, false)]
    [Arguments(true, false, true, 100, 5f, false)]
    [Arguments(true, false, false, 49, 5f, false)]
    [Arguments(true, false, false, 100, 31f, false)]
    public async Task ShouldAcceptDuel_BotState_TakesADuelOnlyWhenFreeHealthyAndNear(bool enabled, bool fighting, bool inDuel, int health, float distance, bool expected)
    {
        await Assert.That(BotSocial.ShouldAcceptDuel(enabled, fighting, inDuel, health, 50, distance)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(10, 1, 8, 3, true)]
    [Arguments(8, 3, 8, 2, true)]
    [Arguments(8, 2, 8, 2, false)]
    [Arguments(7, 5, 8, 1, false)]
    public async Task IsUpgrade_LevelAndGrade_HigherLevelWinsThenHigherGrade(int level, byte grade, int wornLevel, byte wornGrade, bool expected)
    {
        await Assert.That(BotOutfitter.IsUpgrade(level, grade, wornLevel, wornGrade)).IsEqualTo(expected);
    }

    [Test]
    public async Task ArmorTypeOf_MainTree_FightersPlateRoguesLeatherOthersCloth()
    {
        await Assert.That(BotOutfitter.ArmorTypeOf(AAEmu.Game.Models.Game.Skills.AbilityType.Fight)).IsEqualTo(BotOutfitter.Plate);
        await Assert.That(BotOutfitter.ArmorTypeOf(AAEmu.Game.Models.Game.Skills.AbilityType.Wild)).IsEqualTo(BotOutfitter.Leather);
        await Assert.That(BotOutfitter.ArmorTypeOf(AAEmu.Game.Models.Game.Skills.AbilityType.Love)).IsEqualTo(BotOutfitter.Cloth);
    }

    [Test]
    [Arguments(BotOutfitter.Plate, 20, BotOutfitter.Cloth, 30, true)]
    [Arguments(BotOutfitter.Plate, 19, BotOutfitter.Cloth, 30, false)]
    [Arguments(BotOutfitter.Plate, 30, BotOutfitter.Plate, 30, false)]
    [Arguments(BotOutfitter.Cloth, 31, BotOutfitter.Cloth, 30, true)]
    [Arguments(BotOutfitter.Cloth, 50, BotOutfitter.Plate, 30, false)]
    [Arguments(BotOutfitter.Leather, 50, BotOutfitter.Cloth, 30, false)]
    public async Task IsBetterArmor_ForAFighter_PlateComesFirst(uint type, int level, uint wornType, int wornLevel, bool expected)
    {
        await Assert.That(BotOutfitter.IsBetterArmor(BotOutfitter.Plate, type, level, 0, wornType, wornLevel, 0)).IsEqualTo(expected);
    }

    [Test]
    public async Task ArmorSlot_SlotType_MapsArmorAndNothingElse()
    {
        await Assert.That(BotOutfitter.ArmorSlot(1)).IsEqualTo(AAEmu.Game.Models.Game.Items.EquipmentItemSlot.Head);
        await Assert.That(BotOutfitter.ArmorSlot(7)).IsEqualTo(AAEmu.Game.Models.Game.Items.EquipmentItemSlot.Feet);
        await Assert.That(BotOutfitter.ArmorSlot(14)).IsNull();
        await Assert.That(BotOutfitter.ArmorSlot(30)).IsNull();
    }

    [Test]
    public async Task PickJunk_NearlyFullBag_ThrowsOutTheCheapestUntilThereIsRoom()
    {
        (ulong, long)[] stacks = [(1, 500), (2, 10), (3, 0), (4, 90)];

        await Assert.That(BotOutfitter.PickJunk(stacks, 3, 5, 10)).IsEquivalentTo(new ulong[] { 3, 2 });
        await Assert.That(BotOutfitter.PickJunk(stacks, 5, 5, 10)).IsEmpty();
        await Assert.That(BotOutfitter.PickJunk(stacks, 0, 10, 1)).IsEquivalentTo(new ulong[] { 3 });
    }

    [Test]
    [Arguments("Triple Slash", BotSkillUse.Attack)]
    [Arguments("triple slash", BotSkillUse.Attack)]
    [Arguments("Ollo’s Hammer", BotSkillUse.Attack)]
    [Arguments("Whirlwind Slash", BotSkillUse.AttackNear)]
    [Arguments("Thwart", BotSkillUse.SelfBuff)]
    [Arguments("Antithesis", BotSkillUse.SelfHeal)]
    [Arguments("Play Dead", BotSkillUse.Avoid)]
    public async Task TryFind_KnownSkillName_GivesItsRuleWhateverTheSpelling(string name, BotSkillUse expected)
    {
        await Assert.That(BotRotations.TryFind(name, out var rule)).IsTrue();
        await Assert.That(rule.Use).IsEqualTo(expected);
    }

    [Test]
    [Arguments("Some Skill From A Later Patch")]
    [Arguments("")]
    [Arguments(null)]
    public async Task TryFind_UnknownSkillName_FindsNothing(string name)
    {
        await Assert.That(BotRotations.TryFind(name, out _)).IsFalse();
    }

    [Test]
    public async Task Rules_Table_HasNoSkillListedTwice()
    {
        var names = BotRotations.Rules.Select(rule => rule.Name.ToLowerInvariant()).ToList();

        await Assert.That(names.Distinct().Count()).IsEqualTo(names.Count);
    }

    [Test]
    public async Task ApproachPoint_AlreadyCloseEnough_StaysWhereItIs()
    {
        var from = new JVector(1, 1, 5);

        await Assert.That(BotSteering.ApproachPoint(from, new JVector(0, 0, 7), 2f)).IsEqualTo(from);
    }

    [Test]
    [Arguments(0, 1, false)]
    [Arguments(2, 14, false)]
    [Arguments(3, 3, true)]
    [Arguments(0, 15, true)]
    public async Task IsFutile_CountsRefusedAndUselessUses(int refused, int uses, bool expected)
    {
        await Assert.That(BotQuestRules.IsFutile(refused, uses)).IsEqualTo(expected);
    }
}
