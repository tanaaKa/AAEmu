using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using AAEmu.Game.Models.Game.World.Zones;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>How far a battle between two raids has come</summary>
public enum BotBattleStage
{
    /// <summary>The raids are still on their way</summary>
    Gathering,

    /// <summary>Both are there and go for each other</summary>
    Fighting,

    /// <summary>One side has won, or nobody has</summary>
    Over
}

/// <summary>
/// The decisions about battles that need no game state, so they can be tested on their own
/// </summary>
public static class BotBattleRules
{
    /// <summary>The highest and the lowest fighter of a battle are at most this many levels apart</summary>
    public const int LevelBand = 8;

    /// <summary>
    /// Whether raids meet in a zone. During peace nobody does.
    /// </summary>
    /// <param name="state">The conflict state, null for a zone that has none</param>
    public static bool MayMeet(ZoneConflictType? state) => state is not (null or ZoneConflictType.Peace);

    /// <summary>Whether a zone is in open war, where kills give honor</summary>
    public static bool IsOpenWar(ZoneConflictType? state) => state is ZoneConflictType.Conflict or ZoneConflictType.War;

    /// <summary>
    /// How long until the next battle is called. An open war brings them twice as often.
    /// </summary>
    public static TimeSpan Pause(int minutes, bool isOpenWar)
    {
        var pause = TimeSpan.FromMinutes(Math.Max(1, minutes));
        return isOpenWar ? pause / 2 : pause;
    }

    /// <summary>
    /// Picks the levels that take part, so that both sides bring enough fighters of about the same strength
    /// </summary>
    /// <param name="first">Levels of everybody of the first side who could come</param>
    /// <param name="second">Levels of everybody of the second side who could come</param>
    /// <param name="minLevel">Lowest level that is of use in the zone</param>
    /// <param name="wanted">Fighters wanted on each side</param>
    /// <returns>The lowest level that takes part and how many fighters each side then brings</returns>
    public static (int Level, int Size) PickBand(IReadOnlyCollection<int> first, IReadOnlyCollection<int> second, int minLevel, int wanted)
    {
        var best = (Level: 0, Size: 0);
        foreach (var level in first.Concat(second).Where(level => level >= minLevel).Distinct().Order())
        {
            var size = Math.Min(wanted, Math.Min(first.Count(other => IsInBand(other, level)), second.Count(other => IsInBand(other, level))));
            if (size > best.Size)
                best = (level, size);
        }

        return best;
    }

    private static bool IsInBand(int level, int lowest) => level >= lowest && level <= lowest + LevelBand;

    /// <summary>
    /// Whether a raid has lost, which is when no more than a third of it still stands
    /// </summary>
    public static bool IsBeaten(int standing, int size) => standing * 3 <= size;

    /// <summary>
    /// Whether a raid goes for somebody of the other side
    /// </summary>
    /// <param name="isRaider">They belong to the other raid</param>
    /// <param name="isBot">They are a bot</param>
    /// <param name="startsFights">The server lets bots start fights with players</param>
    /// <param name="zoneAllows">The state of the zone lets them do so there</param>
    /// <param name="levelsBelow">How many levels they are below the bot</param>
    /// <param name="maxLevelsBelow">Highest number of levels for a fight with a player</param>
    public static bool IsFoe(bool isRaider, bool isBot, bool startsFights, bool zoneAllows, int levelsBelow, int maxLevelsBelow)
    {
        // Whoever joined the other raid came for a fight, everybody else may just pass by
        return isRaider || (!isBot && startsFights && zoneAllows && levelsBelow <= maxLevelsBelow);
    }

    /// <summary>
    /// How much a fighter wants to go for a foe, lower is better. The near ones come first, then the ones that are hurt
    /// and the one the leader is on.
    /// </summary>
    /// <param name="distance">How far away the foe is, in meters</param>
    /// <param name="health">Health of the foe in percent</param>
    /// <param name="isLeadersTarget">The leader of the raid fights them already</param>
    public static float FoeScore(float distance, int health, bool isLeadersTarget)
    {
        return distance + health * 0.1f - (isLeadersTarget ? 15f : 0f);
    }

