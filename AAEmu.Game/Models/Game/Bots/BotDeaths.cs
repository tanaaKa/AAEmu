using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.NPChar;
using Jitter2.LinearMath;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What a bot does after it revived</summary>
public enum BotDeathVerdict
{
    /// <summary>Runs back to where it was, the way a player does after one death</summary>
    GoBack,

    /// <summary>It keeps dying at that place, so it stays around the revive point for a while</summary>
    LieLow,

    /// <summary>It keeps dying next to the revive point itself, so it goes to where its race starts and stays there for a while</summary>
    Relocate
}

/// <summary>
/// Keeps a bot from dying over and over at one place. Counts its deaths, sends mobs that strayed far from where they
/// belong back home when they kill it, and says after a revive whether the bot may run back to where it died.
/// </summary>
public class BotDeaths(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Mobs this close to a dead bot are looked at, in meters</summary>
    private const float KillerRadius = 30f;

    /// <summary>A bot that died this close to its revive point is not safe at the revive point either, in meters</summary>
    public const float UnsafeReviveDistance = 60f;

    private static int s_deaths;
    private static int s_loops;
    private static int s_relocated;
    private static int s_straysSentHome;
    private static int s_nearRevivePoint;

    private readonly List<DateTime> _deaths = [];
    private JVector _lastDeathAt;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_deaths} deaths, {s_nearRevivePoint} of them next to the revive point, {s_loops} bots kept dying at one place " +
        $"({s_relocated} moved to their starting place), {s_straysSentHome} stray mobs sent home";

    #region Rules

    /// <summary>How many of the deaths are at most <paramref name="windowMinutes"/> old</summary>
    public static int CountRecent(IReadOnlyList<DateTime> deaths, DateTime now, int windowMinutes)
    {
        var count = 0;
        foreach (var death in deaths)
        {
            if (now - death <= TimeSpan.FromMinutes(windowMinutes))
                count++;
        }

        return count;
    }

    /// <summary>What a revived bot does</summary>
    /// <param name="recentDeaths">Its deaths in the last while, the one it just revived from included</param>
    /// <param name="loopCount">That many deaths make a loop, 0 or less turns the check off</param>
    /// <param name="deathToRevivePoint">Meters between where it last died and where it revived</param>
    /// <param name="unsafeDistance">Dying closer than this to the revive point means the revive point is not safe</param>
    public static BotDeathVerdict Judge(int recentDeaths, int loopCount, float deathToRevivePoint, float unsafeDistance)
    {
        if (loopCount <= 0 || recentDeaths < loopCount)
            return BotDeathVerdict.GoBack;

        return deathToRevivePoint <= unsafeDistance ? BotDeathVerdict.Relocate : BotDeathVerdict.LieLow;
    }

    /// <summary>A mob this far from the place it stands at or walks around does not belong where it is</summary>
    /// <summary>
    /// Sends a mob that fights far from where it belongs back home
    /// </summary>
    /// <returns>True when the mob was a stray</returns>
    public static bool SendHomeIfStray(Units.Unit target)
    {
        if (!Config.SendStrayMobsHome || target is not Npc { IsDead: false, Ai: not null } npc)
            return false;

        var place = npc.Ai.IdlePosition;
        if (place.X == 0f && place.Y == 0f)
            return false;
        if (!IsStray((npc.Transform.World.Position - place).Length(), Config.StrayMobDistance))
            return false;

        npc.ClearAllAggro();
        Interlocked.Increment(ref s_straysSentHome);
        return true;
    }

    public static bool IsStray(float distanceFromItsPlace, float strayDistance)
    {
        return strayDistance > 0f && distanceFromItsPlace > strayDistance;
    }

    #endregion

    /// <summary>The bot just died</summary>
    /// <returns>A few words on what killed it, for the log</returns>
    public string Died(Character character, DateTime now)
    {
        Interlocked.Increment(ref s_deaths);
        _lastDeathAt = character.Transform.World.Position;
        _deaths.Add(now);
        _deaths.RemoveAll(death => now - death > TimeSpan.FromMinutes(Math.Max(1, Config.DeathLoopMinutes)));

        try
        {
            Npc nearest = null;
            var nearestDistance = float.MaxValue;
            var nearestFromPlace = 0f;
            var sentHome = 0;

            foreach (var npc in WorldManager.GetAround<Npc>(character, KillerRadius))
            {
                if (npc == null || npc.IsDead || npc.Ai == null || !npc.IsInBattle)
                    continue;

                // A mob without a place of its own has nowhere to go back to
                var place = npc.Ai.IdlePosition;
                var hasPlace = place.X != 0f || place.Y != 0f;
                var fromPlace = hasPlace ? (npc.Transform.World.Position - place).Length() : 0f;

                var distance = character.GetDistanceTo(npc);
                if (distance < nearestDistance)
                {
                    nearest = npc;
                    nearestDistance = distance;
                    nearestFromPlace = fromPlace;
                }

                // Without anyone on its list a mob goes home by itself, which also heals it and stops it attacking on the way
                if (Config.SendStrayMobsHome && hasPlace && IsStray(fromPlace, Config.StrayMobDistance))
                {
                    npc.ClearAllAggro();
                    sentHome++;
                }
            }

            Interlocked.Add(ref s_straysSentHome, sentHome);
            if (nearest == null)
                return "nothing fighting near it";

            return $"near mob {nearest.TemplateId} (level {nearest.Level}), which is {nearestFromPlace:F0} m from its place" +
                   (sentHome > 0 ? $", {sentHome} stray mobs sent home" : "");
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name}: could not look at what killed it");
            return "unknown cause";
        }
    }

    /// <summary>True when the bot died so often lately that it should not get up at the same place again</summary>
    public bool IsLooping(DateTime now)
    {
        return Judge(CountRecent(_deaths, now, Math.Max(1, Config.DeathLoopMinutes)), Config.DeathLoopCount, 0f, 0f) != BotDeathVerdict.GoBack;
    }

    /// <summary>The bot revived at <paramref name="revivePoint"/>: may it run back?</summary>
    public BotDeathVerdict Revived(DateTime now, JVector revivePoint)
    {
        var fromRevivePoint = (_lastDeathAt - revivePoint).Length();
        if (fromRevivePoint <= UnsafeReviveDistance)
            Interlocked.Increment(ref s_nearRevivePoint);

        var verdict = Judge(CountRecent(_deaths, now, Math.Max(1, Config.DeathLoopMinutes)), Config.DeathLoopCount,
            fromRevivePoint, UnsafeReviveDistance);
        if (verdict == BotDeathVerdict.GoBack)
            return verdict;

        // The count starts over, the bot gets a new chance once it has laid low
        _deaths.Clear();
        Interlocked.Increment(ref s_loops);
        if (verdict == BotDeathVerdict.Relocate)
            Interlocked.Increment(ref s_relocated);
        return verdict;
    }

    /// <summary>Where characters of the bot's race start, null when unknown</summary>
    public static JVector? StartingPlace(Character character)
    {
        var spawn = CharacterManager.Instance.GetTemplate(character.Race, character.Gender)?.SpawnPosition;
        return spawn == null ? null : new JVector(spawn.X, spawn.Y, spawn.Z);
    }

    public void Reset()
    {
        _deaths.Clear();
    }
}
