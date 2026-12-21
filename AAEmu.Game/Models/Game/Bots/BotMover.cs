using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Models;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.Units.Movements;
using AAEmu.Game.Models.StaticValues;
using AAEmu.Game.Utils;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

public enum BotMoveMode
{
    None,
    Goto,
    Follow
}

/// <summary>
/// Walks a bot. Movement is decided by the client in this game, so the mover plays the client:
/// it works out the next position each tick and sends it through the normal movement packet handler.
/// </summary>
public class BotMover(Bot bot)
{
    /// <summary>How close to a goto point counts as arrived, in meters</summary>
    private const float GotoStopRange = 0.3f;

    /// <summary>A following bot starts walking again once its target is this much beyond the follow distance</summary>
    private const float FollowRestartMargin = 1.5f;

    /// <summary>A chasing bot starts running again once its target is this much beyond the chase range</summary>
    private const float ChaseRestartMargin = 0.5f;

    /// <summary>A standing bot turns to its chase target once it is off by more than this, in 1/128ths of a turn</summary>
    private const int FaceTolerance = 6;

    /// <summary>Longest time one tick may cover, so a server hitch does not turn into a jump</summary>
    private const float MaxTickSeconds = 0.5f;

    private readonly object _lock = new();
    private JVector _destination;
    private Character _followTarget;
    private Unit _chaseTarget;
    private float _chaseRange;
    private bool _moving;

    public BotMoveMode Mode { get; private set; }

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// Walk to a world position and stop there
    /// </summary>
    public void Goto(JVector destination)
    {
        lock (_lock)
        {
            _destination = destination;
            _followTarget = null;
            Mode = BotMoveMode.Goto;
        }
    }

    /// <summary>
    /// Keep walking after a character until told otherwise
    /// </summary>
    public void Follow(Character target)
    {
        lock (_lock)
        {
            _followTarget = target;
            Mode = BotMoveMode.Follow;
        }
    }

    /// <summary>
    /// Stand still. The stop is shown to nearby players on the next tick.
    /// </summary>
    public void Stop()
    {
        lock (_lock)
        {
            _followTarget = null;
            Mode = BotMoveMode.None;
        }
    }

    /// <summary>
    /// Run to a unit and stay within a range of it, for combat.
    /// Takes priority over goto and follow until <see cref="StopChase"/>.
    /// </summary>
    /// <param name="target">Unit to stay close to</param>
    /// <param name="range">Distance between the two centers to stop at, in meters</param>
    public void Chase(Unit target, float range)
    {
        lock (_lock)
        {
            _chaseTarget = target;
            _chaseRange = range;
        }
    }

    /// <summary>
    /// Ends a chase, the bot goes back to its goto or follow order
    /// </summary>
    public void StopChase()
    {
        lock (_lock)
        {
            _chaseTarget = null;
        }
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world.
    /// Takes no lock: it is called while the manager holds its own lock, and a tick that is mid-move may need that one.
    /// </summary>
    public void Reset()
    {
        _followTarget = null;
        _chaseTarget = null;
        Mode = BotMoveMode.None;
        _moving = false;
    }

    /// <summary>
    /// Advances the bot by one tick
    /// </summary>
    /// <param name="deltaSeconds">Time since the previous tick</param>
    public void Update(float deltaSeconds)
    {
        lock (_lock)
        {
            var character = bot.Character;
            if (character == null)
                return;

            var chase = _chaseTarget;
            if (chase != null && chase.Transform.InstanceId != character.Transform.InstanceId)
                chase = _chaseTarget = null;

            if ((chase == null && Mode == BotMoveMode.None) || !CanMove(character))
            {
                Halt(character);
                return;
            }

            var position = character.Transform.World.Position;
            var stopRange = GotoStopRange;

            if (chase != null)
            {
                _destination = chase.Transform.World.Position;
                stopRange = _chaseRange;
                if (!_moving && MathUtil.CalculateDistance(position, _destination) <= stopRange + ChaseRestartMargin)
                {
                    Face(character, _destination);
                    return;
                }
            }
            else if (Mode == BotMoveMode.Follow)
            {
                var target = _followTarget;
                if (target?.Connection == null || target.ObjId == 0 || target.Transform.InstanceId != character.Transform.InstanceId)
                {
                    // Target logged out or went into another world instance
                    _followTarget = null;
                    Mode = BotMoveMode.None;
                    Halt(character);
                    return;
                }

                _destination = target.Transform.World.Position;
                var targetDistance = MathUtil.CalculateDistance(position, _destination);
                if (targetDistance > Config.FollowTeleportDistance)
                {
                    // Too far to catch up on foot, the target most likely teleported
                    _moving = false;
                    BotManager.Instance.Summon(bot, target, out _);
                    return;
                }

                stopRange = Config.FollowDistance;
                if (!_moving && targetDistance <= stopRange + FollowRestartMargin)
                    return;
            }

            var distance = MathUtil.CalculateDistance(position, _destination);
            var speed = Config.RunSpeed * character.MoveSpeedMul;
            var step = BotSteering.Step(position, _destination, speed * MathF.Min(deltaSeconds, MaxTickSeconds), stopRange);

            if (step.Travelled > 0f)
            {
                var floor = WorldManager.Instance.GetHeight(character.Transform.ZoneId, step.X, step.Y, position.Z);
                var z = BotSteering.ResolveHeight(position.Z, _destination.Z, floor, step.Travelled, distance);
                SendMove(character, step.X, step.Y, z, step.HeadingDeg, speed);
                _moving = true;
            }

            if (!step.Arrived)
                return;

            if (chase == null && Mode == BotMoveMode.Goto)
                Mode = BotMoveMode.None;
            Halt(character);
            if (chase != null)
                Face(character, _destination);
        }
    }

    /// <summary>
    /// Mirrors the conditions that stop an NPC from walking, see Npc.MoveTowards
    /// </summary>
    private static bool CanMove(Character character)
    {
        if (character.IsDead || character.IsRiding || character.DisabledSetPosition)
            return false;

        // Walking would interrupt a cast for a real player, so the bot waits for it
        if (character.SkillTask != null)
            return false;

        // Standing on a ship, an elevator or a mount: positions are relative there, left for a later phase
        if (character.Transform.Parent != null)
            return false;

        if (character.DisplacedUntil.HasValue && character.DisplacedUntil.Value > DateTime.UtcNow)
            return false;

        if (character.Buffs.HasEffectsMatchingCondition(e =>
                e.Template.Stun
                || e.Template.Sleep
                || e.Template.Root
                || e.Template.Knockdown
                || e.Template.Fastened))
            return false;

        // Roots and snares, but not plain slows. Same test as Npc.MoveTowards.
        return !character.Buffs.CheckBuffsExcludingTags(
                   SkillManager.Instance.GetBuffsByTagId((uint)SkillConstants.Shackle),
                   [(uint)SkillConstants.DecreaseMoveSpeed])
               && !character.Buffs.CheckBuffs(SkillManager.Instance.GetBuffsByTagId((uint)SkillConstants.Snare));
    }

    /// <summary>
    /// Tells nearby players the bot stopped, once
    /// </summary>
    private void Halt(Character character)
    {
        if (!_moving)
            return;

        _moving = false;
        if (character.DisabledSetPosition || character.Transform.Parent != null)
            return;

        var position = character.Transform.World.Position;
        var moveType = CreateMoveType(character, position.X, position.Y, position.Z);
        moveType.RotationZ = character.Transform.Local.ToRollPitchYawSBytesMovement().Item3;
        moveType.Flags = MoveTypeFlags.Stopping | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);
        Send(character, moveType);
    }

