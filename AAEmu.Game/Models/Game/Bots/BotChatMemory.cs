namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Remembers which lines all bots together used lately, for each table of lines on its own. Half of a table has to
/// be said before one of its lines comes back.
/// </summary>
public class BotChatMemory
{
    private readonly Dictionary<object, (Queue<string> Order, HashSet<string> Lines)> _said = new(ReferenceEqualityComparer.Instance);
    private readonly Lock _lock = new();

    /// <summary>
    /// Whether a line of a table was used lately
    /// </summary>
    /// <param name="line">The line as it stands in the table, so a joke does not come back with another monster in it</param>
    public bool WasUsed(object table, string line)
    {
        lock (_lock)
            return _said.TryGetValue(table, out var said) && said.Lines.Contains(line);
    }

    /// <summary>
    /// Notes that a line of a table was used
    /// </summary>
    /// <param name="tableSize">How many lines the table has</param>
    public void Remember(object table, string line, int tableSize)
    {
        lock (_lock)
        {
            if (!_said.TryGetValue(table, out var said))
                _said[table] = said = (new Queue<string>(), new HashSet<string>(StringComparer.Ordinal));
            if (!said.Lines.Add(line))
                return;

            said.Order.Enqueue(line);
            while (said.Order.Count > tableSize / 2)
                said.Lines.Remove(said.Order.Dequeue());
        }
    }
}
