using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.World;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Answers players' questions from the server's own game data: where an NPC or a mob is, what drops an item,
/// and who gives a quest. Built on first use from <see cref="BotQuestCatalog"/> and the game's English names.
/// Only things that are placed in the main world are known, so an answer always leads somewhere.
/// </summary>
public static class BotKnowledge
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>At most this many mobs are named for an item that many of them drop</summary>
    private const int MaxDroppersNamed = 3;

    private static readonly object s_buildLock = new();
    private static volatile BotNameIndex s_npcs;
    private static BotNameIndex s_items;
    private static BotNameIndex s_quests;
    private static int s_answered;
    private static int s_unknown;

    /// <summary>For the bot list: how many questions were answered and how many asked about something unknown</summary>
    public static string Diagnostics => s_npcs == null
        ? "not used yet"
        : $"{s_answered} answered, {s_unknown} not known, knows {s_npcs.Count} NPC, {s_items.Count} item and {s_quests.Count} quest names";

    /// <summary>
    /// Answers a chat line if it is a question the game data covers
    /// </summary>
    /// <param name="asker">The player who asked, places are described from where this player stands</param>
    /// <param name="message">The chat line</param>
    /// <param name="answer">What a bot can say back</param>
    public static bool TryAnswer(Character asker, string message, out string answer)
    {
        answer = null;
        if (!BotKnowledgeRules.TryParse(message, out var hint, out var subject))
            return false;

        try
        {
            var world = asker.ParentWorld;
            if (world == null || asker.Transform.InstanceId != WorldManager.DefaultInstanceId)
                return false;

            EnsureBuilt(world);

            answer = hint switch
            {
                BotQuestionHint.Item => AnswerItem(asker, world, subject) ?? AnswerNpc(asker, world, subject),
                BotQuestionHint.Quest => AnswerQuest(asker, world, subject),
                _ => AnswerNpc(asker, world, subject) ?? AnswerQuest(asker, world, subject) ?? AnswerItem(asker, world, subject)
            };
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bots could not answer \"{message}\"");
            return false;
        }

        if (answer == null)
            Interlocked.Increment(ref s_unknown);
        else
            Interlocked.Increment(ref s_answered);
        return answer != null;
    }

    private static string AnswerNpc(Character asker, WorldInstance world, string subject)
    {
        if (!s_npcs.TryFind(subject, out var name, out var ids))
            return null;

        return TryDescribeNearest(asker, world, ids, out var place) ? $"{name} is {place}" : null;
    }

    private static string AnswerItem(Character asker, WorldInstance world, string subject)
    {
        if (!s_items.TryFind(subject, out var name, out var ids))
            return null;

        var droppers = new HashSet<uint>();
        foreach (var itemId in ids)
            droppers.UnionWith(BotQuestCatalog.GetDroppers(world, itemId));
        if (droppers.Count == 0)
            return null;

        // The mobs nearest to the player are the useful ones, the same item often drops all over the world
        var from = asker.Transform.World.Position;
        var nearest = new List<(string Name, float Distance, JVector Position)>();
        foreach (var npcId in droppers)
        {
            var npcName = LocalizationManager.Instance.Get("npcs", "name", npcId);
            if (string.IsNullOrWhiteSpace(npcName) || nearest.Any(entry => entry.Name == npcName))
                continue;
            if (!BotQuestCatalog.TryFindSpawn(world, [npcId], from, float.MaxValue, out var position))
                continue;

            nearest.Add((npcName, Distance(from, position), position));
        }

        if (nearest.Count == 0)
            return null;

        nearest.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var named = nearest.Take(MaxDroppersNamed).Select(entry => entry.Name).ToList();
        var others = nearest.Count > named.Count ? " and others" : "";
        return $"{name} drops from {BotKnowledgeRules.JoinNames(named)}{others}. nearest {nearest[0].Name} is {Describe(asker, world, nearest[0].Position)}";
    }

    private static string AnswerQuest(Character asker, WorldInstance world, string subject)
    {
        if (!s_quests.TryFind(subject, out var name, out var ids))
            return null;

        var from = asker.Transform.World.Position;
        var best = float.MaxValue;
        string answer = null;

        foreach (var questId in ids)
        {
            var template = QuestManager.Instance.GetTemplate(questId);
            if (template == null)
                continue;

            foreach (var npcId in BotQuestRules.GiverNpcIds(template))
            {
                if (!BotQuestCatalog.TryFindSpawn(world, [npcId], from, float.MaxValue, out var position))
                    continue;

                var distance = Distance(from, position);
                if (distance >= best)
                    continue;

                var npcName = LocalizationManager.Instance.Get("npcs", "name", npcId, "an NPC");
                best = distance;
                answer = $"{name} starts at {npcName}, {Describe(asker, world, position)}";
            }
        }

        return answer;
    }

    private static bool TryDescribeNearest(Character asker, WorldInstance world, IReadOnlyList<uint> npcIds, out string place)
    {
        place = null;
        var from = asker.Transform.World.Position;
        if (!BotQuestCatalog.TryFindSpawn(world, npcIds, from, float.MaxValue, out var position))
            return false;

        place = Describe(asker, world, position);
        return true;
    }

    private static string Describe(Character asker, WorldInstance world, JVector position)
    {
        var zoneName = "";
        var zoneKey = WorldManager.Instance.GetZoneId(world.Template, position.X, position.Y);
        if (zoneKey != 0 && zoneKey != asker.Transform.ZoneId)
        {
            var zone = ZoneManager.Instance.GetZoneByKey(zoneKey);
            var askerZone = ZoneManager.Instance.GetZoneByKey(asker.Transform.ZoneId);
            if (zone != null && zone.GroupId != askerZone?.GroupId)
                zoneName = LocalizationManager.Instance.Get("zone_groups", "name", zone.GroupId);
        }

        return BotKnowledgeRules.DescribePlace(asker.Transform.World.Position, position, zoneName);
    }

    private static float Distance(JVector from, JVector to)
    {
        return MathF.Sqrt(MathF.Pow(to.X - from.X, 2) + MathF.Pow(to.Y - from.Y, 2));
    }

    private static void EnsureBuilt(WorldInstance world)
    {
        if (s_npcs != null)
            return;

        lock (s_buildLock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_npcs != null)
                return;
#pragma warning restore CA1508

            var npcs = new BotNameIndex();
            foreach (var npcId in BotQuestCatalog.GetSpawnedNpcIds(world))
                npcs.Add(LocalizationManager.Instance.Get("npcs", "name", npcId), npcId);

            var items = new BotNameIndex();
            foreach (var itemId in BotQuestCatalog.GetDroppedItemIds(world))
                items.Add(LocalizationManager.Instance.Get("items", "name", itemId), itemId);

            var quests = new BotNameIndex();
            foreach (var template in QuestManager.Instance.GetTemplates())
            {
                if (BotQuestRules.GiverNpcIds(template).Any())
                    quests.Add(LocalizationManager.Instance.Get("quest_contexts", "name", template.Id), template.Id);
            }

            s_items = items;
            s_quests = quests;
            s_npcs = npcs;
            Logger.Info($"Bot knowledge: {npcs.Count} NPC names, {items.Count} item names and {quests.Count} quest names to answer questions with");
        }
    }
}
