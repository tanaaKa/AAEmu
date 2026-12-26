using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Indun;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Zones;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions about dungeons that need no game state, so they can be tested on their own
/// </summary>
public static class BotDungeonRules
{
    /// <summary>
    /// Whether two places are close enough to each other to stand together. Another floor of the building is not.
    /// </summary>
    public static bool IsNear(JVector a, JVector b, float range, float height)
    {
        return Flat(a, b) <= range && MathF.Abs(a.Z - b.Z) <= height;
    }

    /// <summary>The distance between two places on the map, in meters</summary>
    public static float Flat(JVector a, JVector b)
    {
        var x = a.X - b.X;
        var y = a.Y - b.Y;
        return MathF.Sqrt(x * x + y * y);
    }

    /// <summary>
    /// An instance is of no more use when nobody is inside and only bots could go back in
    /// </summary>
    /// <param name="inside">Characters inside</param>
    /// <param name="mayEnter">Ids of the characters that may enter</param>
    /// <param name="bots">Ids of all bots</param>
    /// <param name="emptyFor">How long nobody has been inside</param>
    public static bool IsLeftover(int inside, IEnumerable<uint> mayEnter, IReadOnlySet<uint> bots, TimeSpan emptyFor)
    {
        return inside == 0 && emptyFor >= TimeSpan.FromSeconds(60) && mayEnter.All(bots.Contains);
    }
}

