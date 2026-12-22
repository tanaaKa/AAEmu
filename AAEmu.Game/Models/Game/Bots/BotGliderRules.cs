using AAEmu.Game.Models.Game.Items.Templates;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// One tick of a glide
/// </summary>
/// <param name="X">New X</param>
/// <param name="Y">New Y</param>
/// <param name="Z">New height. The floor's height once landed.</param>
/// <param name="SinkSpeed">How fast the glider went down this tick, in meters per second</param>
/// <param name="Travelled">Horizontal distance covered this tick</param>
/// <param name="Landed">True when the glider reached the ground this tick</param>
/// <param name="Blocked">True when ground rising ahead stopped the glider from moving forward</param>
public readonly record struct GlideAdvance(float X, float Y, float Z, float SinkSpeed, float Travelled, bool Landed, bool Blocked);

/// <summary>
/// One tick of a jump or a fall
/// </summary>
/// <param name="X">New X</param>
/// <param name="Y">New Y</param>
/// <param name="Z">New height. The floor's height once landed.</param>
/// <param name="VerticalSpeed">Speed upwards after the tick, in meters per second. Negative while falling.</param>
/// <param name="Landed">True when the ground was reached this tick</param>
public readonly record struct GlideFall(float X, float Y, float Z, float VerticalSpeed, bool Landed);

/// <summary>
/// Where a glide started from a point would end
/// </summary>
/// <param name="Length">Horizontal distance flown</param>
/// <param name="Landing">Where the glide ends</param>
/// <param name="Landed">False when the glide was still in the air after the longest time looked at, or the floor was unknown on the way</param>
public readonly record struct GlideForecast(float Length, JVector Landing, bool Landed);

/// <summary>
/// What the game data says about one glider item, for picking the plainest one
/// </summary>
/// <param name="Id">Item template id</param>
/// <param name="Name">English name of the item</param>
/// <param name="Level">Item level</param>
/// <param name="LevelRequirement">Character level needed to wear it</param>
/// <param name="FixedGrade">The grade the item always has, below 0 when it has none</param>
/// <param name="Price">What a merchant asks for it</param>
public readonly record struct GliderCandidate(uint Id, string Name, int Level, int LevelRequirement, int FixedGrade, int Price);

/// <summary>
/// Glider math and decisions for bots, kept free of game state so they can be unit tested.
/// Headings are directions of travel in degrees, 0 is +X, counter-clockwise, as in <see cref="BotSteering"/>.
/// A floor lookup takes X and Y and returns the height of the ground there, or NaN when it is not known.
/// </summary>
public static class BotGliderRules
{
    /// <summary>A glider this close above the ground has landed, in meters</summary>
    public const float LandHeight = 0.3f;

    /// <summary>Ground rising more than this within one tick is a wall, the glider does not land on top of it, in meters</summary>
    public const float MaxStepUp = 1.5f;

    /// <summary>Downward pull on a jumping or falling bot, in meters per second squared</summary>
    public const float Gravity = 9.8f;

    /// <summary>Fastest a bot falls, in meters per second</summary>
    public const float MaxFallSpeed = 30f;

    /// <summary>
    /// Whether a bot should jump and open its glider here
    /// </summary>
    /// <param name="heightAboveGroundAhead">How far below the bot's feet the ground is a few steps ahead, in meters: the edge it jumps off</param>
    /// <param name="dropAhead">How far below the bot's feet the ground is further along its way, in meters</param>
    /// <param name="distanceToGoal">How far the bot still has to go, in meters</param>
    /// <param name="hasGlider">The bot wears a glider</param>
    /// <param name="inCombat">The bot is in a fight</param>
    /// <param name="riding">The bot sits on a mount</param>
    /// <param name="carryingPack">The bot carries a trade pack where the glider goes</param>
    /// <param name="minLaunchHeight">The edge must be at least this high, in meters</param>
    /// <param name="minDrop">The way ahead must drop by at least this much, in meters</param>
    /// <param name="minDistance">The goal must be at least this far away, in meters</param>
    public static bool ShouldGlide(float heightAboveGroundAhead, float dropAhead, float distanceToGoal, bool hasGlider,
        bool inCombat, bool riding, bool carryingPack, float minLaunchHeight, float minDrop, float minDistance)
    {
        if (!hasGlider || inCombat || riding || carryingPack)
            return false;

        // An unknown floor compares false and so never starts a glide
        return heightAboveGroundAhead >= minLaunchHeight && dropAhead >= minDrop && distanceToGoal >= minDistance;
    }

    /// <summary>
    /// How fast a glider sinks, in meters per second
    /// </summary>
    /// <param name="forwardSpeed">Forward speed in meters per second</param>
    /// <param name="glideRatio">Meters forward for each meter down</param>
    public static float SinkSpeed(float forwardSpeed, float glideRatio)
    {
        return forwardSpeed / MathF.Max(0.1f, glideRatio);
    }

