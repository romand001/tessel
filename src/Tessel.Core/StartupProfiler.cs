using System.Diagnostics;
using System.Globalization;

namespace Tessel.Core;

/// <summary>
/// Immutable millisecond timing breakdown captured during application startup.
/// </summary>
public sealed record StartupTimingReport(
    double? AppInitMs,
    double? WindowCreatedMs,
    double? WindowShownMs,
    double? TimeToFirstFrameMs,
    double? TimeToFirstTelemetryMs)
{
    /// <summary>
    /// Formats the timing breakdown as compact JSON without reflection serialization overhead.
    /// </summary>
    public string ToJson()
    {
        static string Fmt(double? v) => v.HasValue
            ? v.Value.ToString("0.00", CultureInfo.InvariantCulture)
            : "null";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"appInitMs\":{Fmt(AppInitMs)},\"windowCreatedMs\":{Fmt(WindowCreatedMs)},\"windowShownMs\":{Fmt(WindowShownMs)},\"timeToFirstFrameMs\":{Fmt(TimeToFirstFrameMs)},\"timeToFirstTelemetryMs\":{Fmt(TimeToFirstTelemetryMs)}}}");
    }
}

/// <summary>
/// Zero-allocation monotonic startup profiler measuring process entry through first rendered frame
/// and first live telemetry paint, plus CLI parsing for <c>--benchmark-startup</c>.
/// </summary>
public static class StartupProfiler
{
    private const string BenchmarkFlag = "--benchmark-startup";
    private const string BenchmarkPrefix = "--benchmark-startup=";
    private const string WaitTelemetryFlag = "--wait-telemetry";

    private static long _processMainTs;
    private static long _appInitTs;
    private static long _windowCreatedTs;
    private static long _windowShownTs;
    private static long _firstFrameTs;
    private static long _firstTelemetryTs;

    /// <summary>
    /// Resets all recorded timestamps and establishes the baseline timestamp for process entry.
    /// </summary>
    public static void MarkProcessMain(long? timestamp = null)
    {
        long now = timestamp ?? Stopwatch.GetTimestamp();
        Volatile.Write(ref _processMainTs, now);
        Volatile.Write(ref _appInitTs, 0);
        Volatile.Write(ref _windowCreatedTs, 0);
        Volatile.Write(ref _windowShownTs, 0);
        Volatile.Write(ref _firstFrameTs, 0);
        Volatile.Write(ref _firstTelemetryTs, 0);
    }

    public static void MarkAppInitialized() => RecordOnce(ref _appInitTs);
    public static void MarkWindowCreated() => RecordOnce(ref _windowCreatedTs);
    public static void MarkWindowShown() => RecordOnce(ref _windowShownTs);
    public static void MarkFirstFrameRendered() => RecordOnce(ref _firstFrameTs);
    public static void MarkFirstTelemetryApplied() => RecordOnce(ref _firstTelemetryTs);

    /// <summary>
    /// Returns the elapsed startup timing breakdown relative to <see cref="MarkProcessMain"/>.
    /// </summary>
    public static StartupTimingReport Snapshot()
    {
        long start = Volatile.Read(ref _processMainTs);
        if (start == 0)
        {
            return new StartupTimingReport(null, null, null, null, null);
        }

        return new StartupTimingReport(
            ElapsedMs(start, Volatile.Read(ref _appInitTs)),
            ElapsedMs(start, Volatile.Read(ref _windowCreatedTs)),
            ElapsedMs(start, Volatile.Read(ref _windowShownTs)),
            ElapsedMs(start, Volatile.Read(ref _firstFrameTs)),
            ElapsedMs(start, Volatile.Read(ref _firstTelemetryTs)));
    }

    /// <summary>
    /// Parses <c>--benchmark-startup</c> (and optional <c>=telemetry</c> or <c>--wait-telemetry</c>) CLI flags.
    /// </summary>
    public static bool TryParseBenchmarkArgument(IReadOnlyList<string>? args, out bool waitForTelemetry)
    {
        waitForTelemetry = false;
        if (args is null || args.Count == 0)
        {
            return false;
        }

        bool found = false;
        for (int i = 0; i < args.Count; i++)
        {
            string? arg = args[i];
            if (string.IsNullOrWhiteSpace(arg)) continue;

            if (arg.Equals(BenchmarkFlag, StringComparison.OrdinalIgnoreCase))
            {
                found = true;
            }
            else if (arg.StartsWith(BenchmarkPrefix, StringComparison.OrdinalIgnoreCase))
            {
                found = true;
                string val = arg[BenchmarkPrefix.Length..].Trim();
                if (val.Equals("telemetry", StringComparison.OrdinalIgnoreCase) ||
                    val.Equals("full", StringComparison.OrdinalIgnoreCase))
                {
                    waitForTelemetry = true;
                }
            }
            else if (arg.Equals(WaitTelemetryFlag, StringComparison.OrdinalIgnoreCase))
            {
                waitForTelemetry = true;
            }
        }

        return found;
    }

    private static void RecordOnce(ref long slot)
    {
        if (Volatile.Read(ref _processMainTs) == 0)
        {
            Interlocked.CompareExchange(ref _processMainTs, Stopwatch.GetTimestamp(), 0);
        }

        Interlocked.CompareExchange(ref slot, Stopwatch.GetTimestamp(), 0);
    }

    private static double? ElapsedMs(long start, long end) =>
        end > 0 ? Math.Max(0.0, Stopwatch.GetElapsedTime(start, end).TotalMilliseconds) : null;
}
