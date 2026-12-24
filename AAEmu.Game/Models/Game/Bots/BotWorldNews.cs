using System.Collections.Concurrent;
using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Zones;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about news that need no game state, so they can be tested on their own
/// </summary>
public static class BotWorldNewsRules
{
    /// <summary>Real minutes in an hour of the game</summary>
    private const float MinutesPerHour = 10f;

    /// <summary>
    /// What a zone going from one state to another is to people talking about it
    /// </summary>
    /// <returns>Null for a change nobody talks about</returns>
    public static BotWorldEvent? ZoneMoment(ZoneConflictType before, ZoneConflictType now)
    {
        if (before == now)
            return null;

        return now switch
        {
            ZoneConflictType.Tension => null,
            ZoneConflictType.Conflict => BotWorldEvent.ZoneConflict,
            ZoneConflictType.War => BotWorldEvent.ZoneWar,
            ZoneConflictType.Peace => BotWorldEvent.ZonePeace,
            _ => BotWorldEvent.ZoneTrouble
        };
    }

    /// <summary>
    /// Real minutes until a rift opens, or null while that is too far off to talk about
    /// </summary>
    /// <param name="hoursUntil">Hours of the game until then</param>
    public static int? MinutesUntil(float hoursUntil)
    {
        var minutes = (int)MathF.Round(hoursUntil * MinutesPerHour);
        return minutes is >= 2 and <= 6 ? minutes : null;
    }

    /// <summary>
    /// The values that only fit rifts of a certain name
    /// </summary>
    public static void AddRiftNames(Dictionary<string, string> facts, string title)
    {
        if (title.Contains("Crimson", StringComparison.OrdinalIgnoreCase))
            facts["crimson"] = title;
        if (title.Contains("Grimghast", StringComparison.OrdinalIgnoreCase))
            facts["ghast"] = title;
    }
}

/// <summary>
/// Remembers who killed whom in the last minutes and tells when that is worth talking about
/// </summary>
public sealed class BotKillBoard
{
    /// <summary>Kills in one zone that make a fight</summary>
    public const int KillsForFight = 4;

    /// <summary>Kills by one player that make people talk about them</summary>
    public const int KillsForFame = 3;

    private static readonly TimeSpan s_window = TimeSpan.FromMinutes(8);
    private static readonly TimeSpan s_quietAfter = TimeSpan.FromMinutes(10);

    private readonly List<(DateTime At, uint Killer, uint Zone)> _kills = [];
    private readonly Dictionary<uint, DateTime> _fightTold = [];
    private readonly Dictionary<uint, DateTime> _killerTold = [];

    /// <summary>
    /// Adds a kill
    /// </summary>
    /// <param name="zone">The zone group it happened in</param>
    /// <returns>Kills of the last minutes by this player and in this zone, 0 when there is nothing new to say about them</returns>
    public (int ByKiller, int InZone) Add(uint killer, uint zone, DateTime now)
    {
        _kills.RemoveAll(kill => now - kill.At > s_window);
        _kills.Add((now, killer, zone));

        return (Tell(_killerTold, killer, _kills.Count(kill => kill.Killer == killer), KillsForFame, now),
            Tell(_fightTold, zone, _kills.Count(kill => kill.Zone == zone), KillsForFight, now));
    }

    private static int Tell(Dictionary<uint, DateTime> told, uint key, int count, int needed, DateTime now)
    {
        if (count < needed || now - told.GetValueOrDefault(key) < s_quietAfter)
            return 0;

        told[key] = now;
        return count;
    }
}

