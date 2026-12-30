using System.Diagnostics;
using System.Globalization;
using Tessel.Core;

namespace Tessel.Linux.Telemetry;

/// <summary>
/// Demand-driven read-only Linux <c>/proc</c> process telemetry provider guarding
/// <c>(pid, start_time_ticks)</c> against PID reuse and degrading root-restricted fields cleanly.
/// </summary>
public sealed class LinuxProcessTelemetryProvider : IProcessTelemetryProvider
{
    private readonly record struct PrevProcSample(
        ulong StartTimeTicks,
        ulong CpuTicks,
        ulong IoBytes,
        long SampledTimestamp);

    private readonly object _sync = new();
    private readonly string _procRoot;
    private readonly Func<INvmlProvider?> _nvmlAccessor;
    private readonly double _clkTck;
    private readonly long _pageSize;
    private readonly double _numCpus;
    private Dictionary<int, PrevProcSample> _prev = new();

    public LinuxProcessTelemetryProvider(INvmlProvider? nvml = null)
        : this("/proc", nvml)
    {
    }

    /// <summary>
    /// Creates a process telemetry provider resolving the shared NVML handle lazily on demand.
    /// </summary>
    public LinuxProcessTelemetryProvider(Func<INvmlProvider?> nvmlAccessor)
        : this("/proc", nvmlAccessor)
    {
    }

    /// <summary>
    /// Creates a process telemetry provider rooted at <paramref name="procRoot"/> for deterministic fixture testing.
    /// </summary>
    public LinuxProcessTelemetryProvider(
        string procRoot,
        INvmlProvider? nvml = null,
        double? overrideClkTck = null,
        long? overridePageSize = null,
        int? overrideCpuCount = null)
        : this(procRoot, () => nvml, overrideClkTck, overridePageSize, overrideCpuCount)
    {
    }

    private LinuxProcessTelemetryProvider(
        string procRoot,
        Func<INvmlProvider?> nvmlAccessor,
        double? overrideClkTck = null,
        long? overridePageSize = null,
        int? overrideCpuCount = null)
    {
        _procRoot = procRoot;
        _nvmlAccessor = nvmlAccessor ?? (() => null);
        (double sysClk, long sysPage) = LinuxProcParsers.QueryLinuxSystemUnits();
        _clkTck = overrideClkTck ?? sysClk;
        _pageSize = overridePageSize ?? sysPage;
        _numCpus = Math.Max(1.0, overrideCpuCount ?? Environment.ProcessorCount);
    }

