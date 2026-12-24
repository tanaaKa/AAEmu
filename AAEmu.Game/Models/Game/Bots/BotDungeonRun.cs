using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// A dungeon that parties of bots run on their own
/// </summary>
/// <param name="Name">What players call it</param>
/// <param name="ZoneGroupId">Zone group of the dungeon</param>
/// <param name="ZoneId">Id of its zone</param>
/// <param name="Entrance">Where the entrance stands in the main world</param>
/// <param name="MinLevel">Lowest level of a bot that goes there</param>
/// <param name="MaxLevel">Highest level of a bot that goes there</param>
/// <param name="Size">Bots in a full party</param>
/// <param name="MinSize">With fewer bots the party does not go in</param>
/// <param name="MaxGap">Widest gap in the navigation data the bots get over, in meters. A player jumps, climbs or opens a gate there.</param>
public sealed record BotDungeonPlace(string Name, uint ZoneGroupId, uint ZoneId, JVector Entrance, int MinLevel, int MaxLevel, int Size, int MinSize, float MaxGap);

/// <summary>
/// The dungeons bots know. The ones that need an item to get in or a puzzle to get through are left out, and so are
/// Burnt Castle Armory and Kroloal Cradle, whose pairs of elites kill the tank of a party of any level within seconds.
/// </summary>
public static class BotDungeonPlaces
{
    public static readonly IReadOnlyList<BotDungeonPlace> All =
    [
        new("Palace Cellar", 47, 170, new JVector(19315, 8511, 196), 20, 30, 3, 2, 16f),
        new("Sharpwind Mines", 50, 184, new JVector(11355, 13124, 144), 20, 30, 3, 2, 125f),
        new("Hadir Farm", 46, 169, new JVector(20027, 12774, 137), 45, 50, 5, 4, 5f),
        new("Howling Abyss", 51, 185, new JVector(7792, 10324, 249), 46, 50, 5, 4, 20f)
    ];
}

/// <summary>
/// Takes a party of bots through a dungeon. The leading bot goes from one camp of monsters to the next, the nearest first,
/// and waits for the others to catch up and recover after every fight. The others follow it and fight what it fights.
/// </summary>
public sealed class BotDungeonRun(Bot bot, BotDungeonPlace dungeon, int partySize) : BotOutingTask(bot, partySize)
{
    private enum Phase
    {
        ToOpen,
        Opening,
        Inside,
        Looting,
        Leaving,
        Out
    }

    /// <summary>A spot where monsters stand</summary>
    private sealed class Camp(JVector place)
    {
        public JVector Place { get; } = place;
        public bool IsDone { get; set; }
    }

    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Spots this close together are one camp, in meters</summary>
    private const float CampSize = 6f;

    /// <summary>A bot this close to a camp has reached it, in meters</summary>
    private const float CampRange = 8f;

    /// <summary>Monsters around a camp count to it up to this distance, in meters</summary>
    private const float PreyRange = 12f;

    /// <summary>The leader starts a fight from this far, in meters</summary>
    private const float PullRange = 24f;

    /// <summary>This many of the nearest camps are looked at before the party tries to get over a gap</summary>
    private const int LookAhead = 12;

    private static readonly TimeSpan s_stuckLimit = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan s_campLimit = TimeSpan.FromMinutes(3);

    /// <summary>Monsters appear a moment after somebody has come near</summary>
    private static readonly TimeSpan s_lookAround = TimeSpan.FromSeconds(3);

    /// <summary>A longer break between two looks at the run was a fight or a meal</summary>
    private static readonly TimeSpan s_pauseGap = TimeSpan.FromSeconds(6);

    private static int s_runs;
    private static int s_cleared;
    private static int s_camps;
    private static int s_skipped;
    private static int s_gaps;