/// <summary>
/// Watches the rifts, wars, world bosses and fights between players and has bots talk about them. It only looks at what the
/// server does anyway, so everything the bots report is really going on.
/// </summary>
public static class BotWorldNews
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How often a bot in the zone shouts about it as well, in percent</summary>
    private const int ShoutPercent = 60;

    /// <summary>How often a bot complains to its faction after a player killed it, in percent</summary>
    private const int DeathPercent = 40;

    /// <summary>How often a new wave of a rift is mentioned, in percent</summary>
    private const int WavePercent = 50;

    private static readonly TimeSpan s_lookInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_staleAfter = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_soonAgain = TimeSpan.FromMinutes(20);

    private static readonly ConcurrentQueue<(Character Killer, Unit Victim)> s_deaths = new();
    private static readonly List<Item> s_items = [];
    private static readonly BotKillBoard s_killBoard = new();
    private static readonly Dictionary<ushort, ZoneConflictType> s_zoneStates = [];
    private static readonly Dictionary<uint, DateTime> s_soonTold = [];
    private static readonly Dictionary<uint, (TowerDefEvent Rift, int Wave)> s_rifts = [];
    private static readonly HashSet<BotBoss> s_killedBosses = [];
    private static WorldInstance s_world;
    private static volatile HashSet<uint> s_bossIds = [];
    private static DateTime s_nextLook;
    private static DateTime s_nextNews;
    private static int s_told;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_told} world events talked about";

    /// <summary>
    /// Something to tell
    /// </summary>
    /// <param name="Facts">The values its lines can mention</param>
    /// <param name="Side">The only faction that hears of it, null for everybody</param>
    /// <param name="Speaker">The bot it happened to, null for any</param>
    private sealed record Item(BotWorldEvent What, Dictionary<string, string> Facts, uint ZoneGroupId, FactionsEnum? Side, Bot Speaker, DateTime At);

    /// <summary>
    /// Called every second. Nothing is told while no player is online, but the state of the world is noted, so old news do not come
    /// up once somebody logs in.
    /// </summary>
    public static void Upkeep(DateTime now)
    {
        if (now < s_nextLook)
            return;
        s_nextLook = now + s_lookInterval;

        if (!Config.Chatter || !Config.ChatWorldEvents || WorldManager.Instance.MainWorld is not { SpawnManager.IsLoaded: true } world)
            return;

        try
        {
            Listen(world);
            LookAtRifts(now);
            LookAtZones(now);
            LookAtBosses(now);
            LookAtDeaths(now);

            var players = WorldManager.Instance.GetAllCharacters().Where(player => !BotManager.IsBot(player)).ToList();
            if (players.Count == 0)
                s_items.Clear();
            s_items.RemoveAll(item => now - item.At > s_staleAfter);
            if (s_items.Count > 0 && now >= s_nextNews)
                TellNext(players, now);
        }
        catch (Exception e)
        {
            Logger.Error(e, "World news for bots failed");
        }
    }

    /// <summary>
    /// What a bot mutters in a zone that is at war or has an open rift
    /// </summary>
    /// <returns>Null in a quiet zone</returns>
    public static IReadOnlyList<string> MutterAt(uint zoneKey)
    {
        if (!Config.ChatWorldEvents)
            return null;

        var state = BotWarZone.StateAt(zoneKey, out var groupId);
        if (state is ZoneConflictType.Conflict or ZoneConflictType.War)
            return BotWorldEventLines.WarMutter;
        return groupId != 0 && TowerDefManager.Instance.Running.Any(rift => rift.Site.ZoneGroupId == groupId) ? BotWorldEventLines.RiftMutter : null;
    }

    /// <summary>
    /// Has the open world report who dies in it. Dungeons and arenas are worlds of their own.
    /// </summary>
    private static void Listen(WorldInstance world)
    {
        if (s_world == world)
            return;

        if (s_world != null)
            s_world.Events.OnUnitKilled -= NoteDeath;
        s_world = world;
        s_bossIds = BotBosses.Get(world).Select(boss => boss.NpcId).ToHashSet();
        world.Events.OnUnitKilled += NoteDeath;
    }

    /// <summary>
    /// Runs in the middle of a fight on any thread, so it only takes a note
    /// </summary>
    private static void NoteDeath(object sender, OnUnitKilledArgs args)
    {
        if (args.Victim is Character || (args.Victim is Npc npc && s_bossIds.Contains(npc.TemplateId)))
            s_deaths.Enqueue((args.Killer?.GetOwnerCharacter(), args.Victim as Unit));
    }

    private static void LookAtRifts(DateTime now)
    {
        var running = TowerDefManager.Instance.Running;
        var hour = TimeManager.Instance.GetTime;
        foreach (var site in TowerDefManager.Instance.Sites)
        {
            if (string.IsNullOrWhiteSpace(site.Title) || running.Any(rift => rift.Site.CentreNpcId == site.CentreNpcId))
                continue;
            if (BotWorldNewsRules.MinutesUntil(TowerDefRules.HoursUntil(hour, site.StartHour)) is not { } minutes || now < s_soonTold.GetValueOrDefault(site.Id))
                continue;

            s_soonTold[site.Id] = now + s_soonAgain;
            Add(BotWorldEvent.RiftSoon, RiftFacts(site, ("minutes", minutes)), site.ZoneGroupId, now);
        }

        foreach (var rift in running)
        {
            if (string.IsNullOrWhiteSpace(rift.Site.Title))
                continue;

            if (!s_rifts.TryGetValue(rift.Site.Id, out var known) || known.Rift != rift)
                Add(BotWorldEvent.RiftOpen, RiftFacts(rift.Site), rift.Site.ZoneGroupId, now);
            else if (rift.WaveIndex > known.Wave && rift.WaveIndex > 0 && !rift.IsOver && Random.Shared.Next(100) < WavePercent)
                Add(BotWorldEvent.RiftWave, RiftFacts(rift.Site, ("wave", rift.WaveIndex + 1)), rift.Site.ZoneGroupId, now);
            s_rifts[rift.Site.Id] = (rift, rift.WaveIndex);
        }

        foreach (var (id, (rift, _)) in s_rifts.Where(entry => !running.Contains(entry.Value.Rift)).ToList())
        {
            s_rifts.Remove(id);
            Add(rift.IsWon ? BotWorldEvent.RiftWon : BotWorldEvent.RiftClosed, RiftFacts(rift.Site), rift.Site.ZoneGroupId, now);
        }
    }

    private static Dictionary<string, string> RiftFacts(TowerDefSite site, params (string Key, int Value)[] more)
    {
        var facts = Facts(site.ZoneGroupId, more);
        facts["event"] = site.Title;
        facts["level"] = site.Level.ToString();
        BotWorldNewsRules.AddRiftNames(facts, site.Title);
        return facts;
    }

    private static void LookAtZones(DateTime now)
    {
        foreach (var conflict in ZoneManager.Instance.GetConflicts())
        {
            if (conflict.Closed)
                continue;

            var state = conflict.CurrentZoneState;
            var isKnown = s_zoneStates.TryGetValue(conflict.ZoneGroupId, out var before);
            s_zoneStates[conflict.ZoneGroupId] = state;
            if (!isKnown || BotWorldNewsRules.ZoneMoment(before, state) is not { } moment)
                continue;

            var facts = Facts(conflict.ZoneGroupId);
            var minutes = (int)Math.Round((conflict.NextStateTime - now).TotalMinutes);
            if (minutes > 0)
                facts["minutes"] = minutes.ToString();
            Add(moment, facts, conflict.ZoneGroupId, now);
        }
    }

    private static void LookAtBosses(DateTime now)
    {
        foreach (var boss in s_killedBosses.Where(boss => boss.IsUp).ToList())
        {
            s_killedBosses.Remove(boss);
            AddBoss(BotWorldEvent.BossBack, boss, null, now);
        }
    }

    private static void AddBoss(BotWorldEvent what, BotBoss boss, Character killer, DateTime now)
    {
        var groupId = GroupOf(WorldManager.Instance.GetZoneId(s_world.Template, boss.Place.X, boss.Place.Y));
        var facts = Facts(groupId);
        facts["event"] = boss.Name;
        if (killer != null)
            facts["hero"] = killer.Name;
        Add(what, facts, groupId, now);
    }

    private static void LookAtDeaths(DateTime now)
    {
        while (s_deaths.TryDequeue(out var death))
        {
            var (killer, victim) = death;
            if (victim is Npc npc)
            {
                var place = npc.Transform.World.Position;
                var boss = BotBosses.Get(s_world).Where(boss => boss.NpcId == npc.TemplateId).MinBy(boss => (boss.Place - place).LengthSquared());
                if (boss != null && s_killedBosses.Add(boss))
                    AddBoss(BotWorldEvent.BossDown, boss, killer, now);
                continue;
            }

            // Both sides have to be known and different, a murder among friends is a matter for the court
            if (killer == null || victim is not Character character || killer == character
                || killer.Faction?.MotherId is not { } killerSide || character.Faction?.MotherId is not { } victimSide || killerSide == victimSide)
                continue;

            var groupId = GroupOf(character.Transform.ZoneId);
            var (byKiller, inZone) = s_killBoard.Add(killer.Id, groupId, now);
            if (byKiller > 0)
            {
                Add(BotWorldEvent.PvpEnemy, HeroFacts(killer, groupId, byKiller), groupId, now, victimSide);
                Add(BotWorldEvent.PvpHero, HeroFacts(killer, groupId, byKiller), groupId, now, killerSide);
            }
            else if (inZone > 0)
            {
                Add(BotWorldEvent.PvpFight, Facts(groupId, ("kills", inZone)), groupId, now);
            }
            else if (BotManager.IsBot(character) && BotManager.Instance.GetBot(character.Name) is { } bot && Random.Shared.Next(100) < DeathPercent)
            {
                Add(BotWorldEvent.PvpDeath, HeroFacts(killer, groupId, 1), groupId, now, victimSide, bot);
            }
        }
    }

    private static Dictionary<string, string> HeroFacts(Character killer, uint groupId, int kills)
    {
        var facts = Facts(groupId, ("kills", kills));
        facts["hero"] = killer.Name;
        return facts;
    }

    private static Dictionary<string, string> Facts(uint groupId, params (string Key, int Value)[] more)
    {
        var facts = more.ToDictionary(entry => entry.Key, entry => entry.Value.ToString());
        facts["zone"] = BotChatter.ZoneName(groupId);
        return facts;
    }

    private static uint GroupOf(uint zoneKey) => ZoneManager.Instance.GetZoneByKey(zoneKey)?.GroupId ?? 0;

    private static void Add(BotWorldEvent what, Dictionary<string, string> facts, uint zoneGroupId, DateTime now, FactionsEnum? side = null, Bot speaker = null)
    {
        s_items.Add(new Item(what, facts, zoneGroupId, side, speaker, now));
    }

    /// <summary>
    /// Tells one thing, what happens where a player is comes first. Others of its kind are dropped, five seas that go to war at
    /// the same time are worth one conversation.
    /// </summary>
    private static void TellNext(List<Character> players, DateTime now)
    {
        var item = s_items.OrderByDescending(item => players.Exists(player => GroupOf(player.Transform.ZoneId) == item.ZoneGroupId))
            .ThenBy(_ => Random.Shared.Next()).First();
        s_items.RemoveAll(other => other.What == item.What);

        var online = BotManager.Instance.GetBots().Where(bot => bot.IsOnline && !bot.IsLeaving && bot.Character != null).ToList();
        var hasTold = false;
        foreach (var side in players.Select(player => player.Faction?.MotherId).Distinct())
        {
            if (side == null || (item.Side.HasValue && item.Side != side))
                continue;

            var speakers = item.Speaker != null ? [item.Speaker] : online.Where(bot => bot.Character?.Faction?.MotherId == side && !bot.Character.IsDead).ToList();
            hasTold |= Tell(speakers, online, ChatType.Ally, BotWorldEventLines.News[item.What], item, now + TimeSpan.FromSeconds(Random.Shared.Next(1, 12)));
        }

        if (BotWorldEventLines.Here.TryGetValue(item.What, out var shouts) && Random.Shared.Next(100) < ShoutPercent)
        {
            var zones = players.Select(player => player.Transform.ZoneId).Where(zoneKey => GroupOf(zoneKey) == item.ZoneGroupId).ToHashSet();
            var speakers = online.Where(bot => bot.Character is { IsDead: false } character && zones.Contains(character.Transform.ZoneId)
                && (!item.Side.HasValue || character.Faction?.MotherId == item.Side)).ToList();
            hasTold |= Tell(speakers, online, ChatType.Shout, shouts, item, now + TimeSpan.FromSeconds(Random.Shared.Next(8, 25)));
        }

        if (!hasTold)
            return;

        Interlocked.Increment(ref s_told);
        s_nextNews = now + TimeSpan.FromSeconds(Random.Shared.Next(25, 60));
    }

    private static bool Tell(List<Bot> speakers, List<Bot> online, ChatType type, IReadOnlyList<BotChatThread> threads, Item item, DateTime at)
    {
        if (speakers.Count == 0)
            return false;

        var speaker = speakers[Random.Shared.Next(speakers.Count)];
        return speaker.Character is { } character && speaker.Social.Chatter.StartTalk(at, type, character, online, threads, item.Facts);
    }
}
