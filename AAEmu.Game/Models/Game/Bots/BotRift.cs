using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about rifts that need no game state, so they can be tested on their own
/// </summary>
public static class BotRiftRules
{
    /// <summary>The highest level a character gets to in the game</summary>
    private const int LevelCap = 50;

    /// <summary>
    /// How many bots go to a rift
    /// </summary>
    /// <param name="riftLevel">Highest level of its monsters</param>
    /// <returns>Bots in a full group, and with how many it still goes</returns>
    public static (int Size, int MinSize) GroupSize(int riftLevel)
    {
        return riftLevel >= 40 ? (15, 10) : (5, 4);
    }

    /// <summary>The lowest level a bot needs for a rift</summary>
    public static int MinLevel(int riftLevel) => Math.Min(LevelCap, riftLevel) - 3;

    /// <summary>A bot above this level leaves a rift to others</summary>
    public static int MaxLevel(int riftLevel) => riftLevel + 10;

    /// <summary>
    /// Whether it is time to call others to a rift
    /// </summary>
    /// <param name="hoursUntil">Hours of the game until it opens, an hour is ten minutes</param>
    /// <param name="openFor">How long it has been open, null while it is closed</param>
    public static bool IsTime(float hoursUntil, TimeSpan? openFor)
    {
        return openFor.HasValue ? openFor < TimeSpan.FromMinutes(15) : hoursUntil <= 0.8f;
    }
}

/// <summary>
/// Has a group of bots fight the monsters of a rift until it closes. The group stays at one of the places where they come down
/// and the leader takes them one after the other.
/// </summary>
public sealed class BotRiftFight(Bot bot, TowerDefSite site, BotHuntPlace goal, int partySize) : BotOutingTask(bot, partySize)
{
    private enum Phase
    {
        /// <summary>The others join the group</summary>
        Joining,

        /// <summary>Waiting for the rift to open, or fighting what comes out of it</summary>
        Fighting,

        /// <summary>The rift has closed</summary>
        Looting
    }

    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The leader starts a fight from this far, in meters</summary>
    private const float PullRange = 28f;

    /// <summary>The leader walks up to monsters of the rift this far from the place, in meters</summary>
    private const float PlaceRange = 60f;

    /// <summary>With no monster in sight the leader stands this near to the place, in meters</summary>
    private const float ThereRange = 25f;

    /// <summary>The group goes home when the rift has not opened after this long</summary>
    private static readonly TimeSpan s_openLimit = TimeSpan.FromMinutes(20);

    private static readonly TimeSpan s_lootTime = TimeSpan.FromSeconds(12);

    private static int s_groups;
    private static int s_won;
    private static int s_lost;
    private static int s_waves;

