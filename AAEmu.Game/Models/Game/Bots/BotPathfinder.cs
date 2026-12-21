using AAEmu.Game.Models.Game.AI.AStar;
using AAEmu.Game.Models.Game.Char;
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

    private static long s_windowStart;
    private static int s_searchesInWindow;

    /// <summary>
    /// Number of route searches since the server started
    /// </summary>
    public static long Searches { get; private set; }

    /// <summary>
    /// Number of searches that gave no usable route
    /// </summary>
    public static long Failures { get; private set; }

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
    /// <returns>Waypoints in walking order ending at the goal, or null when there is no navigation data or no sensible route</returns>
    public static Queue<JVector> Find(Character character, JVector goal)
    {
        Searches++;
        try
        {
            var world = character.ParentWorld;
            var template = world?.Template;
            if (template?.GeoData == null || template.ZoneBaiLoader.Count == 0 || !AppConfiguration.Instance.World.GeoDataMode)
            {
                Failures++;
                return null;
            }

            var start = character.Transform.World.Position;
            var pathNode = new PathNode
            {
                ZoneKey = character.Transform.ZoneId,
                StartPointPos = start,
                EndPointPos = goal
            };

            var raw = pathNode.FindPath(world, start, goal);
            if (raw == null || raw.Count == 0)
            {
                Failures++;
                return null;
            }

            raw.Add(goal);
            var reduced = template.GeoData.ReducePath(raw, 10);
            var path = template.Floor != null ? template.Floor.ApplyPathWaypointZ(reduced) : reduced;

            // The search gives up after a number of steps and then returns wherever it got to.
            // A route that wanders far more than the straight line is such a leftover, walking straight looks better.
            if (!BotSteering.IsReasonablePath(start, goal, path))
            {
                Failures++;
                return null;
            }

            return path;
        }
        catch (Exception e)
        {
            Failures++;
            Logger.Debug(e, $"Route search failed for {character.Name}");
            return null;
        }
    }
}
