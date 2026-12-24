using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Gimmicks;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>How a ride goes</summary>
public enum BotPassage
{
    /// <summary>There is no ride</summary>
    None,

    /// <summary>The bot is on its way to the stop, waiting, riding or on its way back to the ground</summary>
    Busy,

    /// <summary>The bot stands on the ground at the stop it wanted to go to</summary>
    Arrived,

    /// <summary>The ride could not be taken or ended somewhere else</summary>
    Failed
}

/// <summary>
/// Has a bot ride a carriage or an airship the way a player does. For a carriage it walks to the stop, waits, and
/// takes a seat on one of the benches. For an airship it climbs the tower of the dock over the stairs or with the
/// lift, walks over the gangway onto the deck, stands there during the flight and comes down the tower at the other end.
/// On decks and lifts the bot is moved along with what it stands on, see <see cref="TryStep"/>.
/// </summary>
public class BotPassenger(Bot bot)
{
    private enum Stage
    {
        None,
        FindDock,
        ToTower,
        Climb,
        WaitForLift,
        LiftUp,
        LeaveLiftUp,
        ToPlatform,
        WaitForShip,
        Board,
        Aboard,
        GetOff,
        ToLift,
        WaitForLiftDown,
        LiftDown,
        LeaveLiftDown,
        Descend,
        ToDoor,
        WaitForCarriage,
        TakeSeat,
        Seated,
        Over
    }

    private enum Walked
    {
        Partly,
        Through,
        Lost
    }

    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>An airship is boarded or left only while it stands at least this much longer, in seconds</summary>
    private const float GangwaySeconds = 10f;

    /// <summary>A carriage is boarded only while it stands at least this much longer, in seconds</summary>
    private const float DoorSeconds = 2f;

    /// <summary>A lift is entered only while it stands at least this much longer, in seconds</summary>
    private const float LiftSeconds = 1.5f;

    /// <summary>A bot this far from where the deck should have carried it was moved by something else, in meters</summary>
    private const float LostRange = 25f;

    /// <summary>A bot that wants to go along a way has to be this close to it, in meters</summary>
    private const float WayRange = 10f;

    /// <summary>A bot under attack leaves its bench below this much of its health, in percent</summary>
    private const int LeaveSeatHealth = 60;

    private static readonly TimeSpan s_seatTime = TimeSpan.FromSeconds(3);

    private static int s_byCarriage;
    private static int s_byAirship;
    private static int s_failed;
    private static int s_full;
    private static int s_rescued;
    private static int s_aboard;
    private static long s_nextErrorLog;

    private readonly object _lock = new();

    // What the bot stands on, shared with the movement tick
    private GameObjectFloor _floor;
    private JVector _place;
    private Queue<JVector> _steps = new();
    private float _facing;
    private JVector _shownAt;
    private bool _shown;
    private bool _wasMoved;