    private Phase _phase;
    private DateTime _phaseAt;
    private TowerDefEvent _rift;
    private int _wave = -1;
    private bool _isReady;
    private int _deaths;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_groups} groups at rifts, {s_waves} waves fought, {s_won} rifts closed, {s_lost} times lost";

    public override string Status => _phase switch
    {
        Phase.Joining => $"getting ready for {site.Title}",
        Phase.Fighting when _rift == null => $"waiting for {site.Title} to open",
        Phase.Fighting => $"fighting at {site.Title}, wave {_rift.WaveIndex + 1} of {site.Waves.Count}",
        _ => $"looting at {site.Title}"
    };

    public override BotChatEvent LastWords => IsSuccess ? BotChatEvent.RiftDone : BotChatEvent.OutingFailed;

    public override bool Update(Character character, DateTime now)
    {
        if (_phaseAt == default)
            _phaseAt = now;

        switch (_phase)
        {
            case Phase.Joining:
                if (now - _phaseAt < TimeSpan.FromSeconds(6) || !IsPartyReady(character, now, _phaseAt + s_waitLimit))
                    return true;
                Interlocked.Increment(ref s_groups);
                Go(Phase.Fighting, now);
                return true;

            case Phase.Fighting:
                _rift ??= TowerDefManager.Instance.Running.FirstOrDefault(rift => rift.Site.Id == site.Id);
                if (_rift == null)
                {
                    if (now - _phaseAt > s_openLimit)
                        Result ??= "found no rift";
                    return Result == null;
                }

                if (_rift.WaveIndex > _wave)
                {
                    _wave = _rift.WaveIndex;
                    Interlocked.Increment(ref s_waves);
                }

                if (Result == null && _rift.IsOver)
                {
                    Result = _rift.IsWon ? "won" : "ran out of time";
                    IsSuccess = _rift.IsWon;
                    if (IsSuccess)
                        Interlocked.Increment(ref s_won);
                    StopTravel();
                    Go(Phase.Looting, now);
                    return true;
                }

                if (Result == null && _deaths >= Math.Max(1, Config.RiftMaxDeaths))
                {
                    Result = "lost";
                    Interlocked.Increment(ref s_lost);
                    Logger.Info($"Bot {bot.Name} gives {site.Title} up in wave {_rift.WaveIndex + 1}");
                }

                if (Result == null)
                    Fight(character, now);
                else
                    StopTravel();
                return Result == null;

            default:
                return now - _phaseAt < s_lootTime;
        }
    }

    public override void Stop(string reason)
    {
        if (_phase != Phase.Looting)
            Result ??= reason;
    }

    public override void Died()
    {
        base.Died();
        _deaths++;
        _isReady = false;
    }

    public override Unit FindPrey(Character character, IReadOnlyList<Npc> nearby)
    {
        if (_phase != Phase.Fighting || !_isReady || Result != null || _rift is not { IsOver: false })
            return null;

        Npc best = null;
        var bestDistance = PullRange;
        foreach (var npc in nearby)
        {
            var distance = character.GetDistanceTo(npc);
            if (distance > bestDistance || !_rift.IsMonster(npc))
                continue;

            best = npc;
            bestDistance = distance;
        }

        return best;
    }

    private void Go(Phase phase, DateTime now)
    {
        _phase = phase;
        _phaseAt = now;
    }

    private void Fight(Character character, DateTime now)
    {
        if (IsComingBack(character, goal, now))
            return;

        _isReady = IsPartyReady(character, now, default);
        if (!_isReady)
        {
            bot.Mover.Stop();
            return;
        }

        if (!bot.Mover.IsIdle)
            return;

        // Towards the nearest monster, or to where the next ones come down
        var place = character.Transform.World.Position;
        var next = _rift.Monsters.Where(npc => !npc.IsDead && BotDungeonRules.Flat(npc.Transform.World.Position, goal.Place) <= PlaceRange)
            .Select(npc => npc.Transform.World.Position).OrderBy(position => (position - place).LengthSquared()).Cast<JVector?>().FirstOrDefault();
        if (next.HasValue)
            bot.Mover.Goto(next.Value);
        else if (BotDungeonRules.Flat(place, goal.Place) > ThereRange)
            bot.Mover.Goto(goal.Place);
    }
}

/// <summary>
/// Where bots fight at the rifts of the server
/// </summary>
public static class BotRifts
{
    private static readonly Dictionary<uint, List<BotHuntPlace>> s_places = [];

    /// <summary>
    /// The places of a rift, looked up once
    /// </summary>
    public static IReadOnlyList<BotHuntPlace> Places(TowerDefSite site)
    {
        lock (s_places)
        {
            // Two rifts of a zone share their places
            if (!s_places.TryGetValue(site.CentreNpcId, out var places))
            {
                places = site.Waves.Where(wave => wave.Targets.Count > 0).SelectMany(wave => wave.Places)
                    .DistinctBy(place => ((int)place.X / 50, (int)place.Y / 50)).Select(place => new BotHuntPlace(site.Title, place)).ToList();
                s_places[site.CentreNpcId] = places;
            }

            return places;
        }
    }
}