/// <summary>
/// Takes a bot into dungeons and other instances and out again. A bot in a party goes in after its leader, is brought to
/// the leader when it cannot keep up inside, and leaves when the leader is gone.
/// The way through a dungeon is up to <see cref="BotDungeonRun"/>.
/// </summary>
public class BotDungeon(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The npc at the entrance of every dungeon where the dead come back</summary>
    private const uint PriestessNpcId = 502;

    /// <summary>A bot this close to where its leader went in goes in as well, in meters</summary>
    private const float DoorRange = 6f;

    /// <summary>From further away the bot is brought to the entrance, like a follower that lost its leader, in meters</summary>
    private const float WalkRange = 200f;

    /// <summary>A follower this close to its leader has kept up, in meters</summary>
    private const float LeaderRange = 12f;

    /// <summary>A leader further above or below than this is on another floor, in meters</summary>
    private const float FloorHeight = 4f;

    private const int MaxTries = 3;

    /// <summary>The game changes the world and the place of a character one after the other</summary>
    private static readonly TimeSpan s_settle = TimeSpan.FromMilliseconds(300);

    private static readonly TimeSpan s_walkLimit = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan s_retry = TimeSpan.FromSeconds(5);

    /// <summary>A follower that does not get anywhere for this long is brought to its leader</summary>
    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(8);

    /// <summary>A new dungeon has this long to get ready</summary>
    private static readonly TimeSpan s_openLimit = TimeSpan.FromSeconds(90);

    private static int s_entered;
    private static int s_opened;
    private static int s_refused;
    private static int s_left;
    private static int s_caughtUp;
    private static long s_nextErrorLog;

    private uint? _instanceId;
    private DateTime _changedAt;

    // The instance the leader is in, 0 while there is none to follow into
    private uint _door;
    private bool _isAtDoor;
    private DateTime _enterAt;
    private DateTime _enterBy;
    private int _tries;
    private uint _refusedBy;
    private DateTime _leaveAt;

    // A dungeon the bot opens itself, made on another thread because that takes a while
    private Task<bool> _opening;
    private DateTime _openedAt;

    private JVector _lastPlace;
    private DateTime _movedAt;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_entered} times went in after a leader, {s_opened} opened by bots, {s_refused} times not let in, {s_left} times left, " +
        $"{s_caughtUp} times brought to the leader, {BotDungeons.Removed} empty ones removed";

    /// <summary>True while the bot is in a dungeon or another instance that is no arena</summary>
    public bool IsInside => bot.Character is { } character && InstanceOf(character) != null;

    /// <summary>True while a dungeon is being made for the bot</summary>
    public bool IsOpening => _opening != null;

    private static Dungeon InstanceOf(Character character)
    {
        return character.Transform.InstanceId == WorldManager.DefaultInstanceId ? null : character.ParentWorld?.DungeonInstance;
    }

    /// <summary>
    /// Advances the bot's way in or out by one tick
    /// </summary>
    /// <returns>True while the bot does nothing else</returns>
    public bool Update(Character character, DateTime now)
    {
        try
        {
            return Step(character, now);
        }
        catch (Exception e)
        {
            var tick = Environment.TickCount64;
            if (tick >= Interlocked.Read(ref s_nextErrorLog))
            {
                Interlocked.Exchange(ref s_nextErrorLog, tick + 60_000);
                Logger.Warn(e, $"Bot {bot.Name} had trouble with a dungeon");
            }

            _door = 0;
            _opening = null;
            return false;
        }
    }

    private bool Step(Character character, DateTime now)
    {
        var instanceId = character.Transform.InstanceId;
        _instanceId ??= instanceId;
        if (instanceId != _instanceId)
        {
            if (_changedAt == default)
                _changedAt = now;
            else if (now - _changedAt >= s_settle)
                Arrive(character);
            return true;
        }

        _changedAt = default;
        if (_opening != null)
            return WaitForDungeon(now);

        return InstanceOf(character) != null ? Stay(character, now) : FollowIn(character, now);
    }

    /// <summary>
    /// Does what a client does once it has loaded the world it was sent to, and makes the bot visible there
    /// </summary>
    public void Arrive(Character character)
    {
        bot.Mover.Stop();
        bot.Mover.ClearPath();
        bot.Send<CSInstanceLoadedPacket>();

        var position = character.Transform.World.Position;
        var rotation = character.Transform.World.Rotation;
        character.Hide();
        character.SetPosition(position.X, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z);
        character.Show();

        if (_opening != null)
            Interlocked.Increment(ref s_opened);
        _instanceId = character.Transform.InstanceId;
        _changedAt = default;
        _door = 0;
        _opening = null;
        _leaveAt = default;
        _movedAt = default;
    }

    /// <summary>
    /// Outside of a dungeon the bot looks whether its leader went into one
    /// </summary>
    private bool FollowIn(Character character, DateTime now)
    {
        var leader = Config.Dungeons ? bot.Social.FollowedLeader : null;
        var world = leader == null || leader.DisabledSetPosition || leader.Transform.InstanceId == WorldManager.DefaultInstanceId ? null : leader.ParentWorld;
        if (world?.DungeonInstance is not { FinishedLoading: true } dungeon || world.Id == character.Transform.InstanceId || world.Id == _refusedBy)
        {
            _door = 0;
            return false;
        }

        if (character.IsInDuel)
            return false;

        if (_door != world.Id)
        {
            // Not everybody clicks on the entrance in the same second
            _door = world.Id;
            _isAtDoor = false;
            _tries = 0;
            _enterAt = now + TimeSpan.FromSeconds(2 + Random.Shared.NextDouble() * 4);
            _enterBy = now + s_walkLimit;
        }

        // A fight at the door is finished first, unless there is no end to it
        if (now < _enterBy && (bot.Brain.Target != null || character.IsInBattle))
            return false;

        var entrance = leader.MainWorldPosition?.World.Position;
        if (!_isAtDoor)
        {
            _isAtDoor = true;
            if (entrance is { } door)
            {
                var distance = BotDungeonRules.Flat(character.Transform.World.Position, door);
                if (distance > WalkRange)
                    BotManager.Instance.TeleportNear(bot, door.X, door.Y, door.Z, DoorRange - 2f);
                else if (distance > DoorRange)
                    bot.Mover.Goto(door);
            }

            return true;
        }

        var isThere = entrance == null || bot.Mover.IsIdle || BotDungeonRules.Flat(character.Transform.World.Position, entrance.Value) <= DoorRange;
        if (now >= _enterAt && (isThere || now >= _enterBy))
            Enter(character, leader, world, dungeon, now);
        return true;
    }

    private void Enter(Character character, Character leader, WorldInstance world, Dungeon dungeon, DateTime now)
    {
        var zone = ZoneOf(world);
        _enterAt = now + s_retry;
        if (zone != null && !dungeon.IsSystem && HasOther(character, zone, dungeon))
        {
            // The game would send the bot back into the dungeon of an earlier visit
            _enterAt = now + TimeSpan.FromSeconds(2);
            Task.Run(() => IndunManager.Instance.RequestDeletion(character, zone));
            return;
        }

        PackUp(character);
        var isLetIn = zone != null && (dungeon.IsSystem
            ? IndunManager.Instance.RequestSystemInstance(character, zone.Id, world.ChannelId, out _)
            : IndunManager.Instance.RequestDungeonInstance(character, zone.Id, 0));
        if (character.Transform.InstanceId != _instanceId)
        {
            Interlocked.Increment(ref s_entered);
            Logger.Info($"Bot {bot.Name} went into {world} after {leader.Name}");
            return;
        }

        if (isLetIn || ++_tries < MaxTries)
            return;

        _refusedBy = world.Id;
        _door = 0;
        Interlocked.Increment(ref s_refused);
        bot.Social.Tell(leader, "It does not let me in, I wait outside");
    }

    /// <summary>
    /// Opens a dungeon for the bot and its party and goes in once it is ready
    /// </summary>
    /// <param name="zoneId">Id of the dungeon's zone</param>
    public void Open(Character character, uint zoneId, DateTime now)
    {
        var zone = ZoneManager.Instance.GetZoneById(zoneId);
        PackUp(character);
        _openedAt = now;
        _opening = Task.Run(() =>
        {
            if (zone == null)
                return false;
            if (HasOther(character, zone, null))
                IndunManager.Instance.RequestDeletion(character, zone);
            return IndunManager.Instance.RequestDungeonInstance(character, zoneId, 0);
        });
    }

    private bool WaitForDungeon(DateTime now)
    {
        var isRefused = _opening.IsCompleted && (!_opening.IsCompletedSuccessfully || !_opening.Result);
        if (!isRefused && now - _openedAt < s_openLimit)
            return true;

        if (_opening.IsFaulted)
            Logger.Warn(_opening.Exception, $"Bot {bot.Name} could not open a dungeon");
        _opening = null;
        Interlocked.Increment(ref s_refused);
        return false;
    }

    /// <summary>
    /// Inside, the bot stays with its leader or with the run it leads and otherwise finds its way out
    /// </summary>
    private bool Stay(Character character, DateTime now)
    {
        var leader = bot.Social.Leader;
        if (leader != null && leader.Transform.InstanceId == character.Transform.InstanceId)
        {
            _leaveAt = default;
            CatchUp(character, leader, now);
            return false;
        }

        if (bot.Brain.Outing.IsLeading)
        {
            _leaveAt = default;
            return false;
        }

        // A leader that is not in the world may be back in a moment
        if (_leaveAt == default)
            _leaveAt = now + TimeSpan.FromSeconds(leader == null ? 20 : 3 + Random.Shared.NextDouble() * 4);
        if (now < _leaveAt)
            return false;

        Leave(character);
        return true;
    }

    /// <summary>
    /// Goes back to the place in the main world the bot came from
    /// </summary>
    public void Leave(Character character)
    {
        PackUp(character);
        if (character.MainWorldPosition == null && BotDeaths.StartingPlace(character) is { } start)
        {
            var place = character.Transform.CloneDetached(character);
            place.InstanceId = WorldManager.DefaultInstanceId;
            place.ZoneId = WorldManager.Instance.GetZoneId(WorldManager.Instance.GetWorld(WorldManager.DefaultInstanceId)?.Template, start.X, start.Y);
            place.Local.SetPosition(start.X, start.Y, start.Z);
            character.MainWorldPosition = place;
        }

        _leaveAt = default;
        IndunManager.Instance.RequestLeaveInstance(character);
        Interlocked.Increment(ref s_left);
        Logger.Info($"Bot {bot.Name} left a dungeon");
    }

    /// <summary>
    /// Where the dead come back in the instance the bot is in, its entrance when there is no priestess
    /// </summary>
    public static JVector RevivePlace(Character character)
    {
        var world = character.ParentWorld;
        foreach (var spawner in world.SpawnManager.GetAllSpawners().Values.SelectMany(list => list))
        {
            if (spawner.UnitId == PriestessNpcId)
                return new JVector(spawner.Position.X, spawner.Position.Y, spawner.Position.Z);
        }

        return world.Template.SpawnPosition is { } entrance ? new JVector(entrance.X, entrance.Y, entrance.Z) : character.Transform.World.Position;
    }

    /// <summary>
    /// Brings a follower to its leader when it gets nowhere, over a gap or up to another floor its route does not know
    /// </summary>
    private void CatchUp(Character character, Character leader, DateTime now)
    {
        var place = character.Transform.World.Position;
        var isBusy = bot.Mover.Mode != BotMoveMode.Follow || bot.Brain.Target != null || character.IsInBattle || leader.DisabledSetPosition;
        if (isBusy || _movedAt == default || BotDungeonRules.Flat(place, _lastPlace) > 3f
            || BotDungeonRules.IsNear(place, leader.Transform.World.Position, LeaderRange, FloorHeight))
        {
            _lastPlace = place;
            _movedAt = now;
            return;
        }

        if (now - _movedAt < s_patience)
            return;

        _movedAt = now;
        if (BotManager.Instance.Summon(bot, leader, out _))
            Interlocked.Increment(ref s_caughtUp);
    }

    /// <summary>
    /// Gets off the mount, sends the pet away and remembers the place to come back to
    /// </summary>
    private void PackUp(Character character)
    {
        bot.Brain.PackUp(character);
        if (character.Transform.InstanceId == WorldManager.DefaultInstanceId)
            character.MainWorldPosition = character.Transform.CloneDetached(character);
    }

    private static Zone ZoneOf(WorldInstance world)
    {
        return ZoneManager.Instance.GetZoneByKey(world.Template.ZoneKeys.FirstOrDefault());
    }

    private static bool HasOther(Character character, Zone zone, Dungeon dungeon)
    {
        return WorldManager.Instance.GetWorlds().Any(world => world.DungeonInstance is { IsSystem: false } other && !ReferenceEquals(other, dungeon)
            && world.Template.ZoneKeys.Contains(zone.ZoneKey) && other.PlayersWithAccess.Contains(character.Id));
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        _instanceId = null;
        _changedAt = default;
        _door = 0;
        _tries = 0;
        _refusedBy = 0;
        _leaveAt = default;
        _opening = null;
        _movedAt = default;
    }
}