    private Stage _stage;
    private DateTime _limit;
    private DateTime _now;
    private BotTravelRide _ride;
    private BotTransferLine _line;
    private BotDock _dock;
    private IReadOnlyList<JVector> _down;
    private IReadOnlyList<JVector> _walking;
    private readonly HashSet<uint> _triedSeats = [];
    private bool _missed;
    private bool _alone;
    private bool _counted;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_byCarriage} rides by carriage, {s_byAirship} by airship, {s_aboard} aboard now, {s_failed} given up, "
        + $"{s_full} found no seat, {s_rescued} put back on the ground; {BotTransfers.Diagnostics}";

    /// <summary>True from the moment a ride starts until the bot stands on the ground again</summary>
    public bool IsBusy => _stage is not (Stage.None or Stage.Over);

    /// <summary>True while something else moves the bot: a bench, a deck or a lift</summary>
    public bool IsCarried => _floor != null || _stage == Stage.Seated;

    /// <summary>True while the bot is up in a tower or being carried, where it can do nothing else</summary>
    public bool IsAloft => IsCarried || _stage is > Stage.ToTower and < Stage.ToDoor;

    /// <summary>True once nobody waits for the end of the ride any more, the bot only comes back to the ground</summary>
    public bool IsQuitting => _alone;

    /// <summary>What the bot is doing, for the bot list</summary>
    public string Status
    {
        get
        {
            var what = _line is { IsAirship: true } ? "airship" : "carriage";
            return _stage switch
            {
                Stage.WaitForShip or Stage.WaitForCarriage => $"waiting for the {what}",
                Stage.Board or Stage.Aboard or Stage.TakeSeat or Stage.Seated => $"riding the {what}",
                >= Stage.GetOff and <= Stage.Descend => $"getting off the {what}",
                _ => $"on the way to the {what}"
            };
        }
    }

    /// <summary>
    /// Sends the bot on a ride, from the ground near the stop
    /// </summary>
    public void Start(Character character, BotTravelRide ride, DateTime now)
    {
        Reset();
        _now = now;
        _ride = ride;
        _line = BotTransfers.Get(ride.Line);
        if (character.IsRiding)
            bot.Brain.DismountLostMount(character);

        if (_line == null)
            Finish(false);
        else if (_line.IsAirship)
            Enter(Stage.FindDock, 40);
        else
            Enter(Stage.ToDoor, 90);
    }

    /// <summary>
    /// Ends the ride for whoever asked for it. A bot in the air or up in a tower first comes down by itself.
    /// </summary>
    public void Quit()
    {
        if (!IsAloft || _stage == Stage.Seated)
        {
            if (bot.Character is { } character)
                LeaveSeat(character);
            Reset();
            return;
        }

        _now = DateTime.UtcNow;
        _alone = _missed = true;
        if (_stage is Stage.Climb or Stage.WaitForLift)
            Descend();
        else if (_stage == Stage.WaitForShip)
            GoDown(false);
    }

    /// <summary>
    /// Lets go of whatever carries the bot, for when it died or is moved somewhere else
    /// </summary>
    public void LetGo(Character character)
    {
        if (_stage == Stage.None)
            return;

        LeaveSeat(character);
        Reset();
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        lock (_lock)
        {
            _floor = null;
            _steps.Clear();
            _shown = false;
            _wasMoved = false;
        }

        if (_counted)
            Interlocked.Decrement(ref s_aboard);
        _counted = false;
        _stage = Stage.None;
        _ride = null;
        _line = null;
        _dock = null;
        _down = null;
        _walking = null;
        _triedSeats.Clear();
        _missed = false;
        _alone = false;
    }

    /// <summary>
    /// Keeps the ride going. Called on every decision tick on which the bot is free for it.
    /// </summary>
    /// <returns>How it goes. The way it ended is told until the next ride starts or <see cref="Reset"/> is called.</returns>
    public BotPassage Update(Character character, DateTime now)
    {
        _now = now;
        try
        {
            if (_wasMoved)
            {
                // A player or the server took the bot off the deck
                Finish(false);
            }
            else if (IsBusy)
            {
                if (now > _limit)
                    TimeIsUp(character);
                else
                    Advance(character);
            }
        }
        catch (Exception e)
        {
            Report(e);
            Rescue(character);
        }

        if (_stage == Stage.Over && _alone)
            Reset();

        return _stage switch
        {
            Stage.None => BotPassage.None,
            Stage.Over => _missed ? BotPassage.Failed : BotPassage.Arrived,
            _ => BotPassage.Busy
        };
    }

    private void Enter(Stage stage, float seconds)
    {
        _stage = stage;
        _limit = _now + TimeSpan.FromSeconds(seconds);
        _walking = null;
    }

    private void Finish(bool arrived)
    {
        if (!arrived)
        {
            _missed = true;
            if (!_alone)
                Interlocked.Increment(ref s_failed);
        }

        lock (_lock)
        {
            _floor = null;
            _steps.Clear();
        }

        _stage = Stage.Over;
    }

    private void Advance(Character character)
    {
        switch (_stage)
        {
            case Stage.FindDock:
                var search = _line.FindDock(character.ParentWorld, _ride.From);
                if (!search.IsCompleted)
                    break;

                // Climbing a tower only to see the ship leave is not worth it
                _dock = search.Result;
                if (_dock == null || Wait(_dock.ClimbSeconds(Config.RunSpeed)) > Config.TravelRideMaxWaitSeconds)
                    Finish(false);
                else
                    Enter(Stage.ToTower, 150);
                break;

            case Stage.ToTower:
                // A bot that is already on the way up does not go back to its beginning
                BotTransferRules.NextOnWay(_dock.Up, character.Transform.World.Position, out var off);
                if (off < 4f || WalkTo(character, _dock.Ground, 2.5f))
                    Enter(Stage.Climb, WalkSeconds(_dock.Up));
                break;

            case Stage.Climb:
                var climbed = WalkAlong(character, _dock.Up);
                if (climbed == Walked.Lost)
                    Enter(Stage.ToTower, 150);
                else if (climbed == Walked.Through && _dock.Lift != null)
                    Enter(Stage.WaitForLift, 90);
                else if (climbed == Walked.Through)
                    WaitForShip(character);
                break;

            case Stage.WaitForLift:
                if (LiftIsAt(_dock.Lift.Spawner.BottomZ, LiftSeconds))
                {
                    StepOnLift(character);
                    Enter(Stage.LiftUp, 60);
                }

                break;

            case Stage.LiftUp:
                if (LiftIsAt(_dock.Lift.Spawner.TopZ, 0f))
                {
                    WalkOff([_dock.FromLift[0]]);
                    Enter(Stage.LeaveLiftUp, 20);
                }

                break;

            case Stage.LeaveLiftUp:
                if (StepOff())
                    Enter(Stage.ToPlatform, WalkSeconds(_dock.FromLift));
                break;

            case Stage.ToPlatform:
                if (WalkThrough(character, _dock.FromLift))
                    WaitForShip(character);
                break;

            case Stage.WaitForShip:
                if (_line.IsAt(_ride.From) && _line.Transport.TimeLeft > GangwaySeconds * 1000f)
                {
                    bot.Brain.Pet.Dismiss(character);
                    bot.Social.Chatter.React(character, BotChatEvent.RideBoarded, null, Config.TravelRideChatPercent);
                    StepOn(character, new GameObjectFloor(_line.Transport));
                    Walk(BotTransferRules.Gangway(_dock.Side, BotTransferRules.DeckPlace(_dock.Side, Random.Shared.NextSingle(), Random.Shared.NextSingle())));
                    CountAboard();
                    Enter(Stage.Board, 60);
                }

                break;

            case Stage.Board:
                if (HasSteps)
                    break;

                // The other dock is looked up during the flight
                _line.FindDock(character.ParentWorld, _ride.To);
                LookOut();
                Enter(Stage.Aboard, _line.Schedule.RoundSeconds * 1.5f + 120f);
                break;

            case Stage.Aboard:
                LeaveShip(character);
                break;

            case Stage.GetOff:
                if (StepOff())
                    GoDown(true);
                break;

            case Stage.ToLift:
                if (WalkThrough(character, _down))
                    Enter(Stage.WaitForLiftDown, 90);
                break;

            case Stage.WaitForLiftDown:
                if (LiftIsAt(_dock.Lift.Spawner.TopZ, LiftSeconds))
                {
                    StepOnLift(character);
                    Enter(Stage.LiftDown, 60);
                }

                break;

            case Stage.LiftDown:
                if (LiftIsAt(_dock.Lift.Spawner.BottomZ, 0f))
                {
                    WalkOff([_dock.Up[^1]]);
                    Enter(Stage.LeaveLiftDown, 20);
                }

                break;

            case Stage.LeaveLiftDown:
                if (StepOff())
                    Descend();
                break;

            case Stage.Descend:
                if (WalkThrough(character, _down))
                    Finish(!_missed);
                break;

            case Stage.ToDoor:
                var stop = _line.Schedule.Stops[_ride.From];
                if (!WalkTo(character, BotTransferRules.CarriageDoor(stop.Position, stop.Angle), 1f))
                    break;

                if (Wait(0f) > Config.TravelRideMaxWaitSeconds)
                {
                    Finish(false);
                    break;
                }

                bot.Social.Chatter.React(character, BotChatEvent.RideWait, null, Config.TravelRideChatPercent);
                Enter(Stage.WaitForCarriage, Wait(0f) + 60f);
                break;

            case Stage.WaitForCarriage:
                if (!_line.IsAt(_ride.From) || _line.Transport.TimeLeft < DoorSeconds * 1000f)
                    break;

                // It never stands on exactly the same spot
                var door = BotTransferRules.CarriageDoor(_line.Transport.Transform.World.Position, (float)_line.Transport.Angle);
                if (WalkTo(character, door, 0.7f))
                    TakeSeat(character);
                break;

            case Stage.TakeSeat:
                if (character.Bonding != null)
                {
                    bot.Social.Chatter.React(character, BotChatEvent.RideBoarded, null, Config.TravelRideChatPercent);
                    CountAboard();
                    Enter(Stage.Seated, _line.Schedule.RoundSeconds * 1.5f + 60f);
                }
                else if (_now + s_seatTime / 2 > _limit)
                {
                    TakeSeat(character);
                }

                break;

            case Stage.Seated:
                Sit(character);
                break;
        }
    }

    #region Carriage

    private void TakeSeat(Character character)
    {
        foreach (var bench in _line.Transport.Bounded?.AttachedDoodads ?? [])
        {
            if (!_triedSeats.Add(bench.ObjId) || BotChair.SeatOf(bench) is not { } seat)
                continue;

            bot.Brain.Pet.Dismiss(character);
            Enter(Stage.TakeSeat, (float)s_seatTime.TotalSeconds);
            if (BotGatherer.UseDoodad(character, bench, seat.SkillId) == SkillResult.Success)
                return;
        }

        Interlocked.Increment(ref s_full);
        Finish(false);
    }

    private void Sit(Character character)
    {
        if (character.Bonding == null)
        {
            Finish(false);
            return;
        }

        var there = _line.IsAt(_ride.To);
        var stands = _line.Transport.TimeLeft > 0;
        if (there || (_missed && stands) || (character.IsInBattle && character.Hpp < LeaveSeatHealth))
        {
            LeaveSeat(character);
            Finish(there && !_missed);
        }
    }

    private void LeaveSeat(Character character)
    {
        if (_stage is Stage.TakeSeat or Stage.Seated)
            BotChair.Leave(bot, character);
    }

    #endregion

    #region Airship

    /// <summary>
    /// How long the bot has to wait at the stop until the transport leaves, in seconds
    /// </summary>
    /// <param name="ready">When the bot gets there, in seconds from now</param>
    private float Wait(float ready)
    {
        return _line.Schedule.SecondsToDeparture(_line.Moment, _ride.From, ready) - ready;
    }

    private void WaitForShip(Character character)
    {
        var wait = Wait(0f);
        if (_alone || wait > Config.TravelRideMaxWaitSeconds)
        {
            GoDown(false);
            return;
        }

        bot.Social.Chatter.React(character, BotChatEvent.RideWait, null, Config.TravelRideChatPercent);
        Enter(Stage.WaitForShip, wait + 60f);
    }

    /// <summary>
    /// Has the bot look over the railing during the flight
    /// </summary>
    private void LookOut()
    {
        lock (_lock)
        {
            _facing = (_dock.Side > 0 ? 0f : MathF.PI) + Random.Shared.NextSingle() - 0.5f;
            _shown = false;
        }
    }

    /// <summary>
    /// Gets off where the bot wanted to go, and after a missed stop wherever there is a dock
    /// </summary>
    private void LeaveShip(Character character)
    {
        if (_line.Transport.TimeLeft < GangwaySeconds * 1000f)
            return;

        for (var stop = 0; stop < _line.Schedule.Stops.Count; stop++)
        {
            if (!_line.IsAt(stop))
                continue;

            var search = _line.FindDock(character.ParentWorld, stop);
            if (!search.IsCompleted)
                return;

            if (stop == _ride.To && search.Result == null)
                _missed = true;
            if (search.Result == null || (stop != _ride.To && !_missed))
                return;

            _missed |= stop != _ride.To;
            _dock = search.Result;
            var way = BotTransferRules.Gangway(_dock.Side, _place);
            way.Reverse();
            Walk(way.Skip(1));
            WalkOff([_dock.Platform]);
            Enter(Stage.GetOff, 60);
            return;
        }
    }

    /// <summary>
    /// Brings the bot from the platform back to the ground
    /// </summary>
    /// <param name="arrived">False when it has not been on the ship at all</param>
    private void GoDown(bool arrived)
    {
        _missed |= !arrived;
        if (_dock.Lift == null)
        {
            Descend();
            return;
        }

        _down = _dock.FromLift.Reverse().ToList();
        Enter(Stage.ToLift, WalkSeconds(_down));
    }

    private void Descend()
    {
        _down = _dock.Up.Reverse().ToList();
        Enter(Stage.Descend, WalkSeconds(_down));
    }

    private bool LiftIsAt(float height, float secondsLeft)
    {
        return MathF.Abs(_dock.Lift.Transform.World.Position.Z - height) < 0.3f && _dock.Lift.TimeLeft > secondsLeft * 1000f;
    }

    private void StepOnLift(Character character)
    {
        StepOn(character, new GameObjectFloor(_dock.Lift));

        // Not everybody on the same spot
        Walk([new JVector(Random.Shared.NextSingle() * 2f - 1f, Random.Shared.NextSingle() * 2f - 1f, 0f)]);
    }

    #endregion

    #region Walking

    /// <summary>
    /// The time a bot has for a way, in seconds. One nobody watches takes a moment for every point of it.
    /// </summary>
    private static float WalkSeconds(IReadOnlyList<JVector> way)
    {
        return BotTransferRules.WayLength(way) / MathF.Max(1f, Config.RunSpeed) * 2f + way.Count * 2f + 30f;
    }

    /// <summary>
    /// Walks to a place on the ground
    /// </summary>
    /// <returns>True once the bot is there</returns>
    private bool WalkTo(Character character, JVector goal, float range)
    {
        var distance = BotTravelRules.Distance(character.Transform.World.Position, goal);
        if (distance <= range)
        {
            bot.Mover.Stop();
            return true;
        }

        if (bot.Mover.IsIdle || MathF.Abs(bot.Mover.RemainingDistance(character) - distance) > 2f)
            bot.Mover.Goto(goal);
        return false;
    }

    /// <summary>
    /// Walks along a way through a tower
    /// </summary>
    private Walked WalkAlong(Character character, IReadOnlyList<JVector> way)
    {
        var position = character.Transform.World.Position;
        if (BotTravelRules.Distance(position, way[^1]) <= 1f && MathF.Abs(position.Z - way[^1].Z) < 3f)
        {
            bot.Mover.Stop();
            return Walked.Through;
        }

        if (ReferenceEquals(_walking, way) && bot.Mover.IsOnGivenWay && !bot.Mover.IsIdle)
            return Walked.Partly;

        var next = BotTransferRules.NextOnWay(way, position, out var off);
        if (off > WayRange)
            return Walked.Lost;

        _walking = way;
        bot.Mover.GotoAlong(way.Skip(next).ToList());
        return Walked.Partly;
    }

    /// <summary>
    /// The same for a bot that cannot start again from the ground when it got off the way
    /// </summary>
    /// <returns>True once the bot is at the end of the way</returns>
    private bool WalkThrough(Character character, IReadOnlyList<JVector> way)
    {
        var walked = WalkAlong(character, way);
        if (walked == Walked.Lost)
            Rescue(character);
        return walked == Walked.Through;
    }

    /// <summary>
    /// Has the bot walk over the deck or the lift it stands on
    /// </summary>
    /// <param name="way">Places in the measures of what it stands on</param>
    private void Walk(IEnumerable<JVector> way)
    {
        lock (_lock)
        {
            foreach (var place in way)
                _steps.Enqueue(place);
        }
    }

    /// <summary>
    /// Has the bot walk from the deck or the lift to places beside it
    /// </summary>
    /// <param name="way">Places in the world</param>
    private void WalkOff(IEnumerable<JVector> way)
    {
        if (_floor is not { } floor)
            return;

        var (origin, yaw) = floor.Frame;
        Walk(way.Select(place => BotTransferRules.ToLocal(origin, yaw, place)).ToList());
    }

    private bool HasSteps
    {
        get
        {
            lock (_lock)
                return _steps.Count > 0;
        }
    }

    private void StepOn(Character character, GameObjectFloor floor)
    {
        bot.Mover.Stop();
        var (origin, yaw) = floor.Frame;
        lock (_lock)
        {
            _steps.Clear();
            _place = BotTransferRules.ToLocal(origin, yaw, character.Transform.World.Position);
            _facing = 0f;
            _shownAt = character.Transform.World.Position;
            _shown = false;
            _floor = floor;
        }
    }

    /// <summary>
    /// Puts the bot back on its own feet once it has walked all the way off
    /// </summary>
    private bool StepOff()
    {
        lock (_lock)
        {
            if (_steps.Count > 0)
                return false;

            _floor = null;
        }

        bot.Mover.ClearPath();
        return true;
    }

    /// <summary>
    /// The next position of a bot that stands on a deck or a lift, called on every movement tick
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="deltaSeconds">Time since the last call</param>
    /// <param name="move">What to send, null when nothing changed</param>
    /// <returns>False when the bot stands on its own feet</returns>
    public bool TryStep(Character character, float deltaSeconds, out UnitMoveType move)
    {
        move = null;
        lock (_lock)
        {
            if (_floor == null)
                return false;

            // Falling dead or being moved by the server ends a ride, the brain sees to the rest
            if (character.IsDead || character.DisabledSetPosition)
                return true;

            var position = character.Transform.World.Position;
            if ((position - _shownAt).Length() > LostRange)
            {
                _floor = null;
                _wasMoved = true;
                return true;
            }

            var speed = Config.RunSpeed * character.MoveSpeedMul;
            var left = speed * MathF.Min(deltaSeconds, 3f);
            var walks = _steps.Count > 0;
            while (left > 0f && _steps.TryPeek(out var next))
            {
                var gap = next - _place;
                var distance = gap.Length();
                if (gap.X * gap.X + gap.Y * gap.Y > 0.01f)
                    _facing = MathF.Atan2(gap.Y, gap.X);
                if (distance <= left)
                {
                    _place = next;
                    _steps.Dequeue();
                }
                else
                {
                    _place += gap * (left / distance);
                }

                left -= distance;
            }

            var (origin, yaw) = _floor.Frame;
            var place = BotTransferRules.ToWorld(origin, yaw, _place);
            if (_shown && !walks && (place - _shownAt).LengthSquared() < 0.0001f)
                return true;

            move = BotMover.CreateMoveType(character, place.X, place.Y, place.Z);
            var heading = _facing + yaw;
            move.RotationZ = MathUtil.ConvertDegreeToSByteDirection(BotSteering.HeadingToYawDeg(heading * 180f / MathF.PI));
            if (walks)
            {
                var velocity = MathF.Min(speed * 1000f, short.MaxValue);
                move.VelX = (short)(MathF.Cos(heading) * velocity);
                move.VelY = (short)(MathF.Sin(heading) * velocity);
                move.DeltaMovement[1] = 127;
                move.Flags = MoveTypeFlags.Moving;
            }
            else
            {
                move.Flags = MoveTypeFlags.Stopping;
            }

            _shownAt = place;
            _shown = !walks;
            return true;
        }
    }

    #endregion

    #region When things go wrong

    private void TimeIsUp(Character character)
    {
        switch (_stage)
        {
            // Still on the ground
            case Stage.FindDock:
            case Stage.ToTower:
            case Stage.ToDoor:
            case Stage.WaitForCarriage:
            case Stage.TakeSeat:
                bot.Mover.Stop();
                Finish(false);
                break;

            case Stage.Seated:
                LeaveSeat(character);
                Finish(false);
                break;

            case Stage.WaitForLift:
                _missed = true;
                Descend();
                break;

            case Stage.WaitForShip:
                GoDown(false);
                break;

            default:
                Rescue(character);
                break;
        }
    }

    /// <summary>
    /// The last way out: puts a bot that is stuck on a tower or a ship on the ground in front of the tower
    /// </summary>
    private void Rescue(Character character)
    {
        var ground = _dock?.Ground;
        LeaveSeat(character);
        Finish(false);
        if (ground is not { } place)
            return;

        // The teleport makes the bot let go of everything, what comes after it is the end of the ride all the same
        var alone = _alone;
        if (Interlocked.Increment(ref s_rescued) <= 10)
            Logger.Warn($"Bot {bot.Name} got lost on the way to or from airship {_line?.Id} and was put back on the ground at {place.X:0}, {place.Y:0}");
        BotManager.Instance.Teleport(bot, place.X, place.Y, place.Z);
        _missed = true;
        _alone = alone;
        _stage = Stage.Over;
    }

    private void CountAboard()
    {
        Interlocked.Increment(ref s_aboard);
        _counted = true;
        if (_line.IsAirship)
            Interlocked.Increment(ref s_byAirship);
        else
            Interlocked.Increment(ref s_byCarriage);
    }

    /// <summary>
    /// Logs a failure, at most one a minute for all bots together
    /// </summary>
    private void Report(Exception e)
    {
        var now = DateTime.UtcNow.Ticks;
        var next = Interlocked.Read(ref s_nextErrorLog);
        if (now < next || Interlocked.CompareExchange(ref s_nextErrorLog, now + TimeSpan.TicksPerMinute, next) != next)
            return;

        Logger.Warn(e, $"Bot {bot.Name} had trouble with its ride");
    }

    #endregion

    /// <summary>
    /// Something that moves and is stood on: the deck of an airship or a lift
    /// </summary>
    private sealed class GameObjectFloor(Unit unit)
    {
        /// <summary>Where it is and how far it is turned, a lift never turns</summary>
        public (JVector Origin, float Yaw) Frame => (unit.Transform.World.Position,
            unit is Transfer transfer ? BotTransferRules.YawOf((float)transfer.Angle) : 0f);
    }
}
