using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.World.Zones;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// How a bot takes a zone going to war, kept apart from the game so it can be tested
/// </summary>
public static class BotWarZoneRules
{
    /// <summary>
    /// Whether a bot gets out of a zone at war. Bots that fight players stay for the honor, and so do high ones.
    /// </summary>
    /// <param name="fightsPlayers">The bot is one of those that attack players of the other side</param>
    public static bool Leaves(bool enabled, ZoneConflictType? state, bool fightsPlayers, int level, int stayAboveLevel,
        string botName, int leavePercent)
    {
        if (!enabled || state != ZoneConflictType.War || fightsPlayers || level > stayAboveLevel)
            return false;

        return BotGrowthRules.Lot(botName, 8) < leavePercent;
    }
}

/// <summary>
/// Has a bot react when the zone it is in goes to war: one that fights players stays, a peaceful one walks to
/// the nearest place of its level in a zone that is not at war and stays out until the war is over
/// </summary>
public class BotWarZone(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_retry = TimeSpan.FromMinutes(10);
    private static int s_left;
    private static int s_nowhere;
    private static int s_stayed;

    private readonly BotTraveller _traveller = new(bot);
    private DateTime _nextCheck;
    private JVector? _goal;
    private uint _seenWarIn;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_left} bots left a zone at war, {s_stayed} stayed to fight, {s_nowhere} found nowhere to go";

    /// <summary>Whether the bot is on its way out of a zone at war</summary>
    public bool IsLeaving => _goal.HasValue;

    /// <summary>Where the bot settled after leaving, read once by the brain</summary>
    public JVector? ArrivedAt { get; private set; }

    public void Reset()
    {
        _traveller.Reset();
        _goal = null;
        ArrivedAt = null;
        _nextCheck = default;
    }

    /// <summary>
    /// Forgets where the bot arrived, once the brain has taken note of it
    /// </summary>
    public void ClearArrival()
    {
        ArrivedAt = null;
    }

    /// <summary>
    /// The state of the zone a place lies in, null where the game has no conflict data
    /// </summary>
    public static ZoneConflictType? StateAt(uint zoneKey, out uint groupId)
    {
        groupId = 0;
        var zone = ZoneManager.Instance.GetZoneByKey(zoneKey);
        if (zone == null || zone.Closed)
            return null;

        groupId = zone.GroupId;
        var conflict = ZoneManager.Instance.GetZoneGroupById(zone.GroupId)?.Conflict;
        return conflict == null || conflict.Closed ? null : conflict.CurrentZoneState;
    }

    /// <summary>
    /// Called between fights
    /// </summary>
    /// <returns>True while the bot is walking out of a zone at war</returns>
    public bool Update(Character character, DateTime now)
    {
        if (_goal.HasValue)
        {
            if (_traveller.Update(character, now))
                return true;

            if (_traveller.Arrived)
                ArrivedAt = _goal;
            _goal = null;
            return false;
        }

        if (!Config.WarZones || now < _nextCheck)
            return false;
        _nextCheck = now + s_checkInterval;

        var state = StateAt(character.Transform.ZoneId, out var groupId);
        if (state != ZoneConflictType.War)
        {
            _seenWarIn = 0;
            return false;
        }

        var fights = Config.Pvp && BotPvp.IsAggressive(bot.Name, Config.PvpAggressionPercent);
        if (!BotWarZoneRules.Leaves(true, state, fights, character.Level, Config.WarZoneStayAboveLevel, bot.Name, Config.WarZoneLeavePercent))
        {
            // Counted once for each war the bot sits through
            if (_seenWarIn != groupId)
                Interlocked.Increment(ref s_stayed);
            _seenWarIn = groupId;
            return false;
        }

        var world = character.ParentWorld;
        var goal = BotLeveler.FindPlaceNear(character, 0, out var where, place =>
        {
            var zoneKey = WorldManager.Instance.GetZoneId(world?.Template, place.X, place.Y);
            return StateAt(zoneKey, out _) != ZoneConflictType.War;
        });
        if (goal == null || !_traveller.TravelTo(character, goal.Value, now))
        {
            _nextCheck = now + s_retry;
            Interlocked.Increment(ref s_nowhere);
            return false;
        }

        _goal = goal;
        Interlocked.Increment(ref s_left);
        Logger.Info($"Bot {bot.Name} leaves a zone at war for {where}");
        return true;
    }
}
