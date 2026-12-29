namespace AAEmu.Game.Models.Game.Indun;

/// <summary>
/// Remembers whose visit to a dungeon has been counted, no visit counts before the first monster is hurt
/// </summary>
public class DungeonVisits
{
    private readonly Lock _lock = new();
    private readonly HashSet<uint> _counted = [];
    private volatile bool _hasBegun;

    /// <summary>
    /// Marks the dungeon as begun
    /// </summary>
    /// <returns>True for the first call only</returns>
    public bool Begin()
    {
        if (_hasBegun)
            return false;

        lock (_lock)
        {
            if (_hasBegun)
                return false;
            _hasBegun = true;
            return true;
        }
    }

    /// <summary>
    /// Counts the visit of a player who is inside
    /// </summary>
    /// <returns>True when the visit has to be charged now</returns>
    public bool Count(uint characterId)
    {
        lock (_lock)
        {
            return _hasBegun && _counted.Add(characterId);
        }
    }

    /// <summary>
    /// Players whose visit is counted may come back for free
    /// </summary>
    public bool HasCounted(uint characterId)
    {
        lock (_lock)
        {
            return _counted.Contains(characterId);
        }
    }
}
