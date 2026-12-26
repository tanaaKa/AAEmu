using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The result of moving one tick towards a point
/// </summary>
/// <param name="X">New X</param>
/// <param name="Y">New Y</param>
/// <param name="HeadingDeg">Direction of travel in degrees, 0 is +X, counter-clockwise</param>
/// <param name="Travelled">Horizontal distance covered this tick</param>
/// <param name="Arrived">True when the new position is within the stop range of the goal</param>
public readonly record struct BotStep(float X, float Y, float HeadingDeg, float Travelled, bool Arrived);

/// <summary>
/// Movement math for bots, kept free of game state so it can be unit tested
/// </summary>
public static class BotSteering
{
    /// <summary>
    /// Moves from a position towards a goal on the horizontal plane without entering the stop range
    /// </summary>
    /// <param name="from">Current position</param>
    /// <param name="goal">Where to go</param>
    /// <param name="maxDistance">Furthest the bot may travel this tick</param>
    /// <param name="stopRange">How close to the goal counts as arrived</param>
    public static BotStep Step(JVector from, JVector goal, float maxDistance, float stopRange)
    {
        var dx = goal.X - from.X;
        var dy = goal.Y - from.Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        var heading = distance > 0.0001f ? MathF.Atan2(dy, dx) * 180f / MathF.PI : 0f;

        var remaining = distance - stopRange;
        if (remaining <= 0f || maxDistance <= 0f)
            return new BotStep(from.X, from.Y, heading, 0f, remaining <= 0f);

        var travel = MathF.Min(remaining, maxDistance);
        var scale = travel / distance;
        return new BotStep(from.X + dx * scale, from.Y + dy * scale, heading, travel, travel >= remaining);
    }

    /// <summary>
    /// Picks the height for the next position: the floor when it is believable, otherwise a straight slope to the goal
    /// </summary>
    /// <param name="currentZ">Height before the step</param>
    /// <param name="goalZ">Height of the goal</param>
    /// <param name="floorZ">Height the floor lookup returned, 0 when it knows nothing</param>
    /// <param name="travelled">Horizontal distance of this step</param>
    /// <param name="distanceToGoal">Horizontal distance to the goal before the step</param>
    public static float ResolveHeight(float currentZ, float goalZ, float floorZ, float travelled, float distanceToGoal)
    {
        // A floor far above or below what one step can reach is a roof, a cave or missing data
        var maxClimb = MathF.Max(2f, travelled * 4f);
        if (floorZ != 0f && MathF.Abs(floorZ - currentZ) <= maxClimb)
            return floorZ;

        if (distanceToGoal <= 0.0001f)
            return goalZ;

        return currentZ + (goalZ - currentZ) * MathF.Min(1f, travelled / distanceToGoal);
    }

    /// <summary>
    /// The height a bot swims at where the water is too deep to wade through
    /// </summary>
    /// <param name="floorZ">Height of the ground under the water, 0 when unknown</param>
    /// <param name="surfaceZ">Height of the water surface, null where there is no water</param>
    /// <param name="minDepth">Water shallower than this is walked through, in meters</param>
    /// <param name="submerge">How far below the surface a swimmer's feet are, in meters</param>
    /// <returns>Null where the bot walks</returns>
    public static float? SwimHeight(float floorZ, float? surfaceZ, float minDepth, float submerge)
    {
        if (!surfaceZ.HasValue || surfaceZ.Value - floorZ < minDepth)
            return null;

        return surfaceZ.Value - submerge;
    }

    /// <summary>
    /// Whether a wagon drives through water on the ground instead of being left at the shore
    /// </summary>
    /// <param name="hasLoad">There are packs on it, which would be left behind too</param>
    public static bool Fords(float swimZ, float floorZ, float submerge, bool hasLoad, float deepest)
    {
        return hasLoad && swimZ + submerge - floorZ <= deepest;
    }

    /// <summary>
    /// The next height of a swimmer on its way up or down to a wanted height
    /// </summary>
    public static float Approach(float currentZ, float wantedZ, float maxStep)
    {
        var gap = wantedZ - currentZ;
        return MathF.Abs(gap) <= maxStep ? wantedZ : currentZ + MathF.Sign(gap) * maxStep;
    }

    /// <summary>
    /// How deep a swimmer goes: it stays at the top unless what it is after lies below and it has the air for it
    /// </summary>
    /// <param name="swimZ">Height at the top of the water</param>
    /// <param name="floorZ">Height of the ground under the water, 0 when unknown</param>
    /// <param name="goalZ">Height of what the bot wants to reach, null when nothing is worth a dive</param>
    public static float SwimDepth(float swimZ, float floorZ, float? goalZ, bool needsAir)
    {
        if (needsAir || !goalZ.HasValue || goalZ.Value >= swimZ - 1f)
            return swimZ;

        return floorZ != 0f ? MathF.Max(goalZ.Value, floorZ + 0.2f) : goalZ.Value;
    }

    /// <summary>
    /// Whether a swimmer has to go up for air
    /// </summary>
    public static bool NeedsAir(bool underWater, uint breath, uint lungCapacity, int surfacePercent)
    {
        return underWater && lungCapacity > 0 && breath * 100UL < (ulong)lungCapacity * (ulong)Math.Max(0, surfacePercent);
    }

    /// <summary>
    /// Horizontal length of a route walked from a starting point through every waypoint
    /// </summary>
    public static float PathLength(JVector from, IEnumerable<JVector> path)
    {
        var length = 0f;
        var previous = from;
        foreach (var point in path)
        {
            var dx = point.X - previous.X;
            var dy = point.Y - previous.Y;
            length += MathF.Sqrt(dx * dx + dy * dy);
            previous = point;
        }

        return length;
    }

