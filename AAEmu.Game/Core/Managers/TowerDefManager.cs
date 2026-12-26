using System.Drawing;
using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.GameData;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Transform;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// Opens the rifts at their time of the game day and has their waves of monsters come down. The game data calls them tower defense.
/// In the original the monsters are called by skills of hidden npcs that never stop, here they are put up one by one while somebody is near.
/// </summary>
public class TowerDefManager : Singleton<TowerDefManager>, ITowerDefManager
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Monsters come down while somebody is this near to the place, in meters</summary>
    private const float WakeRange = 200f;

    /// <summary>What belongs to a rift stands up to this far from its places, in meters</summary>
    private const float SiteRange = 150f;

    /// <summary>Monsters of one place stand up to this far from it, in meters</summary>
    private const float PlaceRadius = 12f;

    private static readonly TimeSpan s_pause = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The leader of the last wave. The data has no kill target for it, only the npc that calls it.
    /// </summary>
    private static readonly Dictionary<uint, uint> s_lastBoss = new() { [8848] = 8850, [8055] = 8850 };

    private readonly object _lock = new();
    private readonly List<TowerDefEvent> _running = [];
    private IReadOnlyList<TowerDefSite> _sites = [];
    private volatile bool _isReady;
    private float _lastHour;

    public IReadOnlyList<TowerDefSite> Sites => _sites;

    /// <summary>True once the monsters that only come with an event are held back</summary>
    public bool IsReady => _isReady;

    public IReadOnlyList<TowerDefEvent> Running
    {
        get
        {
            lock (_lock)
                return [.. _running];
        }
    }

    public void Initialize()
    {
        TickManager.Instance.OnTick.Subscribe(Tick, TimeSpan.FromSeconds(1), true);
    }

    public TowerDefEvent Start(uint id)
    {
        lock (_lock)
        {
            var site = _sites.FirstOrDefault(site => site.Id == id);
            if (site == null || _running.Exists(running => running.Site.CentreNpcId == site.CentreNpcId))
                return null;

            var rift = new TowerDefEvent(site, DateTime.UtcNow);
            _running.Add(rift);
            Logger.Info($"{site.Title} {site.Id} opens in zone {site.ZoneKey}");
            foreach (var centre in site.Centres)
            {
                if (Spawn(site.CentreNpcId, centre) is { } npc)
                    rift.Centres.Add(npc);
            }

            Announce(site, site.StartMessage);
            Tell(site, new SCTowerDefStartPacket(Key(site), site.ZoneKey));
            return rift;
        }
    }

    public bool Stop(uint id)
    {
        lock (_lock)
        {
            var rift = _running.Find(running => running.Site.Id == id);
            rift?.Stop();
            if (rift != null)
                Close(rift);
            return rift != null;
        }
    }

    private void Tick(TimeSpan delta)
    {
        try
        {
            if (!AppConfiguration.Instance.World.TowerDefEvents || WorldManager.Instance.MainWorld is not { SpawnManager.IsLoaded: true } world)
                return;

            var hour = TimeManager.Instance.GetTime;
            if (!_isReady)
            {
                _sites = FindSites(world);
                HoldBack(world, _sites);
                world.Events.OnUnitKilled += (_, args) => CountKill(args.Victim as Npc);
                _lastHour = hour;
                _isReady = true;
                Logger.Info($"{_sites.Count} rifts with waves of monsters: {string.Join(", ", _sites.Select(site => $"{site.Title} {site.Id} at {site.StartHour:0.#}"))}");
            }

            foreach (var site in _sites)
            {
                if (TowerDefRules.HasPassed(_lastHour, hour, site.StartHour))
                    Start(site.Id);
            }

            _lastHour = hour;
            foreach (var rift in Running)
                Update(rift, world, DateTime.UtcNow);
        }
        catch (Exception e)
        {
            Logger.Error(e, "Rifts: tick failed");
        }
    }

    private void Update(TowerDefEvent rift, WorldInstance world, DateTime now)
    {
        if (rift.Advance(now))
        {
            if (rift.IsOver)
            {
                lock (_lock)
                    Close(rift);
                return;
            }

            Announce(rift.Site, rift.Wave.Message);
            foreach (var (npcId, left) in rift.Goals)
                Say(rift.Site, $"{NpcName(npcId)}: {left}");
            Tell(rift.Site, new SCTowerDefWaveStartPacket(Key(rift.Site), rift.Site.ZoneKey, (uint)rift.WaveIndex));
        }

        if (rift.Wave is not { Targets.Count: > 0 } wave)
            return;

        var people = world.GetAllCharacters().Select(character => character.Transform.World.Position).ToList();
        foreach (var place in wave.Places)
        {
            if (!people.Exists(person => (person - place).LengthSquared() < WakeRange * WakeRange))
                continue;
            if (rift.NextMonster(place, AppConfiguration.Instance.World.TowerDefMonstersPerPlace, s_pause, now) is not { } npcId)
                continue;

            var angle = Random.Shared.NextSingle() * MathF.Tau;
            var distance = MathF.Sqrt(Random.Shared.NextSingle()) * PlaceRadius;
            var at = Ground(world, place.X + MathF.Cos(angle) * distance, place.Y + MathF.Sin(angle) * distance);
            if (Spawn(npcId, at) is { } npc)
                rift.Add(npc, place);
        }
    }

    /// <summary>
    /// Takes everything away that belongs to a rift that has ended
    /// </summary>
    private void Close(TowerDefEvent rift)
    {
        if (!_running.Remove(rift))
            return;

        foreach (var npc in rift.Centres.Concat(rift.Monsters).Where(npc => !npc.IsDead && npc.ObjId != 0).ToList())
        {
            npc.Despawn = DateTime.UtcNow;
            npc.ParentWorld.SpawnManager.AddDespawn(npc);
        }

        Announce(rift.Site, rift.Site.EndMessage);
        Tell(rift.Site, new SCTowerDefEndPacket(Key(rift.Site), rift.Site.ZoneKey));
        Logger.Info($"{rift.Site.Title} {rift.Site.Id} closes after {(DateTime.UtcNow - rift.StartedAt).TotalMinutes:0} minutes, " +
                    (rift.IsWon ? "all waves were beaten" : $"in wave {rift.WaveIndex + 1} of {rift.Site.Waves.Count}"));
    }

    private void CountKill(Npc npc)
    {
        if (npc == null || _running.Count == 0)
            return;

        foreach (var rift in Running)
        {
            if (rift.Killed(npc))
                return;
        }
    }

    /// <summary>
    /// Puts up an npc that does not come back once it is dead
    /// </summary>
    private static Npc Spawn(uint npcId, JVector place)
    {
        var world = WorldManager.Instance.MainWorld;
        var template = new NpcSpawnerTemplate(npcId, npcId) { SpawnDelayMin = 0f, SpawnDelayMax = 0f };
        var spawner = new NpcSpawner
        {
            ParentWorld = world,
            SpawnerId = npcId,
            UnitId = npcId,
            Template = template,
            Position = new WorldSpawnPosition
            {
                WorldId = world.Id,
                ZoneId = WorldManager.Instance.GetZoneId(world.Template, place.X, place.Y),
                X = place.X,
                Y = place.Y,
                Z = place.Z,
                Yaw = Random.Shared.NextSingle() * MathF.Tau
            }
        };

        var npcs = template.Npcs[0].Spawn(spawner);
        if (npcs is not { Count: > 0 })
            return null;

        spawner.SpawnedNpcs.TryAdd(spawner.SpawnerId, npcs);
        return npcs[0];
    }

    private static JVector Ground(WorldInstance world, float x, float y)
    {
        return new JVector(x, y, world.Template.Floor.GetFloor(x, y, world.Template.GetHeight(x, y), FloorContext.Spawn));
    }

    #region Data

    /// <summary>
    /// The events of the game data that have a portal in an open zone. Those that go on until a certain npc is dead are left out,
    /// they belong to sieges. The battle where either of two goals is enough is one between the factions.
    /// </summary>
    private static List<TowerDefSite> FindSites(WorldInstance world)
    {
        var placed = world.SpawnManager.GetAllSpawners().Values.SelectMany(list => list).Where(spawner => spawner.Position != null)
            .GroupBy(spawner => spawner.UnitId)
            .ToDictionary(group => group.Key, group => group.Select(spawner => new JVector(spawner.Position.X, spawner.Position.Y, spawner.Position.Z)).Distinct().ToList());

        var sites = new List<TowerDefSite>();
        foreach (var data in TowerDefGameData.Instance.All.OrderBy(data => data.Id))
        {
            var centreNpc = Members(data.TargetNpcSpawnId).FirstOrDefault(placed.ContainsKey);
            if (centreNpc == 0 || data.KillNpcId > 1 || data.ForceEndTime <= 0 || data.Progs.Exists(prog => !prog.CondCompByAnd))
                continue;

            var centres = placed[centreNpc];
            var zone = ZoneManager.Instance.GetZoneByKey(WorldManager.Instance.GetZoneId(world.Template, centres[0].X, centres[0].Y));
            if (zone == null || zone.Closed)
                continue;

            var waves = data.Progs.Select(prog => ToWave(prog, world, placed, centres)).ToList();
            var level = waves.SelectMany(wave => wave.Targets.Keys).Select(npcId => (int?)NpcManager.Instance.GetTemplate(npcId)?.Level).Max();
            if (level == null)
                continue;

            sites.Add(new TowerDefSite(data.Id, Text("tower_defs", "title_msg", data.Id), Text("tower_defs", "start_msg", data.Id), Text("tower_defs", "end_msg", data.Id),
                data.TimeOfDay, data.FirstWaveAfter, data.ForceEndTime, centreNpc, centres, zone.ZoneKey, zone.GroupId, level.Value, waves));
        }

        return sites;
    }

    private static TowerDefWave ToWave(TowerDefProg prog, WorldInstance world, Dictionary<uint, List<JVector>> placed, List<JVector> centres)
    {
        // The npcs that call the monsters stand where these come down. Without any they come down below the portal.
        var callers = prog.SpawnTargets.Where(target => target.SpawnTargetType == "NpcSpawner").SelectMany(target => Members(target.SpawnTargetId)).ToList();
        var places = callers.Where(placed.ContainsKey).SelectMany(npcId => placed[npcId]).ToList();
        if (places.Count == 0)
            places = centres;

        var targets = prog.KillTargets.Where(target => target.KillTargetType == "Npc" && target.KillCount > 0)
            .GroupBy(target => target.KillTargetId).ToDictionary(group => group.Key, group => (int)group.Max(target => target.KillCount));
        foreach (var caller in callers)
        {
            if (s_lastBoss.TryGetValue(caller, out var boss))
                targets.TryAdd(boss, 1);
        }

        return new TowerDefWave(Text("tower_def_progs", "msg", prog.Id), prog.CondToNextTime, prog.CondCompByAnd,
            places.Select(place => Ground(world, place.X, place.Y)).Distinct().ToList(), targets) { Callers = callers };
    }

    /// <summary>
    /// Takes away the npcs of the rifts that the spawn data has there all day
    /// </summary>
    private static void HoldBack(WorldInstance world, IReadOnlyList<TowerDefSite> sites)
    {
        var spawners = world.SpawnManager.GetAllSpawners().Values.SelectMany(list => list).Where(spawner => spawner.Position != null).ToList();
        var entries = spawners.Select(spawner => (spawner.UnitId, new JVector(spawner.Position.X, spawner.Position.Y, spawner.Position.Z))).ToList();
        var count = 0;
        foreach (var site in sites)
        {
            var companions = new HashSet<uint>();
            foreach (var index in TowerDefRules.FindEventSpawners(entries, site.Npcs, [.. site.Places, .. site.Centres], SiteRange))
            {
                if (!site.Npcs.Contains(spawners[index].UnitId))
                    companions.Add(spawners[index].UnitId);
                if (spawners[index].IsHeldBack)
                    continue;

                spawners[index].IsHeldBack = true;
                spawners[index].DespawnNpcsNow();
                count++;
            }

            site.Companions = [.. companions];
        }

        Logger.Info($"{count} npcs only come while a rift is open");
    }

    /// <summary>The npcs a spawner of the game data puts up</summary>
    private static IEnumerable<uint> Members(uint spawnerId)
    {
        return NpcGameData.Instance.GetNpcSpawnerTemplate(spawnerId)?.Npcs.Where(member => member.MemberType == "Npc").Select(member => member.MemberId) ?? [];
    }

    private static string Text(string table, string column, uint id) => LocalizationManager.Instance.Get(table, column, id);

    private static string NpcName(uint npcId) => LocalizationManager.Instance.Get("npcs", "name", npcId, NpcManager.Instance.GetTemplate(npcId)?.Name ?? "");

    #endregion

    #region Messages

    private static TowerDefKey Key(TowerDefSite site) => new() { TowerDefId = site.Id, ZoneGroupId = (ushort)site.ZoneGroupId };

    private static IEnumerable<Models.Game.Char.Character> People(TowerDefSite site)
    {
        return WorldManager.Instance.GetAllCharacters().Where(character => ZoneManager.Instance.GetZoneByKey(character.Transform.ZoneId)?.GroupId == site.ZoneGroupId);
    }

    /// <summary>A line in the middle of the screen for everybody in the zone</summary>
    private static void Announce(TowerDefSite site, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        foreach (var character in People(site))
            character.SendPacket(new SCNoticeMessagePacket(3, Color.FromArgb(255, 255, 140, 90), 0, message));
    }

    /// <summary>A line in the chat for everybody in the zone</summary>
    private static void Say(TowerDefSite site, string message)
    {
        foreach (var character in People(site))
            character.SendMessage($"[{site.Title}] {message}");
    }

    /// <summary>
    /// The packets the original game shows the goals of a wave with
    /// </summary>
    private static void Tell(TowerDefSite site, GamePacket packet)
    {
        if (!AppConfiguration.Instance.World.TowerDefPackets)
            return;

        foreach (var character in People(site))
            character.SendPacket(packet);
    }

    #endregion
}