/// <summary>
/// Removes the dungeons bots have left behind. The game keeps one for as long as somebody could go back in.
/// </summary>
public static class BotDungeons
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(30);
    private static readonly Dictionary<uint, DateTime> s_emptySince = [];
    private static DateTime s_nextPass;

    /// <summary>For /bot info</summary>
    public static int Removed { get; private set; }

    /// <summary>
    /// Called from the bot manager's upkeep loop
    /// </summary>
    public static void Upkeep(DateTime now)
    {
        if (now < s_nextPass)
            return;
        s_nextPass = now + s_interval;

        HashSet<uint> bots = null;
        foreach (var world in WorldManager.Instance.GetWorlds())
        {
            if (world.DungeonInstance is not { IsSystem: false, FinishedLoading: true } dungeon)
                continue;

            var inside = world.GetCharacterCount();
            if (inside > 0 || dungeon.EnterRequests.Count > 0)
            {
                s_emptySince.Remove(world.Id);
                continue;
            }

            if (!s_emptySince.TryGetValue(world.Id, out var since))
            {
                s_emptySince[world.Id] = now;
                continue;
            }

            bots ??= BotManager.Instance.GetBots().Select(bot => bot.CharacterId).ToHashSet();
            if (!BotDungeonRules.IsLeftover(inside, dungeon.PlayersWithAccess.ToArray(), bots, now - since))
                continue;

            s_emptySince.Remove(world.Id);
            Removed++;
            Logger.Info($"Removing {world}, bots left it and nobody else may enter");
            Task.Run(() =>
            {
                try
                {
                    dungeon.PlayersWithAccess.Clear();
                    dungeon.DestroyDungeon();
                }
                catch (Exception e)
                {
                    Logger.Warn(e, "Could not remove a dungeon bots have left");
                }
            });
        }
    }
}