    /// <summary>
    /// Moves a glider by one tick: forward along its heading and down by its sink speed, until it meets the ground
    /// </summary>
    /// <param name="position">Position before the tick</param>
    /// <param name="headingDeg">Direction of flight</param>
    /// <param name="floor">Floor lookup for the ground ahead</param>
    /// <param name="glideRatio">Meters forward for each meter down</param>
    /// <param name="forwardSpeed">Forward speed in meters per second</param>
    /// <param name="tickSeconds">Length of the tick</param>
    public static GlideAdvance Advance(JVector position, float headingDeg, Func<float, float, float> floor, float glideRatio,
        float forwardSpeed, float tickSeconds)
    {
        var sink = SinkSpeed(forwardSpeed, glideRatio);
        var travel = MathF.Max(0f, forwardSpeed * tickSeconds);
        var headingRad = headingDeg * MathF.PI / 180f;
        var x = position.X + MathF.Cos(headingRad) * travel;
        var y = position.Y + MathF.Sin(headingRad) * travel;
        var z = position.Z - sink * tickSeconds;

        var ground = floor(x, y);
        if (float.IsNaN(ground) || ground < z - LandHeight)
            return new GlideAdvance(x, y, z, sink, travel, false, false);

        if (ground - position.Z <= MaxStepUp)
            return new GlideAdvance(x, y, ground, sink, travel, true, false);

        // A wall: the glider cannot go on, it sinks where it is until it stands on something
        var below = floor(position.X, position.Y);
        if (!float.IsNaN(below) && below >= z - LandHeight)
            return new GlideAdvance(position.X, position.Y, below, sink, 0f, true, true);

        return new GlideAdvance(position.X, position.Y, z, sink, 0f, false, true);
    }

    /// <summary>
    /// Moves a jumping or falling bot by one tick
    /// </summary>
    /// <param name="position">Position before the tick</param>
    /// <param name="headingDeg">Direction it moves in</param>
    /// <param name="forwardSpeed">Horizontal speed in meters per second</param>
    /// <param name="verticalSpeed">Speed upwards before the tick, negative while falling</param>
    /// <param name="floor">Floor lookup</param>
    /// <param name="tickSeconds">Length of the tick</param>
    public static GlideFall Fall(JVector position, float headingDeg, float forwardSpeed, float verticalSpeed,
        Func<float, float, float> floor, float tickSeconds)
    {
        var headingRad = headingDeg * MathF.PI / 180f;
        var travel = MathF.Max(0f, forwardSpeed * tickSeconds);
        var x = position.X + MathF.Cos(headingRad) * travel;
        var y = position.Y + MathF.Sin(headingRad) * travel;
        var speed = MathF.Max(-MaxFallSpeed, verticalSpeed - Gravity * tickSeconds);
        var z = position.Z + (verticalSpeed + speed) * 0.5f * tickSeconds;

        var ground = floor(x, y);
        if (!float.IsNaN(ground) && ground - position.Z > MaxStepUp)
        {
            // A wall in the way: straight down from here
            x = position.X;
            y = position.Y;
            ground = floor(x, y);
        }

        // Only something on its way down lands, a jump that just left the ground is still next to it
        if (!float.IsNaN(ground) && speed <= 0f && ground >= z - LandHeight)
            return new GlideFall(x, y, ground, 0f, true);

        return new GlideFall(x, y, z, speed, false);
    }

    /// <summary>
    /// Turns a heading towards a wanted one, by no more than a set angle
    /// </summary>
    /// <returns>The new heading, from -180 up to 180 degrees</returns>
    public static float Turn(float headingDeg, float wantedDeg, float maxTurnDeg)
    {
        var difference = HeadingDifference(headingDeg, wantedDeg);
        var turn = MathF.Max(-maxTurnDeg, MathF.Min(maxTurnDeg, difference));
        return Normalize(headingDeg + turn);
    }

    /// <summary>
    /// The angle to turn by to get from one heading to another, from -180 up to 180 degrees
    /// </summary>
    public static float HeadingDifference(float fromDeg, float toDeg)
    {
        return Normalize(toDeg - fromDeg);
    }

    private static float Normalize(float degrees)
    {
        degrees %= 360f;
        if (degrees >= 180f)
            degrees -= 360f;
        else if (degrees < -180f)
            degrees += 360f;
        return degrees;
    }