    /// <summary>
    /// Finds the middle of a road between two places and where the raids meet on both sides of it
    /// </summary>
    /// <param name="start">Where the road begins</param>
    /// <param name="points">Its corners up to the end</param>
    /// <param name="apart">How far from the middle the raids meet, in meters</param>
    /// <returns>Null for a road that is too short or winds too much</returns>
    public static (JVector Middle, JVector First, JVector Second)? OnTheRoad(JVector start, IReadOnlyList<JVector> points, float apart)
    {
        var length = 0f;
        for (var i = 0; i < points.Count; i++)
            length += (points[i] - (i == 0 ? start : points[i - 1])).Length();

        var half = length / 2f;
        if (half <= apart)
            return null;
        var road = (Middle: BotBossRules.PointBefore(start, points, half), First: BotBossRules.PointBefore(start, points, half + apart),
            Second: BotBossRules.PointBefore(start, points, half - apart));

        // On a road that winds back the raids would stand next to each other
        return Math.Min(BotDungeonRules.Flat(road.Middle, road.First), BotDungeonRules.Flat(road.Middle, road.Second)) >= apart * 0.7f
            && BotDungeonRules.Flat(road.First, road.Second) >= apart * 1.2f ? road : null;
    }

    /// <summary>
    /// The level somebody needs in a zone. The quests of a few villages say little, some are for beginners wherever they are.
    /// </summary>
    /// <param name="villages">The lowest quest level of each village</param>
    public static int ZoneLevel(IReadOnlyCollection<int> villages)
    {
        return villages.Count == 0 ? 1 : villages.Order().ElementAt(villages.Count / 2);
    }
}

/// <summary>
/// A stretch of road in a contested zone where two raids can meet
/// </summary>
/// <param name="ZoneGroupId">The zone</param>
/// <param name="Place">Where they fight</param>
/// <param name="First">Where one raid gathers</param>
/// <param name="Second">Where the other one does</param>
/// <param name="MinLevel">Level somebody needs in the zone</param>
public sealed record BotBattleGround(uint ZoneGroupId, JVector Place, JVector First, JVector Second, int MinLevel);

