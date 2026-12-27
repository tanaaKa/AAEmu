using AAEmu.Game.Models.Game.Quests;
using AAEmu.Game.Models.Game.Quests.Acts;
using AAEmu.Game.Models.Game.Quests.Static;
using AAEmu.Game.Models.Game.Quests.Templates;

namespace AAEmu.Game.Models.Game.Bots;

public enum BotQuestTaskKind
{
    /// <summary>Nothing the bot can do, the quest moves on by itself or not at all</summary>
    Wait,

    /// <summary>Kill NPCs: one template, a monster group, or whatever drops an item</summary>
    Hunt,

    /// <summary>Talk to an NPC</summary>
    Talk,

    /// <summary>Use a doodad in the world</summary>
    UseDoodad,

    /// <summary>Hand the quest in at an NPC</summary>
    ReportNpc,

    /// <summary>Hand the quest in at a doodad</summary>
    ReportDoodad,

    /// <summary>Hand the quest in from the quest journal, wherever the bot stands</summary>
    ReportJournal
}

/// <summary>
/// The next thing a bot has to do for a quest
/// </summary>
/// <param name="Kind">What to do</param>
/// <param name="TargetId">NPC or doodad template id, 0 when the targets come from a group or an item</param>
/// <param name="GroupId">Quest monster group to hunt, 0 when not used</param>
/// <param name="ItemId">Item to get from kills, 0 when not used</param>
/// <param name="ComponentId">Quest component the objective belongs to</param>
/// <param name="ActId">Quest act of the objective</param>
public readonly record struct BotQuestTask(
    BotQuestTaskKind Kind,
    uint TargetId = 0,
    uint GroupId = 0,
    uint ItemId = 0,
    uint ComponentId = 0,
    uint ActId = 0);

/// <summary>
/// What the bots understand of a quest template. Reads templates only, so it can be tested without a world.
/// </summary>
public static class BotQuestRules
{
    /// <summary>
    /// True when a quest is not too hard and not too far below a character to be worth doing
    /// </summary>
    public static bool IsLevelFit(int questLevel, int characterLevel, int maxLevelsBelow)
    {
        if (questLevel <= 0)
            return true;

        return questLevel <= characterLevel && questLevel >= characterLevel - maxLevelsBelow;
    }

    /// <summary>
    /// Template ids of the NPCs that hand out a quest
    /// </summary>
    public static IEnumerable<uint> GiverNpcIds(QuestTemplate template)
    {
        foreach (var component in template.GetComponents(QuestComponentKind.Start))
        {
            foreach (var act in component.ActTemplates)
            {
                if (act is QuestActConAcceptNpc { NpcId: > 0 } accept)
                    yield return accept.NpcId;
            }
        }
    }

