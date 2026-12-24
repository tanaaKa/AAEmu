using AAEmu.Game.Models.Game.World;
using AAEmu.Game.Models.Game.World.Navigation;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Somewhere in the open world a group of bots goes to fight. It meets a little before it, out of sight of what is there.
/// </summary>
/// <param name="name">What players call it</param>
/// <param name="place">Where the fight is</param>
public class BotHuntPlace(string name, JVector place)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>The group meets this far before the place, in meters</summary>
    private const float MeetingDistance = 55f;

    /// <summary>Places on the travel map further away than this are of no use, in meters</summary>
    private const float MaxStart = 600f;

    private const int MaxTries = 10;

    private int _isLooking;
    private int _tries;

    public string Name => name;
    public JVector Place => place;

    /// <summary>Where a group meets before the fight, null until the way there is known</summary>
    public JVector? Meeting { get; private set; }

    /// <summary>True when no way leads there</summary>
    public bool IsOutOfReach { get; private set; }

    /// <summary>
    /// Looks for the way there from the nearest place bots travel to, on another thread
    /// </summary>
    public void FindWay(WorldInstance world)
    {
        if (Meeting != null || IsOutOfReach || BotTravelGraph.Get(world) is not { } map || Interlocked.Exchange(ref _isLooking, 1) != 0)
            return;

        Task.Run(() =>
        {
            try
            {
                var starts = map.Nodes.Select(node => node.Position).Where(start => (start - place).Length() <= MaxStart)
                    .OrderBy(start => (start - place).Length()).Take(4).ToList();
                foreach (var start in starts)
                {
                    var route = world.Template.NavMesh.Find(start, place, true);
                    if (route.Kind is not (NavRouteKind.Straight or NavRouteKind.Complete))
                        continue;

                    Meeting = BotBossRules.PointBefore(start, route.Points, MeetingDistance);
                    return;
                }

                // The navigation data is loaded while the search goes on, so the first answers mean little
                IsOutOfReach = ++_tries >= MaxTries || starts.Count == 0;
                if (IsOutOfReach)
                    Logger.Info($"Bots know no way to {name} at {place.X:0} {place.Y:0}");
            }
            catch (Exception e)
            {
                IsOutOfReach = true;
                Logger.Warn(e, $"The way to {name} could not be found");
            }
            finally
            {
                Volatile.Write(ref _isLooking, 0);
            }
        });
    }
}
