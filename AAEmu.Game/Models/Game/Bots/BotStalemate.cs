using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game.AI.v2.AiCharacters;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Units;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Keeps a bot out of fights that never end. It gives up on an enemy it does not wear down and leaves it alone for a while.
/// </summary>
public class BotStalemate(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>How long a bot leaves an enemy alone it gave up on</summary>
    private static readonly TimeSpan s_avoidFor = TimeSpan.FromMinutes(10);

    /// <summary>Slopes and stairs stay below this difference in height, in meters</summary>
    private const float MaxHeight = 15f;

    private static int s_gaveUp;

    private readonly List<(Unit Enemy, DateTime Until)> _avoided = [];
    private Unit _enemy;
    private int _lowestHp;
    private DateTime _lastProgress;

    /// <summary>For /bot info</summary>
    public static string Diagnostics => $"{s_gaveUp} enemies given up because they did not get weaker";

    /// <summary>
    /// Whether an enemy stands so far above or below that no path of that length leads to it.
    /// Distances in the world ignore the height, an eagle over the head of a bot is zero meters away.
    /// </summary>
    /// <param name="distance">Distance on the map, in meters</param>
    /// <param name="height">Difference in height, in meters</param>
    public static bool IsOverhead(float distance, float height)
    {
        return MathF.Abs(height) > MathF.Max(MaxHeight, distance * 1.5f);
    }

    /// <summary>
    /// Whether an enemy is still there to be fought at all
    /// </summary>
    public static bool IsThere(Character character, Unit enemy)
    {
        return !enemy.IsDeleted && enemy.Region != null
               && !IsOverhead(character.GetDistanceTo(enemy), enemy.Transform.World.Position.Z - character.Transform.World.Position.Z);
    }

    /// <summary>
    /// Whether the bot leaves an enemy alone. Training dummies heal after every hit, only a player's order makes a bot fight one.
    /// </summary>
    public bool Avoids(Unit enemy, DateTime now)
    {
        if (IsOrdered(enemy))
            return false;
        if (enemy is Npc { Ai: DummyAiCharacter })
            return true;
        if (_avoided.Count == 0)
            return false;

        _avoided.RemoveAll(entry => entry.Until <= now);
        return _avoided.Exists(entry => ReferenceEquals(entry.Enemy, enemy));
    }

    /// <summary>
    /// Watches the enemy the bot fights
    /// </summary>
    /// <returns>True when the bot gives up on it</returns>
    public bool GivesUp(Unit enemy, DateTime now)
    {
        if (!ReferenceEquals(_enemy, enemy))
        {
            _enemy = enemy;
            _lowestHp = enemy.Hp;
            _lastProgress = now;
            return false;
        }

        // Only a new low counts, the health of an enemy that heals as fast as it is hurt changes all the time
        if (enemy.Hp < _lowestHp)
        {
            _lowestHp = enemy.Hp;
            _lastProgress = now;
            return false;
        }

        if (Config.GiveUpFightSeconds <= 0 || now - _lastProgress < TimeSpan.FromSeconds(Config.GiveUpFightSeconds) || IsOrdered(enemy))
            return false;

        _enemy = null;
        _avoided.Add((enemy, now + s_avoidFor));
        Interlocked.Increment(ref s_gaveUp);
        Logger.Debug($"Bot {bot.Name} gives up on {(enemy as Npc)?.TemplateId.ToString() ?? enemy.Name}, it does not get weaker");
        return true;
    }

    public void Reset()
    {
        _enemy = null;
        _avoided.Clear();
    }

    /// <summary>A player who leads the bot decides what is worth hitting</summary>
    private bool IsOrdered(Unit enemy)
    {
        return bot.Social.Leader is { } leader && !BotManager.IsBot(leader) && ReferenceEquals(leader.CurrentTarget, enemy);
    }
}
