using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Has a group of bots kill a world boss. The leader waits until everybody is there and well, walks up to the boss and
/// attacks it. A group that lost comes back for a second try.
/// </summary>
public sealed class BotBossHunt(Bot bot, BotBoss boss, int partySize) : BotOutingTask(bot, partySize)
{
    private enum Phase
    {
        /// <summary>The others join the group</summary>
        Joining,

        /// <summary>On the way to the boss, or fighting it</summary>
        Hunting,

        /// <summary>The boss is dead</summary>
        Looting
    }

    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The leader sees the boss from this far, in meters</summary>
    private const float SightRange = 70f;

    /// <summary>The leader starts the fight from this far, in meters</summary>
    private const float PullRange = 28f;

    /// <summary>The leader stands where the boss should be, in meters</summary>
    private const float ThereRange = 15f;

    private static readonly TimeSpan s_lookInterval = TimeSpan.FromSeconds(1);

    /// <summary>A boss appears a moment after somebody has come near</summary>
    private static readonly TimeSpan s_lookAround = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan s_lootTime = TimeSpan.FromSeconds(12);

    private static int s_hunts;
    private static int s_killed;
    private static int s_absent;
    private static int s_lost;

    private Phase _phase;
    private DateTime _phaseAt;
    private DateTime _nextLook;
    private DateTime _thereAt;
    private Npc _npc;
    private bool _isReady;
    private bool _isAbsent;
    private int _deaths;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_hunts} boss hunts, {s_killed} bosses killed, {s_lost} times lost, {s_absent} times the boss was not there";

    public override string Status => _phase switch
    {
        Phase.Joining => $"getting ready for {boss.Name}",
        Phase.Hunting => $"leading a group against {boss.Name}",
        _ => $"looting {boss.Name}"
    };

    public override BotChatEvent LastWords => IsSuccess ? BotChatEvent.BossDown : _isAbsent ? BotChatEvent.BossAbsent : BotChatEvent.OutingFailed;

    public override bool Update(Character character, DateTime now)
    {
        if (_phaseAt == default)
            _phaseAt = now;

        switch (_phase)
        {
            case Phase.Joining:
                if (now - _phaseAt < TimeSpan.FromSeconds(6) || !IsPartyReady(character, now, _phaseAt + s_waitLimit))
                    return true;
                Interlocked.Increment(ref s_hunts);
                Go(Phase.Hunting, now);
                return true;

            case Phase.Hunting:
                if (_npc is { IsDead: true })
                {
                    Result = "won";
                    IsSuccess = true;
                    boss.AbsentUntil = now + boss.Respawn;
                    Interlocked.Increment(ref s_killed);
                    Logger.Info($"Bot {bot.Name} and {bot.Party.Members(character).Count} others killed {boss.Name}, {_deaths} deaths of the leader");
                    StopTravel();
                    Go(Phase.Looting, now);
                    return true;
                }

                if (Result == null && _deaths >= Math.Max(1, Config.BossMaxDeaths))
                    Result = "lost";
                if (Result == null)
                    Hunt(character, now);
                if (Result == null)
                    return true;

                if (!_isAbsent)
                    Interlocked.Increment(ref s_lost);
                StopTravel();
                return false;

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
        if (_phase != Phase.Hunting || !_isReady || Result != null)
            return null;

        foreach (var npc in nearby)
        {
            if (npc.TemplateId == boss.NpcId && character.GetDistanceTo(npc) <= PullRange)
                return _npc = npc;
        }

        return null;
    }

    private void Go(Phase phase, DateTime now)
    {
        _phase = phase;
        _phaseAt = now;
    }

    private void Hunt(Character character, DateTime now)
    {
        if (IsComingBack(character, boss, now))
            return;

        var place = character.Transform.World.Position;
        _isReady = IsPartyReady(character, now, default);
        if (!_isReady)
        {
            bot.Mover.Stop();
            return;
        }

        if (now >= _nextLook)
        {
            _nextLook = now + s_lookInterval;
            _npc = WorldManager.GetAround<Npc>(character, SightRange).Find(npc => npc.TemplateId == boss.NpcId && !npc.IsDead) ?? _npc;
        }

        if (_npc is { IsDead: false } target && target.ObjId != 0)
        {
            _thereAt = default;
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(target.Transform.World.Position);
            return;
        }

        if (BotDungeonRules.Flat(place, boss.Place) > ThereRange)
        {
            if (bot.Mover.IsIdle)
                bot.Mover.Goto(boss.Place);
            return;
        }

        if (_thereAt == default)
            _thereAt = now;
        if (now - _thereAt < s_lookAround)
            return;

        // Nobody knows when it was killed, so half of the time it stays away is a fair guess
        _isAbsent = true;
        Result = "found no boss";
        boss.AbsentUntil = now + boss.Respawn / 2;
        Interlocked.Increment(ref s_absent);
    }
}