    /// <summary>
    /// Turns a standing bot towards a point, when it is not already looking that way
    /// </summary>
    private void Face(Character character, JVector point)
    {
        if (character.DisabledSetPosition || character.Transform.Parent != null)
            return;

        var position = character.Transform.World.Position;
        if (MathUtil.CalculateDistance(position, point) < 0.05f)
            return;

        var heading = (float)MathUtil.CalculateAngleFrom(position, point);
        var wanted = MathUtil.ConvertDegreeToSByteDirection(BotSteering.HeadingToYawDeg(heading));
        var current = character.Transform.Local.ToRollPitchYawSBytesMovement().Item3;
        if (BotSteering.DirectionDifference(wanted, current) <= FaceTolerance)
            return;

        var moveType = CreateMoveType(character, position.X, position.Y, position.Z);
        moveType.RotationZ = wanted;
        moveType.Flags = MoveTypeFlags.Stopping | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);
        Send(character, moveType);
    }

    private void SendMove(Character character, float x, float y, float z, float headingDeg, float speed)
    {
        var headingRad = headingDeg * MathF.PI / 180f;
        var moveType = CreateMoveType(character, x, y, z);

        // Velocity is in millimeters per second, which matches the 4000 the NPCs send for their run
        var velocity = MathF.Min(speed * 1000f, short.MaxValue);
        moveType.VelX = (short)(MathF.Cos(headingRad) * velocity);
        moveType.VelY = (short)(MathF.Sin(headingRad) * velocity);
        moveType.RotationZ = MathUtil.ConvertDegreeToSByteDirection(BotSteering.HeadingToYawDeg(headingDeg));
        moveType.DeltaMovement[1] = 127; // full forward input
        moveType.Flags = MoveTypeFlags.Moving | (character.IsInBattle ? MoveTypeFlags.InCombat : 0);
        Send(character, moveType);
    }

    private static UnitMoveType CreateMoveType(Character character, float x, float y, float z)
    {
        var moveType = (UnitMoveType)MoveType.GetType(MoveTypeEnum.Unit);
        moveType.X = x;
        moveType.Y = y;
        moveType.Z = z;
        moveType.DeltaMovement = new sbyte[3];
        moveType.ActorFlags = (byte)MoveTypeActorFlags.StandingOnSolid;
        moveType.Stance = character.IsInBattle ? GameStanceType.Combat : GameStanceType.Relaxed;
        moveType.Alertness = character.IsInBattle ? MoveTypeAlertness.Combat : MoveTypeAlertness.Idle;
        moveType.Time = (uint)(DateTime.UtcNow - DateTime.UtcNow.Date).TotalMilliseconds;
        return moveType;
    }

    private void Send(Character character, UnitMoveType moveType)
    {
        // Same body a client writes: who moves, which movement layout, then the movement itself
        bot.Send<CSMoveUnitPacket>(stream =>
        {
            stream.WriteBc(character.ObjId);
            stream.Write((byte)MoveTypeEnum.Unit);
            stream.Write(moveType);
        });
    }
}
