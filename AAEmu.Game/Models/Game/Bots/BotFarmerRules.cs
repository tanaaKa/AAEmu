using AAEmu.Game.Models.Game.CommonFarm.Static;
using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// A public farm: a sub zone where anyone may plant
/// </summary>
/// <param name="SubZoneId">The sub zone the farm is</param>
/// <param name="Kind">What may be planted there</param>
/// <param name="Center">Middle of the farm</param>
/// <param name="Radius">Distance from the middle to the farthest corner, in meters</param>
public readonly record struct BotFarmSite(uint SubZoneId, FarmGroupKind Kind, JVector Center, float Radius);

/// <summary>
/// The decisions of a farming bot that need no game objects: where to farm, where to put the plants,
/// whether there is labor and money for it, and what may be harvested
/// </summary>
public static class BotFarmerRules
{
    /// <summary>
    /// True for the farms a bot plants on: fields and tree nurseries. Ranches and stables hold animals,
    /// which need feeding.
    /// </summary>
    public static bool IsPlantableKind(FarmGroupKind kind)
    {
        return kind is FarmGroupKind.Farm or FarmGroupKind.Nursery;
    }

    /// <summary>
    /// Middle of an area given by its corners
    /// </summary>
    public static JVector Centroid(IReadOnlyList<JVector> points)
    {
        if (points == null || points.Count == 0)
            return JVector.Zero;

        float x = 0, y = 0, z = 0;
        foreach (var point in points)
        {
            x += point.X;
            y += point.Y;
            z += point.Z;
        }

        return new JVector(x / points.Count, y / points.Count, z / points.Count);
    }

