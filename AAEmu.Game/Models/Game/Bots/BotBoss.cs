using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about world bosses that need no game state, so they can be tested on their own
/// </summary>
public static class BotBossRules
{
    /// <summary>The highest level a character gets to in the game</summary>
    private const int LevelCap = 50;

    /// <summary>
    /// Whether an npc is a boss of the open world. Those come back after hours, while the ones of an event come back at once
    /// or are only called by it.
    /// </summary>
    /// <param name="honor">Honor points it is worth, what an event puts up has none</param>
    /// <param name="respawnSeconds">Shortest time until it comes back</param>
    /// <param name="isAlwaysThere">The game makes it by itself, not for an event or a quest</param>
    public static bool IsWorldBoss(NpcGradeType grade, int honor, float respawnSeconds, bool isAlwaysThere)
    {
        return grade is NpcGradeType.BossA or NpcGradeType.BossB or NpcGradeType.BossC && honor > 0 && respawnSeconds >= 600f && isAlwaysThere;
    }

    /// <summary>
    /// How many bots go for a boss
    /// </summary>
    /// <returns>Bots in a full group, and with how many it still goes</returns>
    public static (int Size, int MinSize) GroupSize(NpcGradeType grade, int level)
    {
        return grade switch
        {
            NpcGradeType.BossA => level >= 45 ? (20, 15) : (10, 8),
            NpcGradeType.BossB => (8, 6),
            _ => (5, 4)
        };
    }

    /// <summary>The lowest level a bot needs for a boss</summary>
    public static int MinLevel(int bossLevel) => Math.Min(LevelCap, bossLevel + 1);

    /// <summary>A bot above this level leaves a boss to others</summary>
    public static int MaxLevel(int bossLevel) => bossLevel + 8;

    /// <summary>
    /// The point of a way that is a distance before its end
    /// </summary>
    /// <param name="start">Where the way begins</param>
    /// <param name="points">Its corners up to the end</param>
    /// <param name="distance">How long before the end, in meters</param>
    /// <returns>The start of a way that is shorter than that</returns>
    public static JVector PointBefore(JVector start, IReadOnlyList<JVector> points, float distance)
    {
        for (var i = points.Count - 1; i >= 0; i--)
        {
            var from = i == 0 ? start : points[i - 1];
            var length = (points[i] - from).Length();
            if (length >= distance && length > 0f)
                return points[i] + (from - points[i]) * (distance / length);
            distance -= length;
        }

        return start;
    }
}

/// <summary>
/// A monster in the open world that takes a group to kill
/// </summary>
/// <param name="respawn">Shortest time it stays away after it was killed</param>
public sealed class BotBoss(uint npcId, string name, int level, NpcGradeType grade, JVector place, TimeSpan respawn) : BotHuntPlace(name, place)
{
    public uint NpcId => npcId;
    public int Level => level;
    public NpcGradeType Grade => grade;
    public TimeSpan Respawn => respawn;

    /// <summary>What puts it up in the world</summary>
    public NpcSpawner Spawner { get; init; }

    /// <summary>Whether it stands in the world alive</summary>
    public bool IsUp => Spawner != null && Spawner.SpawnedNpcs.TryGetValue(Spawner.SpawnerId, out var npcs) && npcs.ToArray().Any(npc => npc is { IsDead: false } && npc.ObjId != 0);

    /// <summary>A boss that was not there or was killed is left alone until then</summary>
    public DateTime AbsentUntil { get; set; }
}

/// <summary>
/// The world bosses, from where the server puts them
/// </summary>
public static class BotBosses
{
    /// <summary>Two of the same kind this close together are one place, in meters</summary>
    private const float SamePlace = 60f;

    private static IReadOnlyList<BotBoss> s_bosses = [];

    /// <summary>
    /// Every boss that stands on open ground in a zone of the game that players get to
    /// </summary>
    public static IReadOnlyList<BotBoss> Get(WorldInstance world)
    {
        if (s_bosses.Count > 0 || world?.SpawnManager == null)
            return s_bosses;

        var bosses = new List<BotBoss>();
        foreach (var spawner in world.SpawnManager.GetAllSpawners().Values.SelectMany(list => list))
        {
            var npc = NpcManager.Instance.GetTemplate(spawner.UnitId);
            if (npc == null || spawner.Position == null || spawner.Template is not { } template)
                continue;
            if (!BotBossRules.IsWorldBoss(npc.NpcGradeId, npc.HonorPoint, template.SpawnDelayMin,
                    template.ActivationState && template.NpcSpawnerCategoryId == NpcSpawnerCategory.Autocreated))
                continue;

            var place = new JVector(spawner.Position.X, spawner.Position.Y, spawner.Position.Z);
            var zone = ZoneManager.Instance.GetZoneByKey(WorldManager.Instance.GetZoneId(world.Template, place.X, place.Y));
            if (zone == null || zone.Closed || place.Z < world.Template.OceanLevel || bosses.Exists(boss => boss.NpcId == npc.Id && (boss.Place - place).Length() < SamePlace))
                continue;

            bosses.Add(new BotBoss(npc.Id, LocalizationManager.Instance.Get("npcs", "name", npc.Id, npc.Name), npc.Level, npc.NpcGradeId, place,
                TimeSpan.FromSeconds(template.SpawnDelayMin)) { Spawner = spawner });
        }

        return s_bosses = bosses;
    }
}
