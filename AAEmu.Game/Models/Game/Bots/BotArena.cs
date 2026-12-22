using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.InstantGame.Static;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>Where a bot is on its way through an arena match</summary>
public enum BotArenaState
{
    /// <summary>Not taking part</summary>
    None,

    /// <summary>Waiting in the queue</summary>
    Queued,

    /// <summary>Asked to come in, about to answer</summary>
    Invited,

    /// <summary>Inside the arena</summary>
    InGame
}

/// <summary>
/// The decisions about the arena that need no game state, so they can be tested on their own
/// </summary>
public static class BotArenaRules
{
    /// <summary>
    /// How many more bots should join a queue so that the players waiting in it get a match
    /// </summary>
    /// <param name="playersQueued">Real players waiting</param>
    /// <param name="botsQueued">Bots already waiting</param>
    /// <param name="corpsSize">Size of one side</param>
    /// <param name="maxBots">Most bots in one queue</param>
    /// <param name="botsAlone">Bots also fill a match with no player waiting</param>
    public static int BotsNeeded(int playersQueued, int botsQueued, int corpsSize, int maxBots, bool botsAlone)
    {
        if (corpsSize <= 0 || (playersQueued <= 0 && !botsAlone))
            return 0;

        var missing = corpsSize * 2 - playersQueued - botsQueued;
        return Math.Clamp(Math.Min(missing, maxBots - botsQueued), 0, Math.Max(0, maxBots));
    }

    /// <summary>A bot fits a match when no level is asked for or it is close enough to the level of who waits</summary>
    public static bool FitsLevel(int botLevel, int minLevel, int playerLevel, int levelGap)
    {
        if (botLevel < minLevel)
            return false;

        return playerLevel <= 0 || levelGap <= 0 || Math.Abs(botLevel - playerLevel) <= levelGap;
    }

    /// <summary>A bot stops waiting or leaves a match once it has taken longer than it should</summary>
    public static bool TookTooLong(TimeSpan elapsed, int maxMinutes)
    {
        return maxMinutes > 0 && elapsed > TimeSpan.FromMinutes(maxMinutes);
    }
}

