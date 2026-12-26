using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Physics.Util;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The decisions of a helmsman that need no game state, so they can be tested on their own
/// </summary>
public static class BotSailorRules
{
    private const int FullThrottle = 127;

    /// <summary>The rudder is fully turned from this many degrees off course</summary>
    private const float FullRudderAt = 20f;

    /// <summary>A bot that turns this fast lets go of the rudder this much earlier, in seconds</summary>
    private const float Foresight = 2.5f;

    /// <summary>
    /// How fast a ship should go. It turns slowly, so it has to be slow in a tight bend.
    /// </summary>
    /// <param name="offCourseDeg">How far the bow points away from the goal in degrees</param>
    /// <param name="distance">To the next corner of the way in meters</param>
    /// <param name="isLast">True when the ship has to stop there</param>
    /// <param name="topSpeed">In meters per second</param>
    public static float WantedSpeed(float offCourseDeg, float distance, bool isLast, float topSpeed)
    {
        var off = MathF.Abs(offCourseDeg);
        var speed = off <= 10f ? topSpeed : topSpeed * Math.Clamp(1f - (off - 10f) / 50f, 0.12f, 1f);
        return isLast ? MathF.Min(speed, 0.8f + distance / 9f) : speed;
    }

    /// <summary>
    /// The throttle that brings a ship from one speed to another, backwards to brake
    /// </summary>
    public static sbyte Throttle(float speed, float wanted)
    {
        var difference = wanted - speed;
        if (difference is < 0f and > -0.4f)
            return 0;
        return (sbyte)Math.Clamp(difference * 90f, -FullThrottle, FullThrottle);
    }

    /// <summary>
    /// The rudder that turns the bow to where the ship should go
    /// </summary>
    /// <param name="offCourseDeg">Positive when the goal lies to the left</param>
    /// <param name="turnDegPerSecond">Positive while the ship turns to the left</param>
    public static sbyte Rudder(float offCourseDeg, float turnDegPerSecond)
    {
        var rest = MathF.IEEERemainder(offCourseDeg, 360f) - turnDegPerSecond * Foresight;
        if (MathF.Abs(rest) < 1.5f)
            return 0;

        // The game turns a ship to the right with a positive rudder
        return (sbyte)-Math.Clamp(rest / FullRudderAt * FullThrottle, -FullThrottle, FullThrottle);
    }

    /// <summary>
    /// Whether a ship may head for the next corner. A ship that went past one does not turn around for it.
    /// </summary>
    public static bool IsPassed(JVector ship, JVector corner, JVector previous, float range)
    {
        var (dx, dy) = (ship.X - corner.X, ship.Y - corner.Y);
        if (dx * dx + dy * dy <= range * range)
            return true;
        return dx * (corner.X - previous.X) + dy * (corner.Y - previous.Y) > 0f && dx * dx + dy * dy <= range * range * 9f;
    }
}

