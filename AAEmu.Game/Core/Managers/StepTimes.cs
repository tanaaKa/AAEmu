using System.Diagnostics;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// Which steps of a loop its time goes to, minute by minute.
/// Any thread may write, and what is shown is always the last full minute.
/// </summary>
public sealed class StepTimes
{
    private sealed class Entry
    {
        public double Total;
        public double Longest;
        public int Count;
    }

    private static readonly TimeSpan s_period = TimeSpan.FromMinutes(1);

    private readonly object _lock = new();
    private Dictionary<string, Entry> _current = [];
    private volatile Dictionary<string, Entry> _full;
    private long _since = Stopwatch.GetTimestamp();

    /// <summary>Notes how long a step took</summary>
    public void Add(string step, double milliseconds)
    {
        lock (_lock)
        {
            if (Stopwatch.GetElapsedTime(_since) >= s_period)
                Turn();

            if (!_current.TryGetValue(step, out var entry))
                _current[step] = entry = new Entry();
            entry.Total += milliseconds;
            entry.Longest = Math.Max(entry.Longest, milliseconds);
            entry.Count++;
        }
    }

    /// <summary>Ends the minute that is being noted, from then on it is the one that is shown</summary>
    public void Turn()
    {
        lock (_lock)
        {
            _full = _current;
            _current = [];
            _since = Stopwatch.GetTimestamp();
        }
    }

    /// <summary>The steps that took the most time in the last full minute, each with its share and its longest run</summary>
    /// <param name="count">How many to name</param>
    public string Busiest(int count)
    {
        var full = _full;
        if (full == null || full.Count == 0)
            return "not measured yet";

        var all = Math.Max(0.001, full.Values.Sum(entry => entry.Total));
        return string.Join(", ", full.OrderByDescending(pair => pair.Value.Total).Take(count)
            .Select(pair => $"{pair.Key} {pair.Value.Total * 100 / all:0}% (longest {pair.Value.Longest:0} ms)"));
    }

    /// <summary>Total time in milliseconds, longest run and number of runs of every step in the last full minute</summary>
    public IReadOnlyDictionary<string, (double Total, double Longest, int Count)> LastMinute()
    {
        return _full?.ToDictionary(pair => pair.Key, pair => (pair.Value.Total, pair.Value.Longest, pair.Value.Count)) ?? [];
    }
}