    /// <summary>
    /// Flies a glide ahead of time in a straight line to see where it would come down
    /// </summary>
    /// <param name="start">Where the glider opens</param>
    /// <param name="headingDeg">Direction of flight</param>
    /// <param name="floor">Floor lookup</param>
    /// <param name="glideRatio">Meters forward for each meter down</param>
    /// <param name="forwardSpeed">Forward speed in meters per second</param>
    /// <param name="stepSeconds">Time between two looks at the floor</param>
    /// <param name="maxSeconds">Longest flight looked at</param>
    public static GlideForecast Forecast(JVector start, float headingDeg, Func<float, float, float> floor, float glideRatio,
        float forwardSpeed, float stepSeconds, float maxSeconds)
    {
        var position = start;
        var length = 0f;
        if (stepSeconds <= 0f)
            return new GlideForecast(0f, start, false);

        for (var time = 0f; time < maxSeconds; time += stepSeconds)
        {
            var step = Advance(position, headingDeg, floor, glideRatio, forwardSpeed, stepSeconds);
            length += step.Travelled;
            position = new JVector(step.X, step.Y, step.Z);
            if (step.Landed)
                return new GlideForecast(length, position, true);

            // A wall ends a straight flight; the real one may still steer around it
            if (step.Blocked)
                return new GlideForecast(length, position, false);
        }

        return new GlideForecast(length, position, false);
    }

    /// <summary>
    /// Whether a gliding bot should stop gliding forward and come down: it is over its goal, or flew past it
    /// </summary>
    /// <param name="distanceToGoal">Horizontal distance to the goal, in meters</param>
    /// <param name="headingOffDeg">Angle between the flight direction and the direction to the goal</param>
    /// <param name="inCombat">The bot got into a fight</param>
    /// <param name="diveRange">The bot comes down once the goal is this close, in meters</param>
    public static bool ShouldDive(float distanceToGoal, float headingOffDeg, bool inCombat, float diveRange)
    {
        if (inCombat || distanceToGoal <= diveRange)
            return true;

        // Behind it and close: turning around in the air would only circle the goal
        return MathF.Abs(headingOffDeg) > 100f && distanceToGoal <= diveRange * 3f;
    }

    /// <summary>
    /// Whether a roll of the dice starts a glide for fun
    /// </summary>
    /// <param name="roll">A random number from 0 up to 100</param>
    /// <param name="chancePercent">Chance in percent</param>
    /// <param name="nearPlayer">A player is near enough to see it</param>
    /// <param name="idle">The bot has nothing else to do</param>
    public static bool WantsFunGlide(double roll, float chancePercent, bool nearPlayer, bool idle)
    {
        return nearPlayer && idle && chancePercent > 0f && roll < chancePercent;
    }

    /// <summary>
    /// The velocity a movement packet carries, in millimeters per second
    /// </summary>
    /// <param name="headingDeg">Direction of travel</param>
    /// <param name="forwardSpeed">Horizontal speed in meters per second</param>
    /// <param name="verticalSpeed">Speed upwards in meters per second, negative on the way down</param>
    public static (short X, short Y, short Z) PacketVelocity(float headingDeg, float forwardSpeed, float verticalSpeed)
    {
        var headingRad = headingDeg * MathF.PI / 180f;
        var forward = MathF.Min(MathF.Max(0f, forwardSpeed) * 1000f, short.MaxValue);
        var vertical = MathF.Max(short.MinValue, MathF.Min(short.MaxValue, verticalSpeed * 1000f));
        return ((short)(MathF.Cos(headingRad) * forward), (short)(MathF.Sin(headingRad) * forward), (short)vertical);
    }

    /// <summary>
    /// True for an item that is a glider: worn in the backpack slot and of the glider kind.
    /// A bot keeps it: it is neither junk nor for sale.
    /// </summary>
    public static bool IsGlider(ItemTemplate template)
    {
        return template is BackpackTemplate { BackpackType: BackpackType.Glider };
    }

    /// <summary>
    /// Puts glider items in the order a new character would get them: the ones called a glider first, then by the
    /// level needed, item level, grade and price, the plainest first
    /// </summary>
    public static List<GliderCandidate> RankGliders(IEnumerable<GliderCandidate> candidates)
    {
        return candidates
            .OrderBy(candidate => (candidate.Name ?? "").Contains("glider", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(candidate => candidate.LevelRequirement)
            .ThenBy(candidate => candidate.Level)
            .ThenBy(candidate => Math.Max(0, candidate.FixedGrade))
            .ThenBy(candidate => candidate.Price)
            .ThenBy(candidate => candidate.Id)
            .ToList();
    }

    /// <summary>
    /// The plainest glider a character of a level may wear
    /// </summary>
    /// <param name="ranked">Gliders in the order of <see cref="RankGliders"/></param>
    /// <param name="characterLevel">Level of the character</param>
    /// <returns>0 when there is none</returns>
    public static uint PickGlider(IReadOnlyList<GliderCandidate> ranked, int characterLevel)
    {
        if (ranked == null)
            return 0;

        foreach (var candidate in ranked)
        {
            if (candidate.LevelRequirement <= characterLevel)
                return candidate.Id;
        }

        return 0;
    }
}
