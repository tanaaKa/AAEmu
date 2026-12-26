using System.Runtime.InteropServices;
using NLog;

namespace AAEmu.Game.Core.Managers.World;

/// <summary>
/// Says in one line what the computer was busy with while the physics threads ran late.
/// They do little work of their own, so all of them late at once means that something else took the processor.
/// </summary>
public static class ServerLoad
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private const long WindowMs = 10_000;

    /// <summary>A single late step now and then is normal</summary>
    private const int MinLateSteps = 10;

    private static readonly object s_lock = new();
    private static long s_windowStart = Environment.TickCount64;
    private static TimeSpan s_cpu = Environment.CpuUsage.TotalTime;
    private static TimeSpan s_gcPause = GC.GetTotalPauseDuration();
    private static (long Idle, long Total) s_system = SystemTimes();
    private static int s_lateSteps;
    private static double s_latestMs;

    /// <summary>
    /// When the physics threads ran late the last time while this server used most of the processor time
    /// </summary>
    public static DateTime LatestBurst { get; private set; }

    /// <summary>
    /// Whether this server uses at least half of what the whole computer uses
    /// </summary>
    /// <param name="busyShare">Share of all processors that anything on the computer used, below 0 when unknown</param>
    public static bool IsServerToBlame(double serverCores, int cores, double busyShare)
    {
        return busyShare < 0 || serverCores * 2 >= busyShare * cores;
    }

    /// <summary>
    /// Called by every physics thread on every step
    /// </summary>
    /// <param name="stepMs">Time since the last step</param>
    /// <param name="isLate">True when that was far too long</param>
    public static void CountStep(double stepMs, bool isLate)
    {
        lock (s_lock)
        {
            if (isLate)
            {
                s_lateSteps++;
                s_latestMs = Math.Max(s_latestMs, stepMs);
            }

            var elapsed = Environment.TickCount64 - s_windowStart;
            if (elapsed < WindowMs)
                return;

            var cpu = Environment.CpuUsage.TotalTime;
            var gcPause = GC.GetTotalPauseDuration();
            var system = SystemTimes();
            if (s_lateSteps >= MinLateSteps)
            {
                var serverCores = (cpu - s_cpu).TotalMilliseconds / elapsed;
                var busyShare = BusyShare(s_system, system);
                Logger.Warn(Describe(s_lateSteps, s_latestMs, serverCores, Environment.ProcessorCount,
                    busyShare, (gcPause - s_gcPause).TotalMilliseconds, ThreadPool.PendingWorkItemCount));
                if (IsServerToBlame(serverCores, Environment.ProcessorCount, busyShare))
                    LatestBurst = DateTime.UtcNow;
            }

            s_windowStart = Environment.TickCount64;
            s_cpu = cpu;
            s_gcPause = gcPause;
            s_system = system;
            s_lateSteps = 0;
            s_latestMs = 0;
        }
    }

    /// <summary>
    /// The line for the log
    /// </summary>
    /// <param name="busyShare">Share of all processors that anything on the computer used, below 0 when unknown</param>
    public static string Describe(int lateSteps, double latestMs, double serverCores, int cores, double busyShare, double gcPauseMs, long waitingJobs)
    {
        var computer = busyShare < 0 ? "" : $" and the whole computer {busyShare * cores:0.0}";
        return FormattableString.Invariant($"Physics ran late {lateSteps} times in {WindowMs / 1000} seconds, up to {latestMs:0} ms per step. ")
               + FormattableString.Invariant($"This server used {serverCores:0.0} of {cores} processors")
               + computer.Replace(',', '.')
               + FormattableString.Invariant($", the garbage collector stopped it for {gcPauseMs:0} ms, {waitingJobs} jobs were waiting");
    }

    /// <summary>
    /// Share of the processors in use between two readings, -1 when there is none
    /// </summary>
    public static double BusyShare((long Idle, long Total) before, (long Idle, long Total) after)
    {
        var total = after.Total - before.Total;
        return before.Total == 0 || total <= 0 ? -1 : Math.Clamp(1.0 - (double)(after.Idle - before.Idle) / total, 0, 1);
    }

    internal static (long Idle, long Total) SystemTimes()
    {
        // The time in the kernel includes the idle time
        return OperatingSystem.IsWindows() && GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user) : default;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);
}
