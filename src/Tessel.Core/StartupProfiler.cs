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
    double? TimeToFirstTelemetryMs,
    double? ProcessWallMs = null)
{
    /// <summary>
    /// Formats the timing breakdown as compact JSON without reflection serialization overhead.
    /// </summary>
    public string ToJson()
    {
        static string Fmt(double? v) => v.HasValue
            ? v.Value.ToString("0.00", CultureInfo.InvariantCulture)
            : "null";

        if (ProcessWallMs.HasValue)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{{\"appInitMs\":{Fmt(AppInitMs)},\"windowCreatedMs\":{Fmt(WindowCreatedMs)},\"windowShownMs\":{Fmt(WindowShownMs)},\"timeToFirstFrameMs\":{Fmt(TimeToFirstFrameMs)},\"timeToFirstTelemetryMs\":{Fmt(TimeToFirstTelemetryMs)},\"processWallMs\":{Fmt(ProcessWallMs)}}}");
        }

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
    private const string NewInstanceFlag = "--new-instance";
    private const string MockSnapshotFlag = "--mock-snapshot";

    private static long _processMainTs;
    private static long _appInitTs;
    private static long _windowCreatedTs;
    private static long _windowShownTs;
    private static long _firstFrameTs;
    private static long _firstTelemetryTs;
    private static long _osProcessWallMsBits;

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
        Volatile.Write(ref _osProcessWallMsBits, 0);
    }

    public static void MarkAppInitialized() => RecordOnce(ref _appInitTs);
    public static void MarkWindowCreated() => RecordOnce(ref _windowCreatedTs);
    public static void MarkWindowShown() => RecordOnce(ref _windowShownTs);
    public static void MarkFirstFrameRendered() => RecordOnce(ref _firstFrameTs);
    public static void MarkFirstTelemetryApplied() => RecordOnce(ref _firstTelemetryTs);

    /// <summary>
    /// Records the observed OS process wall-clock duration from process creation to benchmark completion.
    /// </summary>
    public static void RecordProcessWallMs(double wallMs)
    {
        if (double.IsFinite(wallMs) && wallMs >= 0.0)
        {
            Volatile.Write(ref _osProcessWallMsBits, BitConverter.DoubleToInt64Bits(wallMs));
        }
    }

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

        long wallBits = Volatile.Read(ref _osProcessWallMsBits);
        double? wallMs = wallBits != 0 ? BitConverter.Int64BitsToDouble(wallBits) : null;

        return new StartupTimingReport(
            ElapsedMs(start, Volatile.Read(ref _appInitTs)),
            ElapsedMs(start, Volatile.Read(ref _windowCreatedTs)),
            ElapsedMs(start, Volatile.Read(ref _windowShownTs)),
            ElapsedMs(start, Volatile.Read(ref _firstFrameTs)),
            ElapsedMs(start, Volatile.Read(ref _firstTelemetryTs)),
            wallMs);
    }

    /// <summary>
    /// Returns <see langword="true"/> when CLI arguments request bypassing single-instance forwarding
    /// (for isolated benchmarks, mock snapshots, or explicit multi-window launches).
    /// </summary>
    public static bool ShouldBypassSingleInstance(IReadOnlyList<string>? args)
    {
        if (args is null || args.Count == 0)
        {
            return false;
        }

        if (TryParseBenchmarkArgument(args, out _))
        {
            return true;
        }

        for (int i = 0; i < args.Count; i++)
        {
            string? arg = args[i];
            if (string.IsNullOrWhiteSpace(arg)) continue;

            if (arg.Equals(NewInstanceFlag, StringComparison.OrdinalIgnoreCase) ||
                arg.Equals(MockSnapshotFlag, StringComparison.OrdinalIgnoreCase) ||
                arg.StartsWith($"{MockSnapshotFlag}=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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
