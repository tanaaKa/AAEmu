using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using AAEmu.Game.Models.StaticValues;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// A school of fish in a lake and the place at the shore where bots stand to catch the big ones
/// </summary>
/// <param name="school">The middle of the school</param>
public sealed class BotLake(JVector school)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Bots stand at most this far from the middle of the school, in meters. The effect of a school reaches 50.</summary>
    private const float MaxStand = 44f;

    private const float MinStand = 10f;
    private const float RingStep = 4f;
    private const int Directions = 24;

    /// <summary>Bait and line are thrown this far at most, in meters. The game allows 30.</summary>
    private const float MaxThrow = 24f;

    private const float MinThrow = 11f;
    private const float MinWaterDepth = 1.5f;

    /// <summary>Some lakes have their ground far below in the data of the server. Fish sink down to it and nobody can reach them.</summary>
    private const float MaxWaterDepth = 40f;

    /// <summary>Places on the travel map further away than this are of no use, in meters</summary>
    private const float MaxStart = 600f;

    private const int MaxRoutes = 8;
    private const int MaxTries = 10;

    private static readonly object s_lock = new();
    private static List<BotLake> s_all;
    private static List<JVector> s_stands;

    private int _isLooking;
    private int _tries;

    public JVector School => school;

    /// <summary>Where a bot stands, null until the way there is known</summary>
    public JVector? Stand { get; private set; }

    /// <summary>Where the bait and the line go</summary>
    public JVector Throw { get; private set; }

    /// <summary>True when no way leads there</summary>
    public bool IsOutOfReach { get; private set; }

    /// <summary>
    /// The lakes with a school of fish in the main world
    /// </summary>
    public static IReadOnlyList<BotLake> All(WorldInstance world)
    {
        lock (s_lock)
        {
            if (s_all == null && !world.SpawnManager.IsLoaded)
                return [];
            return s_all ??= Places(world, DoodadConstants.FreshwaterFishSchool).Select(place => new BotLake(place)).ToList();
        }
    }

    /// <summary>
    /// The stands that buy big fish, the nearest to a place
    /// </summary>
    public static JVector? NearestFishStand(WorldInstance world, JVector place)
    {
        lock (s_lock)
        {
            s_stands ??= Places(world, BotAngler.FishStandId);
            return s_stands.Count == 0 ? null : s_stands.MinBy(stand => (stand - place).LengthSquared());
        }
    }

    private static List<JVector> Places(WorldInstance world, uint doodadId)
    {
        return world.SpawnManager.GetAllDoodadSpawners().Where(spawner => spawner.UnitId == doodadId && spawner.Position != null)
            .Select(spawner => new JVector(spawner.Position.X, spawner.Position.Y, spawner.Position.Z)).ToList();
    }

    /// <summary>
    /// Looks for a place at the shore somebody can walk to, on another thread
    /// </summary>
    public void FindWay(WorldInstance world)
    {
        if (Stand != null || IsOutOfReach || BotTravelGraph.Get(world) is not { } map || Interlocked.Exchange(ref _isLooking, 1) != 0)
            return;

        Task.Run(() =>
        {
            try
            {
                var starts = map.Nodes.Select(node => node.Position).Where(start => (start - school).Length() <= MaxStart)
                    .OrderBy(start => (start - school).Length()).Take(3).ToList();
                if (starts.Count > 0)
                    Look(world, starts);
                if (Stand != null)
                    return;

                // The navigation data is loaded while the search goes on, so the first answers mean little
                IsOutOfReach = ++_tries >= MaxTries || starts.Count == 0;
                if (IsOutOfReach)
                    Logger.Info($"Bots know no place to fish at {school.X:0} {school.Y:0}");
            }
            catch (Exception e)
            {
                IsOutOfReach = true;
                Logger.Warn(e, $"No place to fish could be found at {school.X:0} {school.Y:0}");
            }
            finally
            {
                Volatile.Write(ref _isLooking, 0);
            }
        });
    }

    private void Look(WorldInstance world, List<JVector> starts)
    {
        var shore = Shore(world).OrderBy(spot => (spot.Stand - starts[0]).LengthSquared()).ToList();
        foreach (var start in starts)
        {
            foreach (var spot in shore.Take(MaxRoutes))
            {
                var route = world.Template.NavMesh.Find(start, spot.Stand, true);
                if (route.Kind is not (NavRouteKind.Straight or NavRouteKind.Complete))
                    continue;

                Throw = spot.Throw;
                Stand = spot.Stand;
                return;
            }
        }
    }

    /// <summary>
    /// The dry places around the school from where the bait lands in deep water
    /// </summary>
    private IEnumerable<(JVector Stand, JVector Throw)> Shore(WorldInstance world)
    {
        for (var direction = 0; direction < Directions; direction++)
        {
            var angle = direction * MathF.Tau / Directions;
            var x = MathF.Cos(angle);
            var y = MathF.Sin(angle);
            for (var distance = MinStand; distance <= MaxStand; distance += RingStep)
            {
                var (floor, depth) = Ground(world, school.X + x * distance, school.Y + y * distance);
                if (depth > 0.4f || MathF.Abs(floor - school.Z) > 6f)
                    continue;

                // The bait goes towards the middle of the school
                var length = Math.Clamp(distance, MinThrow, MaxThrow);
                var target = new JVector(school.X + x * (distance - length), school.Y + y * (distance - length), school.Z);
                if (Ground(world, target.X, target.Y).Depth is >= MinWaterDepth and <= MaxWaterDepth)
                    yield return (new JVector(school.X + x * distance, school.Y + y * distance, floor), target);

                // Whoever stands further back has this shore in front of it
                break;
            }
        }
    }

    private (float Floor, float Depth) Ground(WorldInstance world, float x, float y)
    {
        var floor = world.Template.Floor.GetFloor(x, y, school.Z, FloorContext.Spawn);
        var surface = BotMover.WaterSurface(world, x, y, floor, school.Z);
        return (floor, surface.HasValue ? surface.Value - floor : 0f);
    }
}
