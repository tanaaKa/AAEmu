namespace AAEmu.Game.Models.Game.NPChar;

/// <summary>
/// The spawners of one world sorted into squares, so that only those near a player have to be looked at.
/// </summary>
public class NpcSpawnerMap
{
    /// <summary>Length of a square in meters</summary>
    public const float CellSize = 256f;

    private readonly Dictionary<(int X, int Y), List<NpcSpawner>> _cells = [];
    private readonly Dictionary<(int X, int Y), NpcSpawner[]> _inReach = [];
    private readonly int _farthest;

    /// <summary>All spawners that have a place in the world</summary>
    public IEnumerable<NpcSpawner> All => _cells.Values.SelectMany(inCell => inCell);

    public NpcSpawnerMap(IEnumerable<NpcSpawner> spawners)
    {
        var reach = 0f;
        foreach (var spawner in spawners)
        {
            if (spawner?.Template == null || spawner.Position == null)
                continue;

            var cell = CellOf(spawner.Position.X, spawner.Position.Y);
            if (!_cells.TryGetValue(cell, out var inCell))
                _cells[cell] = inCell = [];
            inCell.Add(spawner);
            reach = MathF.Max(reach, spawner.PlayerReach);
        }

        _farthest = (int)MathF.Ceiling(reach / CellSize);
    }

    public static (int X, int Y) CellOf(float x, float y)
    {
        return ((int)MathF.Floor(x / CellSize), (int)MathF.Floor(y / CellSize));
    }

    /// <summary>
    /// All spawners that a player somewhere in one of the squares may have woken up, each of them once
    /// </summary>
    public IReadOnlyCollection<NpcSpawner> Near(IEnumerable<(int X, int Y)> playerCells)
    {
        var near = new HashSet<NpcSpawner>();
        lock (_inReach)
        {
            foreach (var cell in playerCells)
                near.UnionWith(InReachOf(cell));
        }

        return near;
    }

    private NpcSpawner[] InReachOf((int X, int Y) cell)
    {
        if (_inReach.TryGetValue(cell, out var known))
            return known;

        var left = cell.X * CellSize;
        var bottom = cell.Y * CellSize;
        var found = new List<NpcSpawner>();
        for (var x = cell.X - _farthest; x <= cell.X + _farthest; x++)
        {
            for (var y = cell.Y - _farthest; y <= cell.Y + _farthest; y++)
            {
                if (!_cells.TryGetValue((x, y), out var inCell))
                    continue;

                foreach (var spawner in inCell)
                {
                    var dx = spawner.Position.X - Math.Clamp(spawner.Position.X, left, left + CellSize);
                    var dy = spawner.Position.Y - Math.Clamp(spawner.Position.Y, bottom, bottom + CellSize);
                    if (dx * dx + dy * dy <= spawner.PlayerReach * spawner.PlayerReach)
                        found.Add(spawner);
                }
            }
        }

        return _inReach[cell] = [.. found];
    }
}