/// <summary>
/// Finds places for battles, in the middle of the roads between the villages of a zone
/// </summary>
public static class BotBattleGrounds
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>A raid gathers this far from where the fight is going to be, in meters</summary>
    private const float Apart = 65f;

    /// <summary>The guards of a village stay out of it this far away, in meters</summary>
    private const float VillageDistance = 70f;

    private const float MinRoad = 280f;
    private const float MaxRoad = 1200f;
    private const int MaxRoadsTried = 40;
    private const int GroundsPerZone = 4;
    private const int MaxTries = 5;

    private static readonly Dictionary<uint, List<BotBattleGround>> s_grounds = [];
    private static readonly Dictionary<uint, int> s_tries = [];
    private static int s_isLooking;

    /// <summary>
    /// The places of a zone. The first call has them looked up on another thread.
    /// </summary>
    /// <returns>Null while they are not known yet</returns>
    public static IReadOnlyList<BotBattleGround> Get(WorldInstance world, uint zoneGroupId)
    {
        lock (s_grounds)
        {
            if (s_grounds.TryGetValue(zoneGroupId, out var known))
                return known;
        }

        if (BotTravelGraph.Get(world) is not { } map || Interlocked.Exchange(ref s_isLooking, 1) != 0)
            return null;

        Task.Run(() =>
        {
            try
            {
                var found = Look(world, map, zoneGroupId);
                lock (s_grounds)
                {
                    // The navigation data is loaded while the search goes on, so an empty answer is asked for again
                    s_tries[zoneGroupId] = s_tries.GetValueOrDefault(zoneGroupId) + 1;
                    if (found.Count > 0 || s_tries[zoneGroupId] >= MaxTries)
                        s_grounds[zoneGroupId] = found;
                }
            }
            catch (Exception e)
            {
                lock (s_grounds)
                    s_grounds[zoneGroupId] = [];
                Logger.Warn(e, $"No place for a battle could be found in zone group {zoneGroupId}");
            }
            finally
            {
                Volatile.Write(ref s_isLooking, 0);
            }
        });

        return null;
    }

    private static List<BotBattleGround> Look(WorldInstance world, BotTravelMap map, uint zoneGroupId)
    {
        var villages = map.Nodes.Where(node => ZoneGroupAt(world, node.Position) == zoneGroupId).ToList();
        var level = BotBattleRules.ZoneLevel(villages.Where(node => node.MinLevel > 0).Select(node => node.MinLevel).ToList());
        var roads = villages.SelectMany(from => villages.Where(to => to.Id > from.Id), (from, to) => (from.Position, To: to.Position))
            .Where(road => BotDungeonRules.Flat(road.Position, road.To) is >= MinRoad and <= MaxRoad)
            .OrderBy(_ => Random.Shared.Next()).Take(MaxRoadsTried);

        var grounds = new List<BotBattleGround>();
        foreach (var (from, to) in roads)
        {
            var route = world.Template.NavMesh.Find(from, to, true);
            if (route.Kind is not (NavRouteKind.Straight or NavRouteKind.Complete))
                continue;
            if (BotBattleRules.OnTheRoad(from, route.Points, Apart) is not { } road)
                continue;
            if (map.Nodes.Any(node => BotDungeonRules.Flat(node.Position, road.Middle) < VillageDistance)
                || new[] { road.Middle, road.First, road.Second }.Any(place => ZoneGroupAt(world, place) != zoneGroupId))
                continue;

            grounds.Add(new BotBattleGround(zoneGroupId, road.Middle, road.First, road.Second, level));
            if (grounds.Count == GroundsPerZone)
                break;
        }

        Logger.Info($"Bot battles: {grounds.Count} places in {BotChatter.ZoneName(zoneGroupId)}, from level {level}");
        return grounds;
    }

    private static uint ZoneGroupAt(WorldInstance world, JVector place)
    {
        return ZoneManager.Instance.GetZoneByKey(WorldManager.Instance.GetZoneId(world.Template, place.X, place.Y))?.GroupId ?? 0;
    }
}

/// <summary>
/// One of the two raids of a battle
/// </summary>
/// <param name="battle">The battle</param>
/// <param name="meeting">Where the raid gathers</param>
public sealed class BotBattleSide(BotBattle battle, JVector meeting)
{
    /// <summary>A fighter goes for foes this near, in meters</summary>
    private const float Sight = 45f;

    /// <summary>Nobody is followed further than this from the place of the battle, in meters</summary>
    private const float FieldRadius = 110f;

    private volatile bool _isReady;
    private int _size;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    public BotBattle Battle => battle;
    public JVector Meeting => meeting;

    /// <summary>The bots of the raid</summary>
    public BotOuting Outing { get; set; }

    /// <summary>The raid is complete and waits for the other one</summary>
    public bool IsReady
    {
        get => _isReady;
        set => _isReady = value;
    }

    public bool IsGone => Outing is not { Stage: not BotOutingStage.Over };

    /// <summary>Bots of the raid that are alive</summary>
    public int Standing => Outing?.Count(member => member.Character is { IsDead: false }) ?? 0;

    public bool IsBeaten => IsGone || BotBattleRules.IsBeaten(Standing, _size);

    /// <summary>Counts who is there when the fight begins</summary>
    public void Begin()
    {
        _size = Standing;
    }