    public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.Run(() => SampleProcessesSync(), ct);
    }

    public Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.Run(() => SampleSingleProcessSync(pid, lastKnown), ct);
    }

    internal IReadOnlyList<ProcessMetricsSnapshot> SampleProcessesSync(double? overrideDeltaSeconds = null)
    {
        lock (_sync)
        {
            double uptimeSec = ReadUptimeSeconds();
            DateTimeOffset bootUtc = DateTimeOffset.UtcNow.AddSeconds(-uptimeSec);
            long nowTs = Stopwatch.GetTimestamp();
            IReadOnlyDictionary<int, double>? gpuByPid = _nvmlAccessor()?.SampleProcessUtilization();

            if (!Directory.Exists(_procRoot))
            {
                return Array.Empty<ProcessMetricsSnapshot>();
            }

            var results = new List<ProcessMetricsSnapshot>();
            var nextPrev = new Dictionary<int, PrevProcSample>();

            IEnumerable<string> dirs;
            try
            {
                dirs = Directory.EnumerateDirectories(_procRoot);
            }
            catch
            {
                return Array.Empty<ProcessMetricsSnapshot>();
            }

            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (!int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) || pid <= 0)
                {
                    continue;
                }

                double? gpuPct = gpuByPid is not null && gpuByPid.TryGetValue(pid, out double g) ? g : null;
                if (TryReadProcess(pid, uptimeSec, bootUtc, nowTs, gpuPct, overrideDeltaSeconds, out ProcessMetricsSnapshot? snap, out PrevProcSample sample) &&
                    snap is not null)
                {
                    nextPrev[pid] = sample;
                    results.Add(snap);
                }
            }

            _prev = nextPrev;
            return results;
        }
    }

    internal ProcessMetricsSnapshot? SampleSingleProcessSync(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        double? overrideDeltaSeconds = null)
    {
        lock (_sync)
        {
            double uptimeSec = ReadUptimeSeconds();
            DateTimeOffset bootUtc = DateTimeOffset.UtcNow.AddSeconds(-uptimeSec);
            long nowTs = Stopwatch.GetTimestamp();

            double? gpuPct = null;
            if (_nvmlAccessor()?.SampleProcessUtilization() is IReadOnlyDictionary<int, double> gpuMap &&
                gpuMap.TryGetValue(pid, out double g))
            {
                gpuPct = g;
            }

            if (TryReadProcess(pid, uptimeSec, bootUtc, nowTs, gpuPct, overrideDeltaSeconds, out ProcessMetricsSnapshot? snap, out PrevProcSample sample) &&
                snap is not null)
            {
                // Detect PID reuse via creation timestamp drift (> 2 seconds)
                if (lastKnown?.CreateTimeUtc is DateTimeOffset prevCt &&
                    snap.CreateTimeUtc is DateTimeOffset curCt &&
                    Math.Abs((curCt - prevCt).TotalSeconds) > 2.0)
                {
                    return lastKnown with { IsExited = true };
                }

                _prev[pid] = sample;
                return snap;
            }

            return lastKnown is not null ? lastKnown with { IsExited = true } : null;
        }
    }

    private bool TryReadProcess(
        int pid,
        double uptimeSec,
        DateTimeOffset bootUtc,
        long nowTs,
        double? gpuPercent,
        double? overrideDeltaSeconds,
        out ProcessMetricsSnapshot? snapshot,
        out PrevProcSample sample)
    {
        snapshot = null;
        sample = default;

        string procDir = Path.Combine(_procRoot, pid.ToString(CultureInfo.InvariantCulture));
        string? statRaw = TryReadText(Path.Combine(procDir, "stat"));
        if (!LinuxProcParsers.TryParseProcStatLine(statRaw, out LinuxProcStatFields fields))
        {
            return false;
        }

        long workingSetBytes = fields.RssPages * _pageSize;
        long privateBytes = ReadPrivateRssBytes(Path.Combine(procDir, "status")) ?? workingSetBytes;
        ulong ioBytes = ReadIoTotalBytes(Path.Combine(procDir, "io"));
        int handleCount = ReadFdCount(Path.Combine(procDir, "fd"));

        ulong totalCpuTicks = fields.UtimeTicks + fields.StimeTicks;
        double cpuPct = 0.0;
        double diskBps = 0.0;

        if (_prev.TryGetValue(pid, out PrevProcSample prev) && prev.StartTimeTicks == fields.StartTimeTicks)
        {
            double dt = overrideDeltaSeconds ?? Math.Max(0.05, Stopwatch.GetElapsedTime(prev.SampledTimestamp, nowTs).TotalSeconds);
            ulong deltaTicks = totalCpuTicks >= prev.CpuTicks ? totalCpuTicks - prev.CpuTicks : 0UL;
            double cpuSec = deltaTicks / _clkTck;
            cpuPct = Math.Clamp((cpuSec / (dt * _numCpus)) * 100.0, 0.0, 100.0);

            ulong deltaIo = ioBytes >= prev.IoBytes ? ioBytes - prev.IoBytes : 0UL;
            diskBps = deltaIo / dt;
        }

        double startSec = fields.StartTimeTicks / _clkTck;
        double procUptimeSec = Math.Max(0.0, uptimeSec - startSec);
        DateTimeOffset createTimeUtc = bootUtc.AddSeconds(startSec);

        snapshot = new ProcessMetricsSnapshot(
            Pid: pid,
            ParentPid: fields.ParentPid,
            Name: fields.Name,
            CpuPercent: cpuPct,
            WorkingSetBytes: workingSetBytes,
            PrivateBytes: privateBytes,
            DiskBytesPerSec: diskBps,
            GpuPercent: gpuPercent,
            ThreadCount: fields.ThreadCount,
            HandleCount: handleCount,
            Uptime: TimeSpan.FromSeconds(procUptimeSec),
            IsExited: false,
            CreateTimeUtc: createTimeUtc);

        sample = new PrevProcSample(fields.StartTimeTicks, totalCpuTicks, ioBytes, nowTs);
        return true;
    }

    private static long? ReadPrivateRssBytes(string statusPath)
    {
        string? raw = TryReadText(statusPath);
        if (string.IsNullOrEmpty(raw)) return null;

        using var reader = new StringReader(raw);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("RssAnon:", StringComparison.Ordinal))
            {
                string[] parts = line["RssAnon:".Length..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long kb))
                {
                    return kb * 1024L;
                }
            }
        }

        return null;
    }

    private static ulong ReadIoTotalBytes(string ioPath)
    {
        string? raw = TryReadText(ioPath);
        if (string.IsNullOrEmpty(raw)) return 0;

        ulong r = 0;
        ulong w = 0;
        using var reader = new StringReader(raw);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("read_bytes:", StringComparison.Ordinal))
            {
                ulong.TryParse(line["read_bytes:".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out r);
            }
            else if (line.StartsWith("write_bytes:", StringComparison.Ordinal))
            {
                ulong.TryParse(line["write_bytes:".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out w);
            }
        }

        return r + w;
    }

    private static int ReadFdCount(string fdDir)
    {
        try
        {
            if (!Directory.Exists(fdDir)) return 0;
            int count = 0;
            foreach (string _ in Directory.EnumerateFileSystemEntries(fdDir))
            {
                count++;
            }
            return count;
        }
        catch
        {
            return 0;
        }
    }

    private double ReadUptimeSeconds()
    {
        string? raw = TryReadText(Path.Combine(_procRoot, "uptime"));
        if (string.IsNullOrWhiteSpace(raw)) return 0.0;
        string[] parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec)
            ? Math.Max(0.0, sec)
            : 0.0;
    }

    private static string? TryReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        // Shared NVML handle lifetime is owned by LinuxTelemetryProvider
    }
}