    /// <summary>
    /// True when the quest itself hands the character an item at the start
    /// </summary>
    public static bool SuppliesItem(QuestTemplate template, uint itemId)
    {
        foreach (var component in template.GetComponents(QuestComponentKind.Supply))
        {
            foreach (var act in component.ActTemplates)
            {
                if (act is QuestActSupplyItem supply && supply.ItemId == itemId)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when a bot can do every part of a quest: take it from an NPC, do its objectives and hand it in.
    /// Anything with an act the bots do not know is left alone, a quest a bot cannot finish would sit in its journal for good.
    /// </summary>
    /// <param name="template">Quest to judge</param>
    /// <param name="itemHasSource">Says whether the bots know where an item comes from</param>
    public static bool IsSupported(QuestTemplate template, Func<uint, bool> itemHasSource)
    {
        // Repeatable quests would be taken again and again, and the fail and timer steps are not handled
        if (template.Repeatable || template.GetComponents(QuestComponentKind.Fail).Length > 0)
            return false;

        if (!GiverNpcIds(template).Any())
            return false;

        foreach (var component in template.GetComponents(QuestComponentKind.Start))
        {
            foreach (var act in component.ActTemplates)
            {
                if (act is not QuestActConAcceptNpc)
                    return false;
            }
        }

        foreach (var component in template.GetComponents(QuestComponentKind.Progress))
        {
            foreach (var act in component.ActTemplates)
            {
                switch (act)
                {
                    case QuestActObjMonsterHunt { NpcId: > 0 }:
                    case QuestActObjMonsterGroupHunt { QuestMonsterGroupId: > 0 }:
                    case QuestActObjTalk { NpcId: > 0 }:
                    case QuestActObjInteraction { DoodadId: > 0 }:
                    case QuestActObjAlias:
                    case QuestActCheckCompleteComponent:
                        break;
                    case QuestActObjItemGather gather:
                        if (gather.HighlightDoodadId == 0 && !SuppliesItem(template, gather.ItemId) && !itemHasSource(gather.ItemId))
                            return false;
                        break;
                    default:
                        return false;
                }
            }
        }

        foreach (var component in template.GetComponents(QuestComponentKind.Ready))
        {
            foreach (var act in component.ActTemplates)
            {
                if (act is not (QuestActConReportNpc or QuestActConReportDoodad or QuestActConReportJournal or QuestActConAutoComplete))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// How an objective act is worked on
    /// </summary>
    /// <returns>A task of kind Wait for acts that are not objectives</returns>
    public static BotQuestTask ObjectiveTask(QuestTemplate template, QuestActTemplate act)
    {
        var componentId = act.ParentComponent?.Id ?? 0;
        return act switch
        {
            QuestActObjMonsterHunt hunt => new BotQuestTask(BotQuestTaskKind.Hunt, hunt.NpcId, ComponentId: componentId, ActId: act.ActId),
            QuestActObjMonsterGroupHunt group => new BotQuestTask(BotQuestTaskKind.Hunt, GroupId: group.QuestMonsterGroupId, ComponentId: componentId, ActId: act.ActId),
            QuestActObjTalk talk => new BotQuestTask(BotQuestTaskKind.Talk, talk.NpcId, ComponentId: componentId, ActId: act.ActId),
            QuestActObjInteraction interaction => new BotQuestTask(BotQuestTaskKind.UseDoodad, interaction.DoodadId, ComponentId: componentId, ActId: act.ActId),
            QuestActObjItemGather { HighlightDoodadId: > 0 } gather => new BotQuestTask(BotQuestTaskKind.UseDoodad, gather.HighlightDoodadId, ItemId: gather.ItemId, ComponentId: componentId, ActId: act.ActId),
            QuestActObjItemGather gather when !SuppliesItem(template, gather.ItemId) => new BotQuestTask(BotQuestTaskKind.Hunt, ItemId: gather.ItemId, ComponentId: componentId, ActId: act.ActId),
            _ => new BotQuestTask(BotQuestTaskKind.Wait)
        };
    }

    /// <summary>
    /// How many of an objective a bot has to reach before the objective is done
    /// </summary>
    public static int ObjectiveGoal(QuestTemplate template, QuestActTemplate act)
    {
        // Score quests count points over all their objectives, no single one of them is ever done
        if (template.Score > 0)
            return int.MaxValue;

        return act is QuestActObjTalk ? 1 : Math.Max(1, act.Count);
    }

    /// <summary>
    /// Where a finished quest is handed in
    /// </summary>
    /// <param name="template">Quest to hand in</param>
    /// <param name="isActive">Says whether a component applies to the character, quests have different ends per race</param>
    public static BotQuestTask ReportTask(QuestTemplate template, Func<QuestComponentTemplate, bool> isActive)
    {
        var journal = false;
        foreach (var component in template.GetComponents(QuestComponentKind.Ready))
        {
            if (!isActive(component))
                continue;

            foreach (var act in component.ActTemplates)
            {
                switch (act)
                {
                    case QuestActConReportNpc { NpcId: > 0 } npc:
                        return new BotQuestTask(BotQuestTaskKind.ReportNpc, npc.NpcId, ComponentId: component.Id, ActId: act.ActId);
                    case QuestActConReportDoodad { DoodadId: > 0 } doodad:
                        return new BotQuestTask(BotQuestTaskKind.ReportDoodad, doodad.DoodadId, ComponentId: component.Id, ActId: act.ActId);
                    case QuestActConReportJournal:
                        journal = true;
                        break;
                }
            }
        }

        return new BotQuestTask(journal ? BotQuestTaskKind.ReportJournal : BotQuestTaskKind.Wait);
    }

    /// <summary>
    /// Everybody a quest sends the character to, to talk or to hand in
    /// </summary>
    /// <param name="template">Quest to look at</param>
    /// <param name="isActive">Says whether a component applies to the character, quests have different ends per race</param>
    public static IEnumerable<uint> NpcsToVisit(QuestTemplate template, Func<QuestComponentTemplate, bool> isActive)
    {
        foreach (var component in template.GetComponents(QuestComponentKind.Progress))
        {
            if (!isActive(component))
                continue;

            foreach (var act in component.ActTemplates)
            {
                if (act is QuestActObjTalk { NpcId: > 0 } talk)
                    yield return talk.NpcId;
            }
        }

        var report = ReportTask(template, isActive);
        if (report.Kind == BotQuestTaskKind.ReportNpc)
            yield return report.TargetId;
    }

    /// <summary>
    /// How far from its hunting ground a bot may be before it is called back, it wanders around there between two fights
    /// </summary>
    public static float HuntReach(float grindRadius, bool roams, float roamRadius)
    {
        return Math.Max(grindRadius * 0.5f, roams ? roamRadius + 5f : 0f);
    }

    /// <summary>
    /// Whether it is time to give up on using objects for a quest that does not get any further by it
    /// </summary>
    /// <param name="refused">Uses the game refused since the quest last got further</param>
    /// <param name="uses">All uses since then</param>
    public static bool IsFutile(int refused, int uses)
    {
        return refused >= 3 || uses >= 15;
    }

    /// <summary>
    /// Which reward to ask for: the first one when the quest lets the player choose, otherwise none
    /// </summary>
    public static int SelectedReward(QuestTemplate template)
    {
        foreach (var component in template.Components.Values)
        {
            foreach (var act in component.ActTemplates)
            {
                if (act is QuestActSupplySelectiveItem)
                    return 1;
            }
        }

        return 0;
    }
}