    /// <summary>
    /// Distance on the ground between two points, in meters
    /// </summary>
    public static float Distance2D(JVector a, JVector b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Distance from a point to the farthest of some other points, on the ground
    /// </summary>
    public static float Radius(IReadOnlyList<JVector> points, JVector center)
    {
        var radius = 0f;
        if (points == null)
            return radius;

        foreach (var point in points)
            radius = MathF.Max(radius, Distance2D(point, center));
        return radius;
    }

    /// <summary>
    /// Picks the farm a bot goes to: the nearest one it can plant on that is not too far
    /// </summary>
    /// <param name="farms">All public farms</param>
    /// <param name="from">Where the bot is</param>
    /// <param name="maxDistance">Farthest a bot walks to a farm's middle, in meters</param>
    /// <returns>Index into farms, -1 when there is none</returns>
    public static int NearestFarm(IReadOnlyList<BotFarmSite> farms, JVector from, float maxDistance)
    {
        var best = -1;
        var bestDistance = maxDistance;
        if (farms == null)
            return best;

        for (var i = 0; i < farms.Count; i++)
        {
            if (!IsPlantableKind(farms[i].Kind))
                continue;

            var distance = Distance2D(farms[i].Center, from);
            if (distance > bestDistance)
                continue;

            best = i;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>
    /// Lays out the spots for a few plants: a small square grid around a point, nearest spots first.
    /// No spot is on the point itself, where the bot stands, and spots that something stands on are left out.
    /// </summary>
    /// <param name="center">Where the bot stands</param>
    /// <param name="count">How many spots are wanted</param>
    /// <param name="spacing">Distance between two neighbouring spots, in meters</param>
    /// <param name="taken">Where something stands already</param>
    /// <param name="clearance">A spot this close to something taken is left out, in meters</param>
    /// <returns>Up to count free spots, at the height of the center</returns>
    public static List<JVector> LayoutSpots(JVector center, int count, float spacing, IReadOnlyList<JVector> taken, float clearance)
    {
        var spots = new List<JVector>();
        if (count <= 0 || spacing <= 0f)
            return spots;

        // An even number of rows puts the bot between the plants instead of on one, and twice the spots that
        // are wanted leaves room for the ones that are taken
        var side = 2;
        while (side * side < count * 2)
            side += 2;

        var half = (side - 1) / 2f;
        var candidates = new List<(float Distance, JVector Spot)>();
        for (var row = 0; row < side; row++)
        {
            for (var column = 0; column < side; column++)
            {
                var spot = new JVector(center.X + (column - half) * spacing, center.Y + (row - half) * spacing, center.Z);
                candidates.Add((Distance2D(spot, center), spot));
            }
        }

        // Stable for equal distances, so the same call gives the same spots
        foreach (var (_, spot) in candidates.OrderBy(candidate => candidate.Distance))
        {
            if (spots.Count >= count)
                break;
            if (taken != null && taken.Any(other => Distance2D(other, spot) < clearance))
                continue;

            spots.Add(spot);
        }

        return spots;
    }

    /// <summary>
    /// Whether a bot may start work that costs labor. A bot keeps a reserve, unless the server hands bots the
    /// labor they lack anyway.
    /// </summary>
    /// <param name="labor">Labor the bot's account has</param>
    /// <param name="cost">Labor the work costs</param>
    /// <param name="reserve">Labor that must be left afterwards</param>
    /// <param name="freeLabor">True when bots are given the labor they lack</param>
    public static bool CanAffordLabor(int labor, int cost, int reserve, bool freeLabor)
    {
        if (cost <= 0 || freeLabor)
            return true;

        return labor - cost >= Math.Max(0, reserve);
    }

    /// <summary>
    /// How many seeds a bot gets for its money
    /// </summary>
    /// <param name="money">Copper the bot has</param>
    /// <param name="price">Price of one seed in copper, 0 or less for free</param>
    /// <param name="wanted">How many it would like</param>
    public static int SeedsAffordable(long money, int price, int wanted)
    {
        if (wanted <= 0)
            return 0;
        if (price <= 0)
            return wanted;

        return (int)Math.Min(wanted, Math.Max(0, money) / price);
    }

    /// <summary>
    /// How many plants a bot puts in the ground on this visit
    /// </summary>
    /// <param name="planted">Plants the bot has in the ground</param>
    /// <param name="maxPlants">Most it may have</param>
    /// <param name="perVisit">Most it plants in one go</param>
    public static int PlantsToPlace(int planted, int maxPlants, int perVisit)
    {
        return Math.Max(0, Math.Min(perVisit, maxPlants - Math.Max(0, planted)));
    }

    /// <summary>
    /// Whether a plant is ready to harvest: it offers a harvest and has grown out of the state it was planted in.
    /// A seedling may offer a use too, which is pulling it out again.
    /// </summary>
    /// <param name="harvestSkillId">The skill the plant's harvest takes right now, 0 for none</param>
    /// <param name="funcGroupId">The state the plant is in</param>
    /// <param name="startFuncGroupId">The state such a plant starts in</param>
    public static bool IsRipe(uint harvestSkillId, uint funcGroupId, uint startFuncGroupId)
    {
        return harvestSkillId != 0 && funcGroupId != startFuncGroupId;
    }

    /// <summary>
    /// What a bot pays for feed it is given, in copper
    /// </summary>
    public static long FeedPrice(int unitPrice, int count)
    {
        return Math.Max(0L, unitPrice) * Math.Max(0, count);
    }

    /// <summary>
    /// Whether a bot may harvest a plant: its own, or one that belongs to nobody. Anything else is theft.
    /// </summary>
    /// <param name="ownedByCharacter">True when the plant belongs to a character</param>
    /// <param name="ownerId">The character or other owner it belongs to, 0 for none</param>
    /// <param name="characterId">The bot's character</param>
    /// <param name="ownedBySystem">True when the plant belongs to the world, as a wild one or one whose protection ran out</param>
    public static bool MayHarvest(bool ownedByCharacter, uint ownerId, uint characterId, bool ownedBySystem)
    {
        if (ownedByCharacter)
            return ownerId == characterId;

        return ownedBySystem && ownerId == 0;
    }

    /// <summary>
    /// Picks the plant a bot goes to harvest: the nearest ripe one that is not too far
    /// </summary>
    /// <returns>Index into plants, -1 when there is none</returns>
    public static int NearestRipe(IReadOnlyList<(JVector Position, bool Ripe)> plants, JVector from, float maxDistance)
    {
        var best = -1;
        var bestDistance = maxDistance;
        if (plants == null)
            return best;

        for (var i = 0; i < plants.Count; i++)
        {
            if (!plants[i].Ripe)
                continue;

            var distance = Distance2D(plants[i].Position, from);
            if (distance > bestDistance)
                continue;

            best = i;
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>
    /// A point inside a farm for a bot to plant at, so that bots spread out over the farm instead of all
    /// planting in its middle: somewhere on the line from the middle towards one of the corners
    /// </summary>
    /// <param name="center">Middle of the farm</param>
    /// <param name="corner">One of its corners</param>
    /// <param name="fraction">How far towards the corner, 0 to 1. Kept away from the corner itself.</param>
    public static JVector PointTowards(JVector center, JVector corner, float fraction)
    {
        var t = Math.Clamp(fraction, 0f, 1f) * 0.7f;
        return new JVector(center.X + (corner.X - center.X) * t, center.Y + (corner.Y - center.Y) * t, center.Z + (corner.Z - center.Z) * t);
    }
}
