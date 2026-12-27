namespace AAEmu.Game.Models.Game.Bots;

/// <summary>What a bot does about a target that has neighbours</summary>
public enum BotPullStep
{
    /// <summary>Fights the usual way</summary>
    None,

    /// <summary>Walks into reach of its longest attack and no closer</summary>
    Approach,

    /// <summary>Stands where it is and lets the target come</summary>
    Hold
}

/// <summary>
/// The decisions of a fight that need no game state, so they can be tested on their own
/// </summary>
public static class BotCombatRules
{
    private static int s_crowdControls;
    private static int s_breakFrees;
    private static int s_areaFirst;
    private static int s_areaHeld;
    private static int s_pulls;
    private static int s_pullsSkipped;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_crowdControls} second enemies controlled, {s_breakFrees} times broken free, area attacks first {s_areaFirst} times and " +
        $"held back {s_areaHeld} times, {s_pulls} careful pulls, {s_pullsSkipped} crowded targets left alone";

    public static void CountCrowdControl() => Interlocked.Increment(ref s_crowdControls);
    public static void CountBreakFree() => Interlocked.Increment(ref s_breakFrees);
    public static void CountAreaFirst() => Interlocked.Increment(ref s_areaFirst);
    public static void CountAreaHeld() => Interlocked.Increment(ref s_areaHeld);
    public static void CountPull() => Interlocked.Increment(ref s_pulls);
    public static void CountPullSkipped() => Interlocked.Increment(ref s_pullsSkipped);

    /// <summary>Nobody gets two skills out faster than this, in milliseconds. The game data leaves the rest to the animations of the client.</summary>
    public const int ShortestPauseMs = 700;

    /// <summary>
    /// How long a bot waits for its next skill after it used one, in milliseconds
    /// </summary>
    /// <param name="sharedCooldownMs">The global cooldown of the skill</param>
    /// <param name="castMs">Its casting time</param>
    /// <param name="speedPercent">How long a global cooldown takes the character, 100 without any attack speed</param>
    public static float PauseAfter(int sharedCooldownMs, float castMs, float speedPercent)
    {
        return MathF.Max(castMs, Math.Max(sharedCooldownMs, ShortestPauseMs) * speedPercent / 100f);
    }

    /// <summary>With enough enemies next to the bot its area attacks come before the others</summary>
    public static bool PreferArea(int enemiesInReach, int minEnemies)
    {
        return minEnemies > 0 && enemiesInReach >= minEnemies;
    }

    /// <summary>An area attack would drag a mob into the fight that is not part of it</summary>
    public static bool HoldArea(bool enabled, int bystandersInReach)
    {
        return enabled && bystandersInReach > 0;
    }

    /// <summary>Health in percent below which a bot uses what protects it</summary>
    public const int DefendHealth = 75;

    /// <summary>
    /// Whether it is time for a skill that protects the bot. A tank also uses it when several enemies are on it.
    /// </summary>
    public static bool NeedsDefence(BotRole role, int health, int enemiesInReach)
    {
        return health < DefendHealth || (role == BotRole.Tank && enemiesInReach > 1);
    }

    /// <summary>How far away a target looks when its neighbours are counted in, lower is better</summary>
    public static float PullScore(float distance, int adds, float penaltyPerAdd)
    {
        return distance + Math.Max(0, adds) * MathF.Max(0f, penaltyPerAdd);
    }

    /// <summary>A bot on its own leaves a crowded target alone, a party takes it</summary>
    public static bool TooManyAdds(int adds, int maxAdds, bool inParty)
    {
        return !inParty && adds > maxAdds;
    }

    /// <summary>
    /// How a bot takes a target that has neighbours. It opens from as far as it can reach and then waits for the target.
    /// </summary>
    /// <param name="adds">Neighbours of the target that would come along</param>
    /// <param name="engaged">The target is fighting already</param>
    /// <param name="distance">Meters between the bot and the target</param>
    /// <param name="attackRange">Reach of the bot's weapon</param>
    /// <param name="pullRange">Reach of the bot's longest attack skill</param>
    public static BotPullStep PullStep(int adds, bool engaged, float distance, float attackRange, float pullRange)
    {
        // Without something to open with from a distance there is nothing to gain
        if (adds <= 0 || pullRange <= attackRange + 4f)
            return BotPullStep.None;
        if (!engaged)
            return BotPullStep.Approach;
        return distance > attackRange + 1f ? BotPullStep.Hold : BotPullStep.None;
    }
}
