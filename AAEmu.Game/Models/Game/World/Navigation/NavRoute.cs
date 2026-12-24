using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.World.Navigation;

public enum NavRouteKind
{
    /// <summary>The place has no navigation data, or none that is loaded yet</summary>
    NoData,

    /// <summary>Nothing is in the way, the straight line is the route</summary>
    Straight,

    /// <summary>The route leads around something and ends at the goal</summary>
    Complete,

    /// <summary>There is no way to the goal, the route ends at the nearest place there is a way to</summary>
    Partial
}

/// <summary>
/// The answer to a search for a way from one place to another
/// </summary>
/// <param name="kind">How good the answer is</param>
/// <param name="points">The places to go to in walking order, without the start</param>
public sealed class NavRoute(NavRouteKind kind, List<JVector> points)
{
    public static NavRoute NoData { get; } = new(NavRouteKind.NoData, []);

    public NavRouteKind Kind { get; } = kind;

    public List<JVector> Points { get; } = points;
}