    /// <summary>
    /// True when a route is worth following: it has waypoints and is not wildly longer than the straight line
    /// </summary>
    public static bool IsReasonablePath(JVector from, JVector goal, IReadOnlyCollection<JVector> path)
    {
        if (path == null || path.Count == 0)
            return false;

        var dx = goal.X - from.X;
        var dy = goal.Y - from.Y;
        var straight = MathF.Sqrt(dx * dx + dy * dy);
        return PathLength(from, path) <= straight * MaxDetourFactor + MaxDetourSlack;
    }

    /// <summary>A route may be this many times as long as the straight line</summary>
    public const float MaxDetourFactor = 1.8f;

    /// <summary>What a route may be longer than that, in meters</summary>
    public const float MaxDetourSlack = 10f;

    /// <summary>
    /// Leaves out the first points of a route that the walker has no need to visit. A search starts at the navigation
    /// point nearest to the walker, which often lies beside or behind it, and walking there first is a step back.
    /// </summary>
    /// <param name="from">Where the walker stands</param>
    /// <param name="path">The route as the search returned it</param>
    public static Queue<JVector> SkipNeedlessStart(JVector from, IEnumerable<JVector> path)
    {
        var points = path.ToList();
        var first = 0;

        while (first < points.Count - 1 && IsSideStep(from, points[first], points[first + 1]))
            first++;

        return new Queue<JVector>(points.Skip(first));
    }

    /// <summary>
    /// Whether going to a point first, on the way to the one after it, is a step to the side or back. That is so when
    /// the walker is already as near to the next point as the point is, or when the point lies well off the line to it.
    /// </summary>
    /// <param name="from">Where the walker stands</param>
    /// <param name="via">The point in question</param>
    /// <param name="next">The point after it</param>
    public static bool IsSideStep(JVector from, JVector via, JVector next)
    {
        var toVia = Flat(from, via);
        var toNext = Flat(from, next);
        if (toVia < 1f || toNext <= Flat(via, next) + 0.5f)
            return true;
        if (toNext < 0.001f)
            return false;

        // More than 60 degrees between the way to the point and the way to the one after it
        var dot = (via.X - from.X) * (next.X - from.X) + (via.Y - from.Y) * (next.Y - from.Y);
        return dot / (toVia * toNext) < 0.5f;
    }

    private static float Flat(JVector a, JVector b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// The angle between two headings, in degrees from 0 to 180
    /// </summary>
    public static float HeadingDifference(float a, float b)
    {
        var difference = MathF.Abs(a - b) % 360f;
        return difference > 180f ? 360f - difference : difference;
    }

    /// <summary>
    /// True when one leg of a long walk is worth following, which it is when it ends clearly nearer to the destination
    /// than where the bot stands. A leg that ends beside or behind the bot would only be walked back from again.
    /// </summary>
    /// <param name="from">Where the bot stands</param>
    /// <param name="destination">Where the whole walk ends</param>
    /// <param name="path">The route of the leg</param>
    /// <param name="minGain">How many meters nearer the leg has to bring the bot</param>
    public static bool LegMakesProgress(JVector from, JVector destination, IReadOnlyCollection<JVector> path, float minGain)
    {
        if (path == null || path.Count == 0)
            return false;

        var end = path.Last();
        var before = MathF.Sqrt(MathF.Pow(destination.X - from.X, 2) + MathF.Pow(destination.Y - from.Y, 2));
        var after = MathF.Sqrt(MathF.Pow(destination.X - end.X, 2) + MathF.Pow(destination.Y - end.Y, 2));
        return before - after >= minGain;
    }

    /// <summary>
    /// Smallest angle between two facings, both in 1/128ths of a full turn as the movement packet stores them
    /// </summary>
    /// <returns>0 to 64</returns>
    public static int DirectionDifference(sbyte a, sbyte b)
    {
        var difference = Math.Abs(a - b) % 128;
        return difference > 64 ? 128 - difference : difference;
    }

    /// <summary>
    /// How close, center to center, a bot runs to a target it wants to hit from a given attack range.
    /// It stops a little inside the range so a target that shuffles does not leave it at once.
    /// </summary>
    public static float ChaseRange(float attackRange)
    {
        return MathF.Max(1.5f, attackRange - 1f);
    }

    /// <summary>
    /// True when a distance fits a skill's range. A skill without a maximum uses the weapon's range.
    /// </summary>
    public static bool InSkillRange(float distance, float minRange, float maxRange, float weaponRange)
    {
        var max = maxRange > 0f ? maxRange : weaponRange;
        return distance >= minRange && distance <= max;
    }

    /// <summary>
    /// Converts a direction of travel to the yaw a unit faces, in degrees from 0 up to 360.
    /// A unit with yaw 0 faces +Y.
    /// </summary>
    public static float HeadingToYawDeg(float headingDeg)
    {
        var yaw = (headingDeg - 90f) % 360f;
        return yaw < 0f ? yaw + 360f : yaw;
    }

    /// <summary>
    /// The point to walk to in order to end up a set distance in front of something, coming from where the walker is now
    /// </summary>
    /// <param name="from">Where the walker stands</param>
    /// <param name="target">What it wants to stand in front of</param>
    /// <param name="standOff">Distance to keep from the target, in meters</param>
    /// <returns>The walker's own position when it is already that close</returns>
    public static JVector ApproachPoint(JVector from, JVector target, float standOff)
    {
        var dx = from.X - target.X;
        var dy = from.Y - target.Y;
        var distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance <= standOff || distance < 0.001f)
            return from;

        var scale = standOff / distance;
        return new JVector(target.X + dx * scale, target.Y + dy * scale, target.Z);
    }
}