    private Phase _phase;
    private DateTime _phaseAt;
    private DateTime _lastUpdate;
    private List<Camp> _camps;
    private List<Camp> _order;
    private int _next;
    private (Camp Camp, JVector Edge)? _gap;
    private bool _gapTried;
    private Camp _camp;
    private DateTime _campSince;
    private DateTime _thereAt;
    private JVector? _jumpTo;
    private JVector _edge;
    private JVector _lastPlace;
    private DateTime _movedAt;
    private bool _isReady;
    private int _deaths;
    private int _skipped;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_runs} dungeon runs, {s_cleared} to the end, {s_camps} camps cleared, {s_skipped} out of reach, {s_gaps} gaps crossed";

    /// <summary>Camps that are done and how many there are, for the bot list and for tests in game</summary>
    public string Progress => _camps == null ? "not in yet" : $"{_camps.Count(camp => camp.IsDone) - _skipped} of {_camps.Count} camps";

    public override string Status => _phase switch
    {
        Phase.ToOpen or Phase.Opening => $"going into {dungeon.Name}",
        Phase.Inside => $"leading a party through {dungeon.Name}, {Progress}",
        _ => $"leaving {dungeon.Name}"
    };

    public override bool Update(Character character, DateTime now)
    {
        if (now - _lastUpdate > s_pauseGap)
        {
            var pause = _lastUpdate == default ? TimeSpan.Zero : now - _lastUpdate;
            _movedAt = now;
            _campSince += pause;
            _thereAt = default;
        }

        _lastUpdate = now;
        switch (_phase)
        {
            case Phase.ToOpen:
                // The others need a moment to join the party
                if (_phaseAt == default)
                    _phaseAt = now;
                if (now - _phaseAt < TimeSpan.FromSeconds(6))
                    return true;
                bot.Dungeon.Open(character, dungeon.ZoneId, now);
                Go(Phase.Opening, now);
                return true;

            case Phase.Opening:
                if (bot.Dungeon.IsInside)
                {
                    Interlocked.Increment(ref s_runs);
                    Go(Phase.Inside, now);
                    return true;
                }

                if (bot.Dungeon.IsOpening)
                    return true;
                Result ??= "could not get in";
                return false;

            case Phase.Inside:
                if (!bot.Dungeon.IsInside)
                {
                    Result ??= "was thrown out";
                    return false;
                }

                if (Result == null && _deaths >= Math.Max(1, Config.DungeonMaxDeaths))
                    Result = "died too often";
                if (Result == null && Clear(character, now))
                    return true;
                if (Result == null)
                {
                    // With most of it out of reach nobody has seen the end
                    IsSuccess = _skipped * 2 <= _camps.Count;
                    Result = IsSuccess ? "cleared" : "found no way on";
                    if (IsSuccess)
                        Interlocked.Increment(ref s_cleared);
                }

                Logger.Info($"Bot {bot.Name} is done with {dungeon.Name}, {Result}, {Progress}, {_skipped} out of reach, {_deaths} deaths");
                bot.Mover.Stop();
                Go(Phase.Looting, now);
                return true;

            case Phase.Looting:
                if (now - _phaseAt < TimeSpan.FromSeconds(12) && bot.Dungeon.IsInside)
                    return true;
                if (bot.Dungeon.IsInside)
                    bot.Dungeon.Leave(character);
                Go(Phase.Leaving, now);
                return true;

            default:
                // The others see that their leader is gone and come after it
                return now - _phaseAt < TimeSpan.FromSeconds(20);
        }
    }

    public override void Stop(string reason)
    {
        Result ??= reason;
    }

    public override void Died()
    {
        _deaths++;
    }

    private void Go(Phase phase, DateTime now)
    {
        _phase = phase;
        _phaseAt = now;
    }

    /// <summary>
    /// Goes to the next camp
    /// </summary>
    /// <returns>False when none is left</returns>
    private bool Clear(Character character, DateTime now)
    {
        _camps ??= FindCamps(character);
        // At the start the others are still outside
        _isReady = IsPartyReady(character, now, _phaseAt + s_waitLimit);
        if (!_isReady)
        {
            bot.Mover.Stop();
            _movedAt = now;
            return true;
        }

        if (_camp == null)
            return Choose(character, now);

        if (_jumpTo.HasValue)
            CrossGap(character, now);
        else
            Walk(character, now);
        return true;
    }

    /// <summary>
    /// Every place in the dungeon where something hostile stands. The monsters themselves only appear once somebody is near.
    /// </summary>
    private static List<Camp> FindCamps(Character character)
    {
        var camps = new List<Camp>();
        foreach (var spawner in character.ParentWorld.SpawnManager.GetAllSpawners().Values.SelectMany(list => list))
        {
            var template = NpcManager.Instance.GetTemplate(spawner.UnitId);
            if (template == null || spawner.Position == null || !IsWorthIt(template.Level, character.Level))
                continue;
            if (FactionManager.Instance.GetFaction(template.FactionId)?.GetRelationState(character.Faction) != RelationState.Hostile)
                continue;

            var place = new JVector(spawner.Position.X, spawner.Position.Y, spawner.Position.Z);
            if (!camps.Exists(camp => BotDungeonRules.IsNear(camp.Place, place, CampSize, FloorHeight)))
                camps.Add(new Camp(place));
        }

        return camps;
    }

    /// <summary>Rats and the like are left alone</summary>
    private static bool IsWorthIt(int npcLevel, int level)
    {
        return npcLevel * 2 >= level;
    }

    /// <summary>
    /// Looks for the nearest camp there is a way to, one route search at a time
    /// </summary>
    /// <returns>False when no camp is left that can be reached</returns>
    private bool Choose(Character character, DateTime now)
    {
        var place = character.Transform.World.Position;
        if (_order == null)
        {
            _order = _camps.Where(camp => !camp.IsDone).OrderBy(camp => Weight(place, camp.Place)).ToList();
            _next = 0;
            _gap = null;
            _gapTried = false;
        }

        if (_next < _order.Count && (_gapTried || _gap == null || _next < LookAhead))
        {
            var camp = _order[_next++];
            var route = character.ParentWorld.Template.NavMesh.Find(place, camp.Place, true);
            if (route.Kind is NavRouteKind.Straight or NavRouteKind.Complete || BotDungeonRules.IsNear(place, camp.Place, CampRange, FloorHeight))
                Take(camp, now);
            else
                _gap ??= (camp, route.Points.Count > 0 ? route.Points[^1] : place);
            return true;
        }

        if (!_gapTried && _gap is { } gap)
        {
            _gapTried = true;
            var back = character.ParentWorld.Template.NavMesh.Find(gap.Camp.Place, gap.Edge, true);
            var other = back.Points.Count > 0 ? back.Points[^1] : gap.Camp.Place;
            if ((other - gap.Edge).Length() <= dungeon.MaxGap)
            {
                Take(gap.Camp, now);
                _edge = gap.Edge;
                _jumpTo = other;
            }

            return true;
        }

        _skipped += _order.Count;
        Interlocked.Add(ref s_skipped, _order.Count);
        foreach (var camp in _order)
            camp.IsDone = true;
        return false;
    }

    /// <summary>
    /// How far a camp is from here. Another floor counts for more, the way there is a detour over the stairs.
    /// </summary>
    internal static float Weight(JVector from, JVector to)
    {
        var flat = BotDungeonRules.Flat(from, to);
        var height = (to.Z - from.Z) * 3f;
        return MathF.Sqrt(flat * flat + height * height);
    }

    private void Take(Camp camp, DateTime now)
    {
        _camp = camp;
        _order = null;
        _jumpTo = null;
        _campSince = now;
        _movedAt = now;
        _thereAt = default;
    }

    private void Walk(Character character, DateTime now)
    {
        var place = character.Transform.World.Position;
        if (BotDungeonRules.IsNear(place, _camp.Place, CampRange, FloorHeight))
        {
            if (_thereAt == default)
                _thereAt = now;
            if (now - _thereAt < s_lookAround)
                return;

            // Whatever stood here would have been fought by now
            foreach (var camp in _camps.Where(camp => !camp.IsDone && BotDungeonRules.IsNear(place, camp.Place, CampRange, FloorHeight)))
            {
                camp.IsDone = true;
                Interlocked.Increment(ref s_camps);
            }

            _camp = null;
            return;
        }

        if (IsStuck(place, now) || now - _campSince > s_campLimit)
        {
            _camp.IsDone = true;
            _camp = null;
            _skipped++;
            Interlocked.Increment(ref s_skipped);
            return;
        }

        if (bot.Mover.IsIdle)
            bot.Mover.Goto(_camp.Place);
    }

    /// <summary>
    /// Walks to where the way ends and goes on at the other side. The others are brought along by <see cref="BotDungeon"/>.
    /// </summary>
    private void CrossGap(Character character, DateTime now)
    {
        var place = character.Transform.World.Position;
        if (!BotDungeonRules.IsNear(place, _edge, 3f, FloorHeight) && !IsStuck(place, now))
        {
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(_edge);
            return;
        }

        var other = _jumpTo.GetValueOrDefault();
        _jumpTo = null;
        _movedAt = now;
        bot.Mover.Stop();
        BotManager.Instance.Teleport(bot, other.X, other.Y, other.Z);
        Interlocked.Increment(ref s_gaps);
    }

    private bool IsStuck(JVector place, DateTime now)
    {
        if (BotDungeonRules.Flat(place, _lastPlace) > 2f || _movedAt == default)
        {
            _lastPlace = place;
            _movedAt = now;
        }

        return now - _movedAt > s_stuckLimit;
    }

    public override Unit FindPrey(Character character, IReadOnlyList<Npc> nearby)
    {
        if (_phase != Phase.Inside || !_isReady || Result != null)
            return null;

        var place = character.Transform.World.Position;
        Npc best = null;
        var bestDistance = float.MaxValue;
        foreach (var npc in nearby)
        {
            var at = npc.Transform.World.Position;
            if (!IsWorthIt(npc.Level, character.Level) || MathF.Abs(at.Z - place.Z) > FloorHeight)
                continue;

            // What is this close wakes up when the party walks by
            var distance = character.GetDistanceTo(npc);
            var isInTheWay = distance <= PreyRange;
            var isInCamp = _camp != null && distance <= PullRange && BotDungeonRules.IsNear(at, _camp.Place, PreyRange, FloorHeight);
            if ((!isInTheWay && !isInCamp) || distance >= bestDistance)
                continue;

            best = npc;
            bestDistance = distance;
        }

        return best;
    }
}
