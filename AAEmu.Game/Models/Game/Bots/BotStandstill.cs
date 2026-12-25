using AAEmu.Game.Models.Game.Char;
using Jitter2.LinearMath;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Notices a bot that gets nowhere. Whatever holds it, a bot that achieves nothing and does not leave its
/// surroundings for a long time starts over, and the log says what it was doing.
/// </summary>
public class BotStandstill(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>A bot that wanders inside this radius has not left the place, in meters</summary>
    public const float Surroundings = 80f;

    private const float BadPlaceRadius = 300f;

    private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(10);
    private static int s_startedOver;
    private static int s_movedAway;

    private JVector _place;
    private long _achieved;
    private DateTime _since;
    private DateTime _nextCheck;

    /// <summary>Where the bot got nowhere since it last achieved something</summary>
    private readonly List<JVector> _badPlaces = [];

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_startedOver} bots got nowhere and started over, {s_movedAway} of them were moved to another place";

    /// <summary>
    /// Whether something changed since the last look, which starts the wait again
    /// </summary>
    public static bool GotSomewhere(JVector from, JVector to, long achievedBefore, long achievedNow)
    {
        var x = to.X - from.X;
        var y = to.Y - from.Y;
        return achievedBefore != achievedNow || x * x + y * y > Surroundings * Surroundings;
    }

    public void Reset()
    {
        _since = default;
        _badPlaces.Clear();
    }

    /// <summary>
    /// Whether a place is so close to one where the bot got nowhere that going there would not help
    /// </summary>
    public bool IsBadPlace(JVector place)
    {
        return _badPlaces.Exists(bad => MathF.Abs(bad.X - place.X) < BadPlaceRadius && MathF.Abs(bad.Y - place.Y) < BadPlaceRadius);
    }

    /// <summary>
    /// Looks after the bot
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="achieved">Any number that changes when the bot gets something done</param>
    /// <param name="mayWait">True while the bot has a good reason to stay where it is</param>
    /// <param name="now">Time of the tick</param>
    /// <returns>0 while all is well, otherwise how often in a row the bot got nowhere</returns>
    public int Update(Character character, long achieved, bool mayWait, DateTime now)
    {
        if (now < _nextCheck)
            return 0;
        _nextCheck = now + s_checkInterval;

        var position = character.Transform.World.Position;
        var gotSomewhere = GotSomewhere(_place, position, _achieved, achieved);
        if (_since == default || mayWait || gotSomewhere)
        {
            if (_since != default && _achieved != achieved)
                _badPlaces.Clear();
            _place = position;
            _achieved = achieved;
            _since = now;
            return 0;
        }

        if (Config.StandstillMinutes <= 0 || now - _since < TimeSpan.FromMinutes(Config.StandstillMinutes))
            return 0;

        _since = now;
        _badPlaces.Add(position);
        Interlocked.Increment(ref s_startedOver);
        Logger.Warn($"Bot {bot.Name} got nowhere for {Config.StandstillMinutes} minutes at {position.X:0}, {position.Y:0}, {position.Z:0} while {bot.Brain.Activity}, it starts over");
        return _badPlaces.Count;
    }

    public static void CountMovedAway() => Interlocked.Increment(ref s_movedAway);
}
