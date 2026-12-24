using System.Diagnostics;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// How long the latest passes of a loop took, about a minute of them.
/// Written by the loop, read by whoever wants to show it.
/// </summary>
/// <param name="dueMilliseconds">Time from one pass to the next</param>
public sealed class PassTimes(int dueMilliseconds)
{
    private readonly float[] _latest = new float[60_000 / dueMilliseconds];
    private int _count;

    /// <summary>Notes a pass that ends now</summary>
    /// <param name="started">Timestamp of its start</param>
    public void AddSince(long started) => Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);

    /// <summary>Notes how long a pass took</summary>
    public void Add(double milliseconds)
    {
        _latest[_count % _latest.Length] = (float)milliseconds;
        _count = _count == int.MaxValue ? _latest.Length : _count + 1;
    }

    private ReadOnlySpan<float> Latest => _latest.AsSpan(0, Math.Min(_count, _latest.Length));

    /// <summary>Average in milliseconds</summary>
    public double Mean
    {
        get
        {
            var sum = 0.0;
            var latest = Latest;
            foreach (var time in latest)
                sum += time;
            return latest.IsEmpty ? 0 : sum / latest.Length;
        }
    }

    /// <summary>The longest one in milliseconds</summary>
    public double Worst
    {
        get
        {
            var worst = 0f;
            foreach (var time in Latest)
                worst = Math.Max(worst, time);
            return worst;
        }
    }

    /// <summary>How many took longer than the time there is for one</summary>
    public int Late
    {
        get
        {
            var late = 0;
            foreach (var time in Latest)
            {
                if (time > dueMilliseconds)
                    late++;
            }

            return late;
        }
    }
}
