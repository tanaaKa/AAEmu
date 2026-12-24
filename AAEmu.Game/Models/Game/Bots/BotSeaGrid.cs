using Jitter2.LinearMath;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// The depth of the sea in squares, and the ways ships find over it. It needs no game state, so it can be tested on its own.
/// </summary>
public sealed class BotSeaGrid
{
    /// <summary>Size of a square in meters</summary>
    public const float SquareSize = 32f;

    /// <summary>A ship needs this much water below the surface, in meters</summary>
    public const int SafeDepth = 7;

    /// <summary>What a square next to shallow water costs more than one in the open sea</summary>
    private const float ShoreCost = 5f;

    private const float NearShoreCost = 2f;

    /// <summary>A search that looks at more squares than this has no useful way to offer</summary>
    private const int MaxVisited = 250000;

    private readonly byte[] _depths;

    public int Width { get; }
    public int Height { get; }

    public BotSeaGrid(int width, int height)
    {
        Width = width;
        Height = height;
        _depths = new byte[width * height];
    }

    /// <summary>The least depth inside a square in meters, 0 for land and for everything outside the map</summary>
    public byte this[int x, int y]
    {
        get => x < 0 || y < 0 || x >= Width || y >= Height ? (byte)0 : _depths[y * Width + x];
        set
        {
            if (x >= 0 && y >= 0 && x < Width && y < Height)
                _depths[y * Width + x] = value;
        }
    }

    public static (int X, int Y) SquareOf(float x, float y)
    {
        return ((int)MathF.Floor(x / SquareSize), (int)MathF.Floor(y / SquareSize));
    }

    public static (float X, float Y) MiddleOf(int x, int y)
    {
        return ((x + 0.5f) * SquareSize, (y + 0.5f) * SquareSize);
    }

    public bool IsSafe(int x, int y)
    {
        return this[x, y] >= SafeDepth;
    }

    /// <summary>
    /// True where the water is deep and a square next to it is not
    /// </summary>
    public bool IsCoast(int x, int y)
    {
        return IsSafe(x, y) && !IsClear(x, y, 1);
    }

    private bool IsClear(int x, int y, int range)
    {
        for (var i = -range; i <= range; i++)
        for (var j = -range; j <= range; j++)
        {
            if (!IsSafe(x + i, y + j))
                return false;
        }

        return true;
    }

    /// <summary>
    /// A berth close to the shore can lie in a square that is shallow at its other end
    /// </summary>
    private (int X, int Y)? NearestSafe(int x, int y)
    {
        for (var i = -1; i <= 1; i++)
        for (var j = -1; j <= 1; j++)
        {
            if (IsSafe(x + i, y + j))
                return (x + i, y + j);
        }

        return null;
    }

    private float Cost(int x, int y)
    {
        return !IsClear(x, y, 1) ? ShoreCost : IsClear(x, y, 2) ? 1f : NearShoreCost;
    }

    /// <summary>
    /// The way from one place on the water to another, away from the shores
    /// </summary>
    /// <returns>The corners of the way without its start, null when there is none</returns>
    public List<JVector> FindRoute(JVector from, JVector to)
    {
        var start = SquareOf(from.X, from.Y);
        var goal = SquareOf(to.X, to.Y);
        if (!IsSafe(goal.X, goal.Y))
            goal = NearestSafe(goal.X, goal.Y) ?? (-1, -1);
        if (goal.X < 0)
            return null;

        var goalKey = goal.Y * Width + goal.X;
        var startKey = start.Y * Width + start.X;
        var best = new Dictionary<int, (float Cost, int From)> { [startKey] = (0f, startKey) };
        var done = new HashSet<int>();
        var open = new PriorityQueue<int, float>();
        open.Enqueue(startKey, 0f);
        while (open.TryDequeue(out var key, out _))
        {
            if (!done.Add(key))
                continue;
            if (key == goalKey)
                return Straighten(Trace(best, startKey, goalKey), from, to);
            if (done.Count > MaxVisited)
                return null;

            var (x, y) = (key % Width, key / Width);
            var cost = best[key].Cost;
            for (var i = -1; i <= 1; i++)
            for (var j = -1; j <= 1; j++)
            {
                var (nextX, nextY) = (x + i, y + j);
                if ((i == 0 && j == 0) || !IsSafe(nextX, nextY))
                    continue;

                // No cutting of corners
                if (i != 0 && j != 0 && (!IsSafe(x + i, y) || !IsSafe(x, y + j)))
                    continue;

                var next = nextY * Width + nextX;
                var nextCost = cost + (i != 0 && j != 0 ? 1.4142f : 1f) * Cost(nextX, nextY);
                if (best.TryGetValue(next, out var known) && known.Cost <= nextCost)
                    continue;

                best[next] = (nextCost, key);
                float dx = nextX - goal.X, dy = nextY - goal.Y;
                open.Enqueue(next, nextCost + MathF.Sqrt(dx * dx + dy * dy));
            }
        }

        return null;
    }

    private List<JVector> Trace(Dictionary<int, (float Cost, int From)> best, int startKey, int goalKey)
    {
        var way = new List<JVector>();
        for (var key = goalKey; key != startKey; key = best[key].From)
        {
            var (x, y) = MiddleOf(key % Width, key / Width);
            way.Add(new JVector(x, y, 0f));
        }

        way.Reverse();
        return way;
    }

    /// <summary>
    /// Leaves out the corners a ship can sail past in a straight line over open water
    /// </summary>
    private List<JVector> Straighten(List<JVector> way, JVector from, JVector to)
    {
        var result = new List<JVector>();
        var at = from;
        var index = 0;
        while (index < way.Count)
        {
            // Half the rest each time, a way over the ocean has hundreds of squares
            var reach = index;
            for (var step = way.Count - 1 - index; step > 0; step /= 2)
            {
                while (reach + step < way.Count && IsOpen(at, way[reach + step]))
                    reach += step;
            }

            at = way[reach];
            result.Add(at);
            index = reach + 1;
        }

        // The last square is left to the exact place
        if (result.Count > 0)
            result.RemoveAt(result.Count - 1);
        result.Add(to);
        return result;
    }

    /// <summary>
    /// Whether a straight line leads over deep water only, with deep water on both sides
    /// </summary>
    public bool IsOpen(JVector from, JVector to)
    {
        var (dx, dy) = (to.X - from.X, to.Y - from.Y);
        var steps = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(dx * dx + dy * dy) / (SquareSize / 2f)));
        for (var i = 1; i <= steps; i++)
        {
            var (x, y) = SquareOf(from.X + dx * i / steps, from.Y + dy * i / steps);
            if (!IsClear(x, y, 1))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Marks the square around a place as impassable, where something stands in the water that the depths do not show
    /// </summary>
    public void Block(float x, float y)
    {
        var square = SquareOf(x, y);
        this[square.X, square.Y] = 0;
    }
}