/// <summary>
/// Takes a bot through an arena match with the packets a client sends for it. The bot applies, accepts the
/// invitation, loads into the arena, fights whoever it may attack there and loads back out when the match is over.
/// </summary>
public class BotArena(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How far around itself a bot looks for an opponent in the arena, in meters</summary>
    private const float EnemyRadius = 300f;

    private static int s_applied;
    private static int s_joined;
    private static int s_finished;
    private static int s_gaveUpQueue;
    private static int s_leftEarly;
    private static int s_stranded;

    private DateTime _since;
    private DateTime _answerAt;
    private bool _grindBefore;
    private bool _strandedLogged;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{(Config.Arena ? "on" : "off")}, {s_applied} times queued, {s_joined} matches joined, {s_finished} finished, " +
        $"{s_gaveUpQueue} times gave up waiting, {s_leftEarly} matches left for taking too long, {s_stranded} bots left behind in an arena";

    public BotArenaState State { get; private set; }

    /// <summary>True when the bot is neither waiting for a match nor in one</summary>
    public bool IsFree => State == BotArenaState.None;

    /// <summary>True while the bot is inside the arena</summary>
    public bool InGame => State == BotArenaState.InGame;

    /// <summary>
    /// Puts the bot in the queue for a battlefield
    /// </summary>
    public void Apply(uint battlefieldId, DateTime now)
    {
        if (State != BotArenaState.None)
            return;

        // Field order of CSApplyToInstantGamePacket
        bot.Send<CSApplyToInstantGamePacket>(stream =>
        {
            stream.Write(battlefieldId);
            stream.Write((byte)InstantCorps.Any);
        });
        State = BotArenaState.Queued;
        _since = now;
        Interlocked.Increment(ref s_applied);
    }

    /// <summary>
    /// The server asked the bot into a match. It answers a few seconds later, the way a player needs a moment to click.
    /// </summary>
    public void Invited(DateTime now)
    {
        if (State == BotArenaState.InGame)
            return;

        State = BotArenaState.Invited;
        _since = now;
        _answerAt = now + TimeSpan.FromSeconds(2 + Random.Shared.NextDouble() * 3);
    }

    /// <summary>
    /// Advances the bot's way through a match by one tick
    /// </summary>
    /// <returns>True while the bot is inside the arena</returns>
    public bool Update(Character character, DateTime now)
    {
        try
        {
            switch (State)
            {
                case BotArenaState.Queued:
                    if (BotArenaRules.TookTooLong(now - _since, Config.ArenaQueueMinutes))
                    {
                        bot.Send<CSCancelInstantGamePacket>();
                        State = BotArenaState.None;
                        Interlocked.Increment(ref s_gaveUpQueue);
                    }

                    break;
                case BotArenaState.Invited:
                    Answer(character, now);
                    break;
                case BotArenaState.InGame:
                    Play(character, now);
                    break;
            }
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} had trouble with the arena");
            State = BotArenaState.None;
        }

        return State == BotArenaState.InGame;
    }

    private void Answer(Character character, DateTime now)
    {
        if (now < _answerAt)
            return;

        if (character.CurrentInstantGame == null)
        {
            // The match was filled without it or called off
            State = BotArenaState.None;
            return;
        }

        if (!InstantGameManager.Instance.PlayerCanEnter(character))
        {
            // In a fight or dead right now. After half a minute of that the place goes to someone else.
            if (now - _since < TimeSpan.FromSeconds(30))
            {
                _answerAt = now + TimeSpan.FromSeconds(5);
                return;
            }

            bot.Send<CSCancelInstantGamePacket>();
            State = BotArenaState.None;
            Interlocked.Increment(ref s_gaveUpQueue);
            return;
        }

        _grindBefore = bot.Brain.Grind;
        bot.Mover.Stop();
        // Field order of CSJoinInstantGamePacket
        bot.Send<CSJoinInstantGamePacket>(stream =>
        {
            stream.Write(true);
            stream.Write(1UL);
        });

        if (character.Transform.InstanceId == WorldManager.DefaultInstanceId)
        {
            State = BotArenaState.None;
            return;
        }

        // A client answers the order to load the arena with these two packets once it is done loading
        FinishLoading(character);
        bot.Send<CSEnteredInstantGameWorldPacket>(stream => stream.Write(1UL));
        State = BotArenaState.InGame;
        _since = now;
        _strandedLogged = false;
        Interlocked.Increment(ref s_joined);
        Logger.Info($"Bot {bot.Name} entered an arena match");
    }

    private void Play(Character character, DateTime now)
    {
        if (character.Transform.InstanceId == WorldManager.DefaultInstanceId)
        {
            // The match is over and the server put the bot back where it came from
            FinishLoading(character);
            State = BotArenaState.None;
            bot.Brain.Grind = _grindBefore;
            Interlocked.Increment(ref s_finished);
            Logger.Info($"Bot {bot.Name} is back from the arena");
            return;
        }

        if (character.CurrentInstantGame == null)
        {
            // The match is gone and the bot is still inside, which the server only does when it has no place to send it back to
            if (!_strandedLogged)
            {
                _strandedLogged = true;
                Interlocked.Increment(ref s_stranded);
                Logger.Warn($"Bot {bot.Name} was left behind in an arena that is over, remove it with /bot remove");
            }

            return;
        }

        if (!BotArenaRules.TookTooLong(now - _since, Config.ArenaMaxMinutes))
            return;

        // A match that never started or never ended
        _since = now;
        Interlocked.Increment(ref s_leftEarly);
        bot.Send<CSLeaveInstantGamePacket>();
    }

    /// <summary>
    /// Does what a client does once it has loaded the world it was sent to, and makes the bot visible there
    /// </summary>
    private void FinishLoading(Character character)
    {
        bot.Mover.Stop();
        bot.Mover.ClearPath();
        bot.Send<CSInstanceLoadedPacket>();

        var position = character.Transform.World.Position;
        var rotation = character.Transform.World.Rotation;
        character.Hide();
        character.SetPosition(position.X, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z);
        character.Show();
    }

    /// <summary>
    /// The opponent a bot goes for in the arena, the nearest one it may attack
    /// </summary>
    public Character FindEnemy(Character character)
    {
        Character best = null;
        var bestDistance = float.MaxValue;
        foreach (var other in WorldManager.GetAround<Character>(character, EnemyRadius))
        {
            if (other == null || other.ObjId == 0 || other.ObjId == character.ObjId || other.IsDead || other.Hp <= 0)
                continue;
            if (other.Transform.InstanceId != character.Transform.InstanceId || !character.CanAttack(other))
                continue;

            var distance = character.GetDistanceTo(other);
            if (distance >= bestDistance)
                continue;

            best = other;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>
    /// Forgets everything, for when the bot leaves the world
    /// </summary>
    public void Reset()
    {
        State = BotArenaState.None;
        _since = default;
        _answerAt = default;
    }
}

/// <summary>
/// Sends bots into the arena queues so that a player who is waiting there gets a match
/// </summary>
public static class BotArenaQueue
{
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(20);
    private static DateTime s_nextPass;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// Called from the bot manager's upkeep loop
    /// </summary>
    public static void Upkeep(DateTime now)
    {
        if (!Config.Arena || now < s_nextPass)
            return;
        s_nextPass = now + s_interval;

        foreach (var kind in Enum.GetValues<InstantGameType>())
        {
            var battlefieldId = (uint)kind;
            var corpsSize = (int)(BattlefieldGameData.Instance.GetBattlefield(battlefieldId)?.RuleSet?.CorpsSize ?? 0);
            if (corpsSize <= 0)
                continue;

            var waiting = InstantGameManager.Instance.GetApplicants(battlefieldId);
            var players = waiting.Where(character => !BotManager.IsBot(character)).ToList();
            var needed = BotArenaRules.BotsNeeded(players.Count, waiting.Count - players.Count, corpsSize, Config.ArenaMaxBots, Config.ArenaBotsAlone);
            if (needed <= 0)
                continue;

            var playerLevel = players.Count > 0 ? players[0].Level : 0;
            var picked = BotManager.Instance.GetBots()
                .Where(bot => CanQueue(bot, playerLevel))
                .OrderBy(_ => Random.Shared.Next())
                .Take(needed);
            foreach (var bot in picked)
                bot.Arena.Apply(battlefieldId, now);
        }
    }

    /// <summary>
    /// A bot goes to the arena when it is on its own with nothing in hand and the server would let it in
    /// </summary>
    private static bool CanQueue(Bot bot, int playerLevel)
    {
        var character = bot.Character;
        if (character == null || bot.IsLeaving || !bot.Arena.IsFree || !bot.Brain.Grind)
            return false;
        if (bot.Social.Leader != null || bot.Brain.Target != null || character.IsInDuel)
            return false;
        if (!BotArenaRules.FitsLevel(character.Level, Config.ArenaMinLevel, playerLevel, Config.ArenaLevelGap))
            return false;

        return InstantGameManager.Instance.PlayerCanEnter(character);
    }
}