    /// <summary>
    /// Whom a fighter of this raid goes for next
    /// </summary>
    /// <param name="leader">The leader of the raid, null for the leader itself</param>
    /// <returns>Null while the battle is not on or nobody is in sight</returns>
    public Character FindFoe(Character character, Character leader)
    {
        if (battle.Stage != BotBattleStage.Fighting || !IsOnField(character))
            return null;

        var other = battle.OtherOf(this);
        var zoneAllows = BotPvp.ZoneAllows(BotPvp.ZoneOf(battle.ZoneState, false), false, Config.PvpInTensionZones);
        Character best = null;
        var bestScore = float.MaxValue;
        foreach (var player in WorldManager.GetAround<Character>(character, Sight))
        {
            if (player == null || player.ObjId == character.ObjId || player.IsDead || player.Hp <= 0 || player.IsInDuel || !character.CanSeeTarget(player))
                continue;
            if (!BotBattleRules.IsFoe(other.Includes(player), BotManager.IsBot(player), Config.Pvp, zoneAllows, character.Level - player.Level, Config.PvpMaxLevelsBelow))
                continue;
            if (!IsOnField(player) || !character.CanAttack(player))
                continue;

            var score = BotBattleRules.FoeScore(character.GetDistanceTo(player), player.Hpp, leader?.CurrentTarget?.ObjId == player.ObjId);
            if (score >= bestScore)
                continue;

            best = player;
            bestScore = score;
        }

        return best;
    }

    /// <summary>
    /// Whether a fighter stays on somebody. Whoever keeps hitting it is always fought, others only on the field and until the battle is over.
    /// </summary>
    public bool MayKeep(Character character, Unit target)
    {
        return target is not Character player || character.IsInDuel || character.IsActivelyHostile(player)
            || (battle.Stage == BotBattleStage.Fighting && IsOnField(player));
    }

    /// <summary>
    /// Where the raid looks for the other one, which is wherever the nearest of them stands
    /// </summary>
    public JVector NextPlace(JVector from)
    {
        var foes = battle.OtherOf(this).Outing?.Places().Where(IsOnField).ToList();
        return foes is { Count: > 0 } ? foes.MinBy(place => (place - from).LengthSquared()) : battle.Ground.Place;
    }

    private bool IsOnField(Character character) => IsOnField(character.Transform.World.Position);

    private bool IsOnField(JVector place) => BotDungeonRules.Flat(place, battle.Ground.Place) <= FieldRadius;

    /// <summary>
    /// True for a bot of this raid and for a player who joined it
    /// </summary>
    private bool Includes(Character character)
    {
        if (Outing == null)
            return false;
        if (BotManager.IsBot(character))
            return BotManager.Instance.GetBot(character.Name) is { } bot && Outing.Includes(bot);
        return Outing.Leader?.Character is { } leader && TeamManager.Instance.AreTeamMembers(character.Id, leader.Id);
    }
}

/// <summary>
/// A raid of each side meets the other one in a contested zone. It is over when one of them is beaten.
/// </summary>
public sealed class BotBattle
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private static int s_called;
    private static int s_fought;
    private static int s_won;
    private static int s_fallen;

    private DateTime _startedAt;

    public BotBattle(BotBattleGround ground)
    {
        Ground = ground;
        First = new BotBattleSide(this, ground.First);
        Second = new BotBattleSide(this, ground.Second);
        Interlocked.Increment(ref s_called);
    }

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_called} battles called, {s_fought} fought, {s_won} won by one side, {s_fallen} bots fell";

    public BotBattleGround Ground { get; }
    public BotBattleSide First { get; }
    public BotBattleSide Second { get; }
    public BotBattleStage Stage { get; private set; }

    /// <summary>The side that won, null while it goes on and when nobody did</summary>
    public BotBattleSide Winner { get; private set; }

    /// <summary>True once the two raids went for each other</summary>
    public bool WasFought => _startedAt != default;

    public ZoneConflictType? ZoneState => ZoneManager.Instance.GetZoneGroupById(Ground.ZoneGroupId)?.Conflict?.CurrentZoneState;

    public BotBattleSide OtherOf(BotBattleSide side) => ReferenceEquals(side, First) ? Second : First;

    public static void CountFallen() => Interlocked.Increment(ref s_fallen);

    /// <summary>
    /// Looks how the battle stands, called once a second
    /// </summary>
    public void Update(DateTime now)
    {
        switch (Stage)
        {
            case BotBattleStage.Gathering when First.IsGone || Second.IsGone:
                End(null, "one side did not come");
                break;

            case BotBattleStage.Gathering when First.IsReady && Second.IsReady:
                First.Begin();
                Second.Begin();
                _startedAt = now;
                Interlocked.Increment(ref s_fought);
                Stage = BotBattleStage.Fighting;
                Logger.Info($"Battle in {BotChatter.ZoneName(Ground.ZoneGroupId)} at {Ground.Place.X:0} {Ground.Place.Y:0} begins, {First.Standing} against {Second.Standing}");
                break;

            case BotBattleStage.Fighting:
                var (isFirstBeaten, isSecondBeaten) = (First.IsBeaten, Second.IsBeaten);
                if (isFirstBeaten || isSecondBeaten)
                    End(isFirstBeaten && isSecondBeaten ? null : isFirstBeaten ? Second : First, $"decided after {(now - _startedAt).TotalSeconds:0} seconds");
                else if (now - _startedAt >= TimeSpan.FromMinutes(Math.Max(1, Config.WarRaidMaxMinutes)))
                    End(null, "it took too long");
                break;
        }
    }

    private void End(BotBattleSide winner, string why)
    {
        Winner = winner;
        if (winner != null)
            Interlocked.Increment(ref s_won);
        Stage = BotBattleStage.Over;
        Logger.Info($"Battle in {BotChatter.ZoneName(Ground.ZoneGroupId)} is over, {why}, {First.Standing} against {Second.Standing} left");
    }
}

