using System.Collections.Concurrent;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Quests.Templates;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What the bots know about the main world's quests: which NPC hands out which quest, where NPCs stand,
/// where doodads are placed and which NPCs drop an item. A client has all of this in its own data files, the bots get it from the server's.
/// Built on first use, after the world has loaded.
/// </summary>
public static class BotQuestCatalog
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private static readonly object s_buildLock = new();
    private static readonly ConcurrentDictionary<uint, HashSet<uint>> s_groups = new();
    private static readonly HashSet<uint> s_none = [];
    private static volatile Dictionary<uint, List<JVector>> s_spawns;
    private static volatile Dictionary<uint, List<JVector>> s_objects;
    private static volatile Dictionary<uint, HashSet<uint>> s_droppers;
    private static volatile Dictionary<uint, List<QuestTemplate>> s_givers;
    private static volatile HashSet<uint> s_supported;
    private static volatile HashSet<uint> s_eventOnly;

    /// <summary>Number of quests the bots are able to do, for the status line</summary>
    public static int SupportedQuests => s_supported?.Count ?? 0;

    /// <summary>
    /// Quests by the template id of the NPC that hands them out
    /// </summary>
    public static IReadOnlyDictionary<uint, List<QuestTemplate>> GetGivers(WorldInstance world)
    {
        EnsureBuilt(world);
        return s_givers;
    }

    public static bool IsSupported(WorldInstance world, uint questId)
    {
        EnsureBuilt(world);
        return s_supported.Contains(questId);
    }

    /// <summary>
    /// The closest place an NPC of one of the given templates spawns
    /// </summary>
    /// <returns>False when none of them spawns within the distance</returns>
    public static bool TryFindSpawn(WorldInstance world, IEnumerable<uint> npcTemplateIds, JVector from, float maxDistance, out JVector position)
    {
        EnsureBuilt(world);
        position = default;
        var best = maxDistance;
        var found = false;

        foreach (var templateId in npcTemplateIds)
        {
            if (!s_spawns.TryGetValue(templateId, out var positions))
                continue;

            foreach (var candidate in positions)
            {
                var distance = MathUtil.CalculateDistance(from, candidate);
                if (distance > best)
                    continue;

                best = distance;
                position = candidate;
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// Whether one of these NPCs can be met now. Some only come while a rift or another event with waves goes on.
    /// </summary>
    public static bool CanBeMet(WorldInstance world, IReadOnlyCollection<uint> npcTemplateIds)
    {
        var eventOnly = EventOnly(world);
        if (eventOnly.Count == 0 || npcTemplateIds.Count == 0)
            return true;

        foreach (var templateId in npcTemplateIds)
        {
            if (!eventOnly.Contains(templateId))
                return true;
        }

        return TowerDefManager.Instance.Running.Any(running => npcTemplateIds.Any(npcId => running.Site.Npcs.Contains(npcId) || running.Site.Companions.Contains(npcId)));
    }

    /// <summary>
    /// The NPCs of rifts and similar events that stand nowhere else
    /// </summary>
    private static HashSet<uint> EventOnly(WorldInstance world)
    {
        if (s_eventOnly is { } known)
            return known;

        // The events are read a moment after the world has loaded
        if (!TowerDefManager.Instance.IsReady)
            return s_none;

        var held = new HashSet<uint>();
        var free = new HashSet<uint>();
        foreach (var spawner in world.SpawnManager.GetAllSpawners().Values.SelectMany(list => list))
            (spawner.IsHeldBack ? held : free).Add(spawner.UnitId);

        held.UnionWith(TowerDefManager.Instance.Sites.SelectMany(site => site.Npcs));
        held.ExceptWith(free);
        s_eventOnly = held;
        return held;
    }

    /// <summary>
    /// The places of a doodad within a distance, the closest first
    /// </summary>
    public static IEnumerable<JVector> FindObjects(WorldInstance world, uint doodadTemplateId, JVector from, float maxDistance)
    {
        EnsureBuilt(world);
        if (!s_objects.TryGetValue(doodadTemplateId, out var positions))
            return [];

        return positions.Select(place => (Place: place, Distance: MathUtil.CalculateDistance(from, place)))
            .Where(pair => pair.Distance <= maxDistance)
            .OrderBy(pair => pair.Distance)
            .Select(pair => pair.Place);
    }

    /// <summary>
    /// Template ids of every NPC that is placed in the world
    /// </summary>
    public static IReadOnlyCollection<uint> GetSpawnedNpcIds(WorldInstance world)
    {
        EnsureBuilt(world);
        return s_spawns.Keys;
    }

    /// <summary>
    /// Ids of every item that some NPC placed in the world can drop
    /// </summary>
    public static IReadOnlyCollection<uint> GetDroppedItemIds(WorldInstance world)
    {
        EnsureBuilt(world);
        return s_droppers.Keys;
    }

    /// <summary>
    /// Template ids of the spawned NPCs that can drop an item
    /// </summary>
    public static HashSet<uint> GetDroppers(WorldInstance world, uint itemId)
    {
        EnsureBuilt(world);
        return s_droppers.GetValueOrDefault(itemId, s_none);
    }

    /// <summary>
    /// Template ids of the spawned NPCs that belong to a quest monster group
    /// </summary>
    public static HashSet<uint> GetGroupNpcs(WorldInstance world, uint groupId)
    {
        EnsureBuilt(world);
        return s_groups.GetOrAdd(groupId, id =>
        {
            var result = new HashSet<uint>();
            foreach (var templateId in s_spawns.Keys)
            {
                if (QuestManager.Instance.CheckGroupNpc(id, templateId))
                    result.Add(templateId);
            }

            return result;
        });
    }

    /// <summary>
    /// Item to the NPCs that drop it, read once from the loot tables of every NPC placed in the world
    /// </summary>
    private static Dictionary<uint, HashSet<uint>> BuildDroppers(Dictionary<uint, List<JVector>> spawns)
    {
        var droppers = new Dictionary<uint, HashSet<uint>>();
        foreach (var templateId in spawns.Keys)
        {
            foreach (var dropping in ItemManager.Instance.GetLootPackIdByNpcId(templateId))
            {
                var pack = LootGameData.Instance.GetPack(dropping.LootPackId);
                if (pack?.Loots == null)
                    continue;

                foreach (var loot in pack.Loots)
                {
                    if (!droppers.TryGetValue(loot.ItemId, out var npcs))
                        droppers[loot.ItemId] = npcs = [];
                    npcs.Add(templateId);
                }
            }
        }

        return droppers;
    }

    private static void EnsureBuilt(WorldInstance world)
    {
        if (s_supported != null)
            return;

        lock (s_buildLock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_supported != null)
                return;
#pragma warning restore CA1508

            s_spawns = BuildSpawns(world);
            s_objects = BuildObjects(world);
            s_droppers = BuildDroppers(s_spawns);

            var givers = new Dictionary<uint, List<QuestTemplate>>();
            var supported = new HashSet<uint>();
            foreach (var template in QuestManager.Instance.GetTemplates())
            {
                bool usable;
                try
                {
                    usable = BotQuestRules.IsSupported(template, itemId => s_droppers.ContainsKey(itemId));
                }
                catch (Exception e)
                {
                    Logger.Warn(e, $"Bots skip quest {template.Id}, its template could not be read");
                    continue;
                }

                if (!usable)
                    continue;

                // A quest whose NPC is not in the world cannot be taken
                var reachable = false;
                foreach (var npcId in BotQuestRules.GiverNpcIds(template))
                {
                    if (!s_spawns.ContainsKey(npcId))
                        continue;

                    reachable = true;
                    if (!givers.TryGetValue(npcId, out var quests))
                        givers[npcId] = quests = [];
                    quests.Add(template);
                }

                if (reachable)
                    supported.Add(template.Id);
            }

            s_givers = givers;
            s_supported = supported;
            Logger.Info($"Bot quest catalog: {supported.Count} of {QuestManager.Instance.GetTemplates().Count} quests usable, from {givers.Count} NPCs, {s_spawns.Count} NPC templates placed in the world");
        }
    }

    private static Dictionary<uint, List<JVector>> BuildSpawns(WorldInstance world)
    {
        var spawns = new Dictionary<uint, List<JVector>>();
        var spawners = world?.SpawnManager?.GetAllSpawners();
        if (spawners == null)
            return spawns;

        foreach (var spawner in spawners.Values.SelectMany(list => list))
        {
            var where = spawner.Position;
            if (where == null)
                continue;

            var position = new JVector(where.X, where.Y, where.Z);
            Add(spawns, spawner.UnitId, position);
            foreach (var member in spawner.SpawnableNpcs)
                Add(spawns, member.MemberId, position);
        }

        return spawns;
    }

    private static Dictionary<uint, List<JVector>> BuildObjects(WorldInstance world)
    {
        var objects = new Dictionary<uint, List<JVector>>();
        foreach (var spawner in world?.SpawnManager?.GetAllDoodadSpawners() ?? [])
        {
            if (spawner?.Position is { } where)
                Add(objects, spawner.UnitId, new JVector(where.X, where.Y, where.Z));
        }

        return objects;
    }

    private static void Add(Dictionary<uint, List<JVector>> spawns, uint templateId, JVector position)
    {
        if (templateId == 0)
            return;

        if (!spawns.TryGetValue(templateId, out var positions))
            spawns[templateId] = positions = [];

        // A spawner lists its NPC both as its unit and as a member
        if (positions.Count == 0 || positions[^1] != position)
            positions.Add(position);
    }
}
