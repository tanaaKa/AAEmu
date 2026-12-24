using AAEmu.Game.Models.Game.AI.AStar;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Finds a walkable route for a bot on the same navigation data the NPCs use.
/// A route is only for looks and footing: nothing on the server stops a bot from walking through a wall.
/// </summary>
public static class BotPathfinder
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>Length of the window the search budget is counted in, in milliseconds</summary>
    private const long BudgetWindowMs = 100;

    /// <summary>A route that does not reach the goal has to bring the bot at least this much nearer to it, in meters</summary>
    private const float PartialMinGain = 5f;

    private static long s_windowStart;
    private static int s_searchesInWindow;

    /// <summary>
    /// Number of route searches since the server started
    /// </summary>
    public static long Searches { get; private set; }

    /// <summary>
    /// Number of searches that gave no usable route
    /// </summary>
    public static long Failures => NoData + NoRoute + Detours + Errors;

    /// <summary>Searches that could not start: navigation data is switched off or not loaded for the world</summary>
    public static long NoData { get; private set; }

    /// <summary>Searches where the navigation data had no route to offer</summary>
    public static long NoRoute { get; private set; }

    /// <summary>Searches whose route wandered so far off that walking straight was better</summary>
    public static long Detours { get; private set; }

    /// <summary>Legs of a long walk that were thrown away because they led back or sideways</summary>
    public static long Backtracks { get; set; }

    /// <summary>Searches that ended in an exception</summary>
    public static long Errors { get; private set; }

    /// <summary>
    /// A search is slow compared to a movement step, so only a few bots may search in the same tick.
    /// The others keep walking the way they were and try again next tick.
    /// Only called from the movement tick, which runs on one thread at a time.
    /// </summary>
    public static bool TryTakeBudget(int searchesPerTick)
    {
        var now = Environment.TickCount64;
        if (now - s_windowStart >= BudgetWindowMs)
        {
            s_windowStart = now;
            s_searchesInWindow = 0;
        }

        if (s_searchesInWindow >= searchesPerTick)
            return false;

        s_searchesInWindow++;
        return true;
    }

    /// <summary>
    /// Searches a route from where the character stands to a goal
    /// </summary>
    /// <param name="character">Who walks</param>
    /// <param name="goal">Where to</param>
    /// <param name="endAtGoal">True to end the route on the goal itself, false to end it on the navigation point nearest to it.
    /// False is for a goal that is only a point on the way and may lie inside a wall.</param>
    /// <returns>Waypoints in walking order, or null when there is no navigation data or no sensible route</returns>
    public static Queue<JVector> Find(Character character, JVector goal, bool endAtGoal = true)
    {
        Searches++;
        try
        {
            var world = character.ParentWorld;
            var template = world?.Template;
            // The main world keeps its navigation data per map cell and has no per-zone loaders,
            // so an empty ZoneBaiLoader says nothing here. The search itself finds out whether a place is covered.
            if (template?.GeoData == null || !AppConfiguration.Instance.World.GeoDataMode)
            {
                NoData++;
                return null;
            }

            var start = character.Transform.World.Position;
            if (AppConfiguration.Instance.World.NavMeshRoutes)
                return FindOnNavMesh(template, start, goal);

            var pathNode = new PathNode
            {
                ZoneKey = character.Transform.ZoneId,
                StartPointPos = start,
                EndPointPos = goal
            };

            var raw = pathNode.FindPath(world, start, goal);
            if (raw == null || raw.Count == 0)
            {
                NoRoute++;
                return null;
            }

            if (endAtGoal)
                raw.Add(goal);
            var reduced = template.GeoData.ReducePath(raw, 10);
            var path = BotSteering.SkipNeedlessStart(start, template.Floor != null ? template.Floor.ApplyPathWaypointZ(reduced) : reduced);

            // The search gives up after a number of steps and then returns wherever it got to.
            // A route that wanders far more than the straight line is such a leftover, walking straight looks better.
            if (!BotSteering.IsReasonablePath(start, goal, path))
            {
                Detours++;
                return null;
            }

            return path;
        }
        catch (Exception e)
        {
            // The first few are worth a line in the log, after that the counter in the bot list is enough
            if (Errors++ < 5)
                Logger.Warn(e, $"Route search failed for {character.Name}");
            return null;
        }
    }

    /// <summary>
    /// Searches a route over the triangles of the navigation data
    /// </summary>
    private static Queue<JVector> FindOnNavMesh(WorldTemplate template, JVector start, JVector goal)
    {
        var route = template.NavMesh.Find(start, goal);
        if (route.Kind == NavRouteKind.NoData)
        {
            NoData++;
            return null;
        }

        // Without a way to the goal the route ends at the nearest place there is a way to
        if (route.Kind == NavRouteKind.Partial && !BotSteering.LegMakesProgress(start, goal, route.Points, PartialMinGain))
        {
            NoRoute++;
            return null;
        }

        return new Queue<JVector>(route.Points);
    }
}