/// <summary>
/// Leads a raid into a battle. It waits until the other raid is there as well and then goes for it.
/// </summary>
public sealed class BotWarRaid(Bot bot, BotBattleSide side, int partySize) : BotOutingTask(bot, partySize)
{
    /// <summary>The others get this long to come into the raid before the leader looks at them</summary>
    private static readonly TimeSpan s_joinTime = TimeSpan.FromSeconds(6);

    private static readonly TimeSpan s_marchInterval = TimeSpan.FromSeconds(3);

    /// <summary>The leader stands this near to where it looked for the others, in meters</summary>
    private const float ThereRange = 8f;

    private DateTime _since;
    private DateTime _nextMarch;

    public override string Status => side.Battle.Stage switch
    {
        BotBattleStage.Gathering when !side.IsReady => "getting a war raid ready",
        BotBattleStage.Gathering => "waiting for the enemy raid",
        BotBattleStage.Fighting => $"fighting an enemy raid in {BotChatter.ZoneName(side.Battle.Ground.ZoneGroupId)}",
        _ => "done fighting"
    };

    public override BotChatEvent LastWords => IsSuccess ? BotChatEvent.WarWon : side.Battle.WasFought ? BotChatEvent.WarLost : BotChatEvent.WarNoShow;

    public override bool Update(Character character, DateTime now)
    {
        if (_since == default)
            _since = now;

        switch (side.Battle.Stage)
        {
            case BotBattleStage.Gathering:
                if (!side.IsReady && now - _since >= s_joinTime && IsPartyReady(character, now, _since + s_waitLimit))
                    side.IsReady = true;
                break;

            case BotBattleStage.Fighting:
                March(character, now);
                break;

            default:
                Conclude();
                break;
        }

        return Result == null;
    }

    /// <summary>Whom the raid goes for is up to <see cref="BotBattleSide.FindFoe"/>, monsters are only fought off</summary>
    public override Unit FindPrey(Character character, IReadOnlyList<Npc> nearby) => null;

    public override void Stop(string reason)
    {
        if (side.Battle.Stage == BotBattleStage.Over)
            Conclude();
        Result ??= reason;
    }

    private void Conclude()
    {
        var battle = side.Battle;
        IsSuccess = ReferenceEquals(battle.Winner, side);
        Result ??= IsSuccess ? "won" : battle.Winner != null ? "lost" : battle.WasFought ? "ended in a draw" : "met no enemy";
    }

    private void March(Character character, DateTime now)
    {
        if (now < _nextMarch)
            return;
        _nextMarch = now + s_marchInterval;

        var place = character.Transform.World.Position;
        var next = side.NextPlace(place);
        if (BotDungeonRules.Flat(place, next) > ThereRange)
            bot.Mover.Goto(next);
    }
}