/// <summary>
/// Takes a bot over the sea. It calls its ship at a harbor, swims to it, steers it with the packets of a client and swims
/// ashore at the other end.
/// </summary>
public class BotSailor(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private enum Stage
    {
        None,
        ToStand,
        Calling,
        Boarding,
        Sailing,
        Leaving,
        Ashore
    }

    /// <summary>Scroll of the clipper, a small sailing ship for one</summary>
    internal const uint ShipItemId = 17626;

    private const float StandRange = 3f;
    private const float BoardRange = 12f;
    private const float CornerRange = 45f;
    private const float BerthRange = 14f;

    /// <summary>Nobody calls a ship while another one lies this close to the berth, in meters</summary>
    private const float BerthRoom = 30f;

    /// <summary>A bot swims the rest when its ship hangs this close to the berth, in meters</summary>
    private const float SwimRange = 90f;

    /// <summary>A ship that moved less than this in <see cref="s_stuckAfter"/> hangs on something, in meters</summary>
    private const float StuckDistance = 6f;

    private const int MaxDetours = 5;

    private static readonly TimeSpan s_toStandLimit = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan s_callLimit = TimeSpan.FromSeconds(14);
    private static readonly TimeSpan s_callRetry = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan s_boardLimit = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan s_stuckAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_stuckAtBerthAfter = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan s_backOff = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan s_waitForBerth = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan s_ashoreLimit = TimeSpan.FromSeconds(60);

    /// <summary>The slowest speed over a whole voyage a bot puts up with, in meters per second</summary>
    private const float SlowestVoyage = 1.5f;

    private static int s_active;
    private static int s_started;
    private static int s_arrived;
    private static int s_failed;
    private static int s_detours;
    private static int s_bought;
    private static long s_metersSailed;

    private Stage _stage;
    private DateTime _stageAt;
    private DateTime _callAgainAt;
    private DateTime _waitingSince;
    private BotVoyage _voyage;
    private IReadOnlyList<JVector> _way;
    private int _corner;
    private JVector _previousCorner;
    private volatile Slave _ship;
    private volatile Task _leaving;
    private DateTime _sailedFrom;
    private DateTime _checkedAt;
    private JVector _checkedPlace;
    private DateTime _backOffUntil;
    private Task<List<JVector>> _detour;
    private int _detours;
    private float _lastHeading;
    private DateTime _lastSteer;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_active} bots at sea, {s_started} voyages, {s_arrived} arrived after {s_metersSailed / 1000f:F1} km, "
        + $"{s_failed} failed, {s_detours} detours, {s_bought} ships bought, {BotSeaChart.Diagnostics}";

    /// <summary>True from the moment the bot goes to its ship until it is ashore again</summary>
    public bool IsBusy => _stage != Stage.None;

    /// <summary>True while the bot does nothing but sail</summary>
    public bool IsAtSea => _stage >= Stage.Calling;

    /// <summary>True when the last voyage ended where it should</summary>
    public bool HasArrived { get; private set; }

    /// <summary>What the bot is doing, for /bot status</summary>
    public string Activity => _stage switch
    {
        Stage.None => "",
        Stage.ToStand => "going to the shore",
        Stage.Calling => "calling its ship",
        Stage.Boarding => "swimming to its ship",
        Stage.Sailing => "sailing",
        _ => "going ashore"
    };

    /// <summary>
    /// Whether this bot goes to sea and may do so now
    /// </summary>
    public bool MaySail(Character character)
    {
        return IsSailor(bot, character) && s_active < Config.SeaRunMaxActive && !bot.Dungeon.IsInside && HasShip(character)
            && BotSeaChart.Prepare(character.ParentWorld);
    }

    /// <summary>Whether a bot is one of those that go to sea</summary>
    internal static bool IsSailor(Bot bot, Character character)
    {
        return Config.PackRuns && Config.SeaRuns && character.Level >= Config.SeaRunMinLevel && BotCartRules.IsDriver(bot.Name + "sea", Config.SeaRunPercent);
    }

    internal static bool OwnsShip(Character character) => character.Inventory.Bag.Items.Any(item => item?.TemplateId == ShipItemId);

    private static bool HasShip(Character character)
    {
        return OwnsShip(character)
            || (Config.GiveShips && character.Money >= Config.ShipPrice && character.Inventory.Bag.FreeSlotCount >= 1);
    }

    /// <summary>
    /// Begins a voyage, the bot stands near the harbor it starts at
    /// </summary>
    public void Start(BotVoyage voyage, DateTime now)
    {
        Reset();
        HasArrived = false;
        _voyage = voyage;
        _way = voyage.Way;
        _corner = 0;
        _previousCorner = voyage.From.Berth;
        _detours = 0;
        Interlocked.Increment(ref s_active);
        Interlocked.Increment(ref s_started);
        Enter(Stage.ToStand, now);
        bot.Mover.Goto(voyage.From.Stand);
    }

    private void Enter(Stage stage, DateTime now)
    {
        _stage = stage;
        _stageAt = now;
    }

    /// <summary>
    /// Called on every decision tick while the bot is busy with its voyage
    /// </summary>
    public void Update(Character character, DateTime now)
    {
        if (_stage == Stage.None)
            return;

        try
        {
            Step(character, now);
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} had trouble at sea");
            Fail(character, "an error");
        }
    }

    private void Step(Character character, DateTime now)
    {
        var place = character.Transform.World.Position;
        switch (_stage)
        {
            case Stage.ToStand:
                if (Flat(place, _voyage.From.Stand) <= StandRange)
                {
                    bot.Mover.Stop();
                    bot.Mover.Look(_voyage.From.Berth);
                    _callAgainAt = now + TimeSpan.FromSeconds(Random.Shared.Next(1, 5));
                    _waitingSince = now;
                    Enter(Stage.Calling, now);
                }
                else if (now - _stageAt > s_toStandLimit)
                {
                    Fail(character, "no way to the shore");
                }
                else if (bot.Mover.IsIdle)
                {
                    bot.Mover.Goto(_voyage.From.Stand);
                }

                break;
            case Stage.Calling:
                Call(character, now);
                break;
            case Stage.Boarding:
                Board(character, place, now);
                break;
            case Stage.Sailing:
                Sail(character, now);
                break;
            case Stage.Leaving:
                // The ship has to be gone from under the bot before it swims
                bot.Mover.Goto(_voyage.To.Stand);
                Enter(Stage.Ashore, now);
                break;
            case Stage.Ashore:
                if (Flat(place, _voyage.To.Stand) <= StandRange || (!bot.Mover.IsSwimming && now - _stageAt > TimeSpan.FromSeconds(6))
                    || now - _stageAt > s_ashoreLimit)
                {
                    End(true);
                }
                else if (bot.Mover.IsIdle)
                {
                    bot.Mover.Goto(_voyage.To.Stand);
                }

                break;
        }
    }

    #region Ship

    private void Call(Character character, DateTime now)
    {
        var manager = character.ParentWorld.SlaveManager;
        if (_leaving is { IsCompleted: false })
            return;

        if (manager.GetActiveSlaveByOwnerObjId(character.ObjId) is { IsVisible: true } ship)
        {
            if (ship.Template.IsABoat())
            {
                _ship = ship;
                bot.Mover.PauseUntil(default);
                Enter(Stage.Boarding, now);
            }
            else
            {
                // A wagon the bot left somewhere is in the way of the ship
                SendAway(character, ship);
            }

            return;
        }

        if (now - _stageAt > s_boardLimit)
        {
            Fail(character, "no ship came");
            return;
        }

        if (now < _callAgainAt || character.SkillTask != null || character.IsRiding)
            return;

        // Two ships in one place get stuck in each other
        if (IsBerthTaken(character))
        {
            _callAgainAt = now + TimeSpan.FromSeconds(3);
            if (now - _waitingSince < s_waitForBerth)
                _stageAt = now;
            return;
        }

        _callAgainAt = now + s_callRetry;
        var item = character.Inventory.Bag.Items.FirstOrDefault(item => item?.TemplateId == ShipItemId) ?? Buy(character);
        if (item == null || SkillManager.Instance.GetSkillTemplate(item.Template.UseSkillId) is not { } template)
        {
            Fail(character, "no ship to call");
            return;
        }

        var place = character.Transform.World.Position;
        bot.Mover.Look(_voyage.From.Berth);
        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id };
        var target = new SkillCastPositionTarget { PosX = place.X, PosY = place.Y, PosZ = place.Z };
        var result = new Skill(template, character).Use(character, caster, target, SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result != SkillResult.Success)
            return;

        bot.Mover.PauseUntil(now + s_callLimit);
        _callAgainAt = now + s_callLimit;
    }

    private bool IsBerthTaken(Character character)
    {
        return WorldManager.GetAround<Slave>(character, 90f)
            .Any(ship => ship.Template.IsABoat() && Flat(ship.Transform.World.Position, _voyage.From.Berth) < BerthRoom);
    }

    private static Item Buy(Character character)
    {
        if (!Config.GiveShips || character.Money < Config.ShipPrice || character.Inventory.Bag.FreeSlotCount < 1)
            return null;

        var item = ItemManager.Instance.Create(ShipItemId, 1, 0);
        if (item?.Template is not SummonSlaveTemplate || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
            return null;

        if (Config.ShipPrice > 0)
            character.SubtractMoney(SlotType.Inventory, Config.ShipPrice, ItemTaskType.StoreBuy);
        Interlocked.Increment(ref s_bought);
        return item;
    }

    private void Board(Character character, JVector place, DateTime now)
    {
        var ship = _ship;
        if (ship == null || ship.IsDead || ship.ObjId == 0)
        {
            Fail(character, "the ship is gone");
            return;
        }

        // Nobody can sail before the ship has fully come out of its portal
        if (ship.SpawnTime.AddSeconds(ship.Template.PortalTime + 0.5f) > DateTime.UtcNow)
            return;

        var distance = Flat(place, ship.Transform.World.Position);
        if (distance > BoardRange && now - _stageAt < s_boardLimit)
        {
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(ship.Transform.World.Position);
            return;
        }

        bot.Mover.Stop();
        var tlId = ship.TlId;
        bot.Send<CSBindSlavePacket>(stream => stream.Write(tlId));
        if (!IsAtHelm(character, ship))
        {
            Fail(character, "it could not go on board");
            return;
        }

        bot.Mover.ClearPath();
        _sailedFrom = now;
        _checkedAt = now;
        _checkedPlace = ship.Transform.World.Position;
        _backOffUntil = default;
        _lastSteer = default;
        Enter(Stage.Sailing, now);
    }

    private static bool IsAtHelm(Character character, Slave ship)
    {
        return ship.AttachedCharacters.TryGetValue(AttachPointKind.Driver, out var driver) && driver == character;
    }

    private void GetOff(Character character)
    {
        if (_ship is not { } ship || !IsAtHelm(character, ship))
            return;

        var tlId = ship.TlId;
        bot.Send<CSDiscardSlavePacket>(stream => stream.Write(tlId));
        bot.Mover.ClearPath();
    }

    /// <summary>
    /// Sends the ship away. It is saved to the database, which is done on another thread.
    /// </summary>
    private void SendAway(Character character, Slave ship)
    {
        var manager = ship.ParentWorld?.SlaveManager;
        _leaving = Task.Run(() =>
        {
            try
            {
                manager?.Delete(character, ship.ObjId, true);
            }
            catch (Exception e)
            {
                Logger.Warn(e, $"The ship of bot {bot.Name} could not be sent away");
            }
        });
    }

    #endregion

    #region Helm

    private void Sail(Character character, DateTime now)
    {
        var ship = _ship;
        if (ship == null || ship.IsDead || ship.ObjId == 0 || !IsAtHelm(character, ship) || ship.RigidBody is not { } hull)
        {
            Fail(character, "the ship is lost");
            return;
        }

        if (now - _sailedFrom > TimeSpan.FromSeconds(120f + _voyage.Length / SlowestVoyage))
        {
            Fail(character, "it took too long");
            return;
        }

        var place = ship.Transform.World.Position;
        var (forwardX, forwardY) = PhysicsUtil.GetForward(ship.Transform.World.Rotation.Z);
        var heading = MathF.Atan2(forwardY, forwardX) * 180f / MathF.PI;
        var velocity = hull.Velocity;
        var speed = velocity.X * forwardX + velocity.Y * forwardY;
        var seconds = (float)(now - _lastSteer).TotalSeconds;
        var turn = seconds is > 0.05f and < 2f ? MathF.IEEERemainder(heading - _lastHeading, 360f) / seconds : 0f;
        _lastHeading = heading;
        _lastSteer = now;

        if (_detour != null)
        {
            if (_detour.IsCompletedSuccessfully && _detour.Result is { Count: > 0 } way)
            {
                _way = way;
                _corner = 0;
                _previousCorner = place;
                _detour = null;
            }
            else if (_detour.IsCompleted)
            {
                // No way around, the bot tries the same way once more after it backed off
                _detour = null;
            }
        }

        while (_corner < _way.Count - 1 && BotSailorRules.IsPassed(place, _way[_corner], _previousCorner, CornerRange))
            _previousCorner = _way[_corner++];

        var isLast = _corner == _way.Count - 1;
        var goal = _way[_corner];
        var distance = Flat(place, goal);
        if (isLast && (distance <= BerthRange || (distance <= BerthRange * 2.5f && MathF.Abs(speed) < 1f)))
        {
            Arrive(character, now);
            return;
        }

        if (CheckProgress(character, ship, place, distance, isLast, forwardX, forwardY, now))
            return;

        if (now < _backOffUntil)
        {
            Steer(ship, -127, 0);
            return;
        }

        var offCourse = MathF.IEEERemainder(MathF.Atan2(goal.Y - place.Y, goal.X - place.X) * 180f / MathF.PI - heading, 360f);
        var wanted = BotSailorRules.WantedSpeed(offCourse, distance, isLast, ship.ShipController?.ShipModel.Velocity ?? 10f);
        Steer(ship, BotSailorRules.Throttle(speed, wanted), BotSailorRules.Rudder(offCourse, turn));
    }

    /// <summary>
    /// Backs off and looks for another way when the ship hangs on something
    /// </summary>
    /// <returns>True when the voyage is over</returns>
    private bool CheckProgress(Character character, Slave ship, JVector place, float distance, bool isLast, float forwardX, float forwardY, DateTime now)
    {
        if (Flat(place, _checkedPlace) >= StuckDistance)
        {
            _checkedPlace = place;
            _checkedAt = now;
            return false;
        }

        // A ship that runs aground at the berth takes damage as long as it stays there
        var isNearlyThere = isLast && distance < SwimRange;
        if (now - _checkedAt < (isNearlyThere ? s_stuckAtBerthAfter : s_stuckAfter))
            return false;

        _checkedPlace = place;
        _checkedAt = now;

        if (isNearlyThere)
        {
            Arrive(character, now);
            return true;
        }

        if (++_detours > MaxDetours || BotSeaChart.Grid is not { } grid)
        {
            Fail(character, "it is stuck");
            return true;
        }

        Interlocked.Increment(ref s_detours);
        Logger.Info($"The ship of bot {bot.Name} hangs on something at {place.X:0} {place.Y:0}");
        if (Flat(place, _voyage.From.Berth) > SwimRange)
            BotSeaChart.Block(new JVector(place.X + forwardX * 24f, place.Y + forwardY * 24f, place.Z));
        var goal = _voyage.To.Berth;
        var from = new JVector(place.X - forwardX * 30f, place.Y - forwardY * 30f, place.Z);
        _detour = Task.Run(() => grid.FindRoute(from, goal));
        _backOffUntil = now + s_backOff;
        return false;
    }

    private void Steer(Slave ship, sbyte throttle, sbyte rudder)
    {
        var moveType = (ShipRequestMoveType)MoveType.GetType(MoveTypeEnum.ShipRequest);
        moveType.Time = (uint)(DateTime.UtcNow - DateTime.UtcNow.Date).TotalMilliseconds;
        moveType.Throttle = throttle;
        moveType.Steering = rudder;
        var objId = ship.ObjId;
        bot.Send<CSMoveUnitPacket>(stream =>
        {
            stream.WriteBc(objId);
            stream.Write((byte)MoveTypeEnum.ShipRequest);
            stream.Write(moveType);
        });
    }

    private void Arrive(Character character, DateTime now)
    {
        GetOff(character);
        if (_ship is { } ship)
            SendAway(character, ship);
        _ship = null;
        Enter(Stage.Leaving, now);
    }

    #endregion

    /// <summary>
    /// Gives a voyage up. A bot out at sea goes back to where it came from, the way a player uses the recall skill.
    /// </summary>
    private void Fail(Character character, string reason)
    {
        var place = character.Transform.World.Position;
        Logger.Info($"Bot {bot.Name} gave up its voyage while {Activity} at {place.X:0} {place.Y:0}: {reason}");
        var home = _voyage?.From.Stand;
        var wasAtSea = _stage >= Stage.Boarding;
        GetOff(character);
        if (_ship is { } ship)
            SendAway(character, ship);
        End(false);
        if (wasAtSea && home is { } stand && !character.IsDead)
            BotManager.Instance.Teleport(bot, stand.X, stand.Y, stand.Z);
    }

    private void End(bool arrived)
    {
        if (_stage != Stage.None)
        {
            Interlocked.Decrement(ref s_active);
            Interlocked.Increment(ref arrived ? ref s_arrived : ref s_failed);
            if (arrived)
                Interlocked.Add(ref s_metersSailed, (long)_voyage.Length);
        }

        HasArrived = arrived;
        _stage = Stage.None;
        _voyage = null;
        _way = null;
        _ship = null;
        _detour = null;
        bot.Mover.PauseUntil(default);
    }

    /// <summary>
    /// Leaves the ship at once, for a bot that died or is taken somewhere else
    /// </summary>
    public void LetGo(Character character)
    {
        if (_stage == Stage.None)
            return;

        GetOff(character);
        if (_ship is { } ship)
            SendAway(character, ship);
        End(false);
    }

    /// <summary>
    /// Forgets the voyage when the bot leaves the world, the game itself removes the ship
    /// </summary>
    public void Reset()
    {
        if (_stage != Stage.None)
            End(false);
    }

    private static float Flat(JVector a, JVector b)
    {
        return BotDungeonRules.Flat(a, b);
    }
}
