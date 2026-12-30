using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// On-demand per-process telemetry provider using NtQuerySystemInformation(5),
/// PROCESS_QUERY_LIMITED_INFORMATION (GetProcessIoCounters + NtQueryInformationProcess),
/// and batch GPU Engine PDH reads.
/// </summary>
public sealed class ProcessTelemetryProvider : IProcessTelemetryProvider
{
    private const int SystemProcessInformationClass = 5;
    private const int ProcessBasicInformationClass = 0;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint StatusInfoLengthMismatch = 0xC0000004;
    private const int InitialPrimeDelayMs = 180;

    private static readonly Regex PidRegex = new(@"^pid_(\d+)_", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex LuidRegex = new(@"(luid_0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _sync = new();
    private readonly Dictionary<int, ProcessBaselineState> _baselines = new();
    private readonly Dictionary<string, CounterSample> _prevGpuSamples = new(StringComparer.OrdinalIgnoreCase);

    private volatile PerformanceCounterCategory? _gpuEngineCategory;
    private int _gpuCategoryInitStarted;
    private HashSet<string> _npuLuids = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastSampleUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastNpuCheckUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public ProcessTelemetryProvider()
    {
        // Defer GPU Engine PDH initialization until the user actually opens the on-demand Process Picker
    }

    /// <summary>
    /// Samples all running processes progressively in &lt;= 50 ms from a single kernel snapshot
    /// without blocking on a prime sleep or a 746 ms Perflib category scan; CPU % and Disk I/O deltas
    /// populate on the immediate follow-up tick while per-PID GPU % initializes asynchronously.
    /// </summary>
    public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureGpuCategoryWarmupStarted();
        return Task.Run(() => SampleAllInternal(ct), ct);
    }

    /// <summary>
    /// Samples a single process by PID, validating <c>(Pid, CreateTimeUtc)</c> against PID reuse
    /// and returning <c>lastKnown with { IsExited = true }</c> when the process has terminated.
    /// </summary>
    public async Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        EnsureGpuCategoryWarmupStarted();

        bool needsPrime;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            bool baselinesFresh = _baselines.Count > 0 &&
                                  (DateTimeOffset.UtcNow - _lastSampleUtc).TotalSeconds <= 15.0;
            needsPrime = !baselinesFresh;
        }

        if (needsPrime)
        {
            // Avoid clearing baselines or sleeping if the inspected PID has already exited
            bool targetAlive = await Task.Run(() => IsProcessAliveInternal(pid, lastKnown), ct).ConfigureAwait(false);
            if (!targetAlive)
            {
                return lastKnown is not null ? lastKnown with { IsExited = true } : null;
            }

            await Task.Run(() => PrimeBaselineSnapshot(ct), ct).ConfigureAwait(false);
            await Task.Delay(InitialPrimeDelayMs, ct).ConfigureAwait(false);
        }

        return await Task.Run(() => SampleSingleInternal(pid, lastKnown, ct), ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _baselines.Clear();
            _prevGpuSamples.Clear();
        }
    }

    private void EnsureGpuCategoryWarmupStarted()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _gpuCategoryInitStarted, 1, 0) != 0) return;

        // Initialize GPU Engine directly off the critical path without calling PerformanceCounterCategory.Exists()
        _ = Task.Run(() =>
        {
            if (_disposed) return;
            try
            {
                var cat = new PerformanceCounterCategory("GPU Engine");
                InstanceDataCollectionCollection data = cat.ReadCategory();
                if (!data.Contains("Utilization Percentage"))
                {
                    return;
                }

                InstanceDataCollection? col = data["Utilization Percentage"];
                if (col is null)
                {
                    return;
                }

                lock (_sync)
                {
                    if (_disposed) return;
                    _prevGpuSamples.Clear();
                    foreach (InstanceData item in col.Values)
                    {
                        _prevGpuSamples[item.InstanceName] = item.Sample;
                    }
                    _gpuEngineCategory = cat;
                }
            }
            catch
            {
                _gpuEngineCategory = null;
            }
        });
    }

    private void PrimeBaselineSnapshot(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
            RefreshNpuLuidsIfNeeded(nowUtc);

            List<RawProcessEntry> rawProcesses = QuerySystemProcesses();
            _baselines.Clear();

            foreach (RawProcessEntry entry in rawProcesses)
            {
                // Reuse kernel SYSTEM_PROCESS_INFORMATION I/O transfer counts to avoid 300+ OpenProcess syscalls
                long? ioBytes = entry.SystemIoBytes;
                _baselines[entry.Pid] = new ProcessBaselineState(
                    CreateTimeUtc: entry.CreateTimeUtc,
                    TotalCpu100ns: entry.KernelTime100ns + entry.UserTime100ns,
                    IoBytes: ioBytes,
                    TimestampUtc: nowUtc);
            }

            _lastSampleUtc = nowUtc;
        }
    }

    private IReadOnlyList<ProcessMetricsSnapshot> SampleAllInternal(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
            RefreshNpuLuidsIfNeeded(nowUtc);

            List<RawProcessEntry> rawProcesses = QuerySystemProcesses();
            Dictionary<int, double> gpuByPid = SampleGpuUtilizationByPid();

            int logicalCount = Math.Max(1, Environment.ProcessorCount);
            var snapshots = new List<ProcessMetricsSnapshot>(rawProcesses.Count);
            var seenPids = new HashSet<int>(rawProcesses.Count);

            foreach (RawProcessEntry entry in rawProcesses)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                seenPids.Add(entry.Pid);
                snapshots.Add(BuildSnapshotAndUpdateBaseline(entry, nowUtc, logicalCount, gpuByPid));
            }

            // Prune exited processes from baseline dictionary
            foreach (int existingPid in _baselines.Keys.Where(id => !seenPids.Contains(id)).ToList())
            {
                _baselines.Remove(existingPid);
            }

            _lastSampleUtc = nowUtc;
            return snapshots;
        }
    }

    private ProcessMetricsSnapshot? SampleSingleInternal(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
            RefreshNpuLuidsIfNeeded(nowUtc);

            List<RawProcessEntry> rawProcesses = QuerySystemProcesses();
            RawProcessEntry? match = rawProcesses.FirstOrDefault(p => p.Pid == pid);

            if (match is null || IsPidReused(lastKnown, match.CreateTimeUtc))
            {
                _baselines.Remove(pid);
                return lastKnown is not null ? lastKnown with { IsExited = true } : null;
            }

            Dictionary<int, double> gpuByPid = SampleGpuUtilizationByPid();
            int logicalCount = Math.Max(1, Environment.ProcessorCount);

            ProcessMetricsSnapshot snapshot = BuildSnapshotAndUpdateBaseline(match, nowUtc, logicalCount, gpuByPid, queryHandleFallback: true);
            _lastSampleUtc = nowUtc;
            return snapshot;
        }
    }

    private ProcessMetricsSnapshot BuildSnapshotAndUpdateBaseline(
        RawProcessEntry entry,
        DateTimeOffset nowUtc,
        int logicalCount,
        Dictionary<int, double> gpuByPid,
        bool queryHandleFallback = false)
    {
        long totalCpu100ns = entry.KernelTime100ns + entry.UserTime100ns;
        long? ioBytes = entry.SystemIoBytes;
        int? parentPid = entry.SystemParentPid;
        if (queryHandleFallback && (ioBytes is null || parentPid is null))
        {
            long? handleIo = TryReadProcessIoBytes(entry.Pid, out int? limitedParentPid);
            ioBytes ??= handleIo;
            parentPid ??= limitedParentPid;
        }

        double cpuPercent = 0.0;
        double diskBytesPerSec = 0.0;

        if (_baselines.TryGetValue(entry.Pid, out ProcessBaselineState? prev) &&
            !IsSameCreateTimeMismatch(prev.CreateTimeUtc, entry.CreateTimeUtc))
        {
            long elapsedTicks100ns = (nowUtc - prev.TimestampUtc).Ticks;
            double elapsedSec = (nowUtc - prev.TimestampUtc).TotalSeconds;

            if (elapsedTicks100ns > 0)
            {
                long cpuDelta = Math.Max(0L, totalCpu100ns - prev.TotalCpu100ns);
                cpuPercent = Math.Clamp(
                    (cpuDelta / (double)(elapsedTicks100ns * logicalCount)) * 100.0,
                    0.0,
                    100.0);
            }

            if (elapsedSec > 0.02 && ioBytes is long currIo && prev.IoBytes is long prevIo && currIo >= prevIo)
            {
                diskBytesPerSec = (currIo - prevIo) / elapsedSec;
            }
        }

        _baselines[entry.Pid] = new ProcessBaselineState(
            CreateTimeUtc: entry.CreateTimeUtc,
            TotalCpu100ns: totalCpu100ns,
            IoBytes: ioBytes,
            TimestampUtc: nowUtc);

        double? gpuPercent = gpuByPid.TryGetValue(entry.Pid, out double gpuVal)
            ? Math.Clamp(gpuVal, 0.0, 100.0)
            : null;

        TimeSpan? uptime = entry.CreateTimeUtc is DateTimeOffset created
            ? (nowUtc >= created ? nowUtc - created : TimeSpan.Zero)
            : null;

        return new ProcessMetricsSnapshot(
            Pid: entry.Pid,
            ParentPid: parentPid,
            Name: entry.Name,
            CpuPercent: cpuPercent,
            WorkingSetBytes: entry.WorkingSetBytes,
            PrivateBytes: entry.PrivateBytes,
            DiskBytesPerSec: diskBytesPerSec,
            GpuPercent: gpuPercent,
            ThreadCount: entry.ThreadCount,
            HandleCount: entry.HandleCount,
            Uptime: uptime,
            IsExited: false,
            CreateTimeUtc: entry.CreateTimeUtc);
    }

    private void RefreshNpuLuidsIfNeeded(DateTimeOffset nowUtc)
    {
        if ((nowUtc - _lastNpuCheckUtc).TotalSeconds < 60.0)
        {
            return;
        }

        _lastNpuCheckUtc = nowUtc;
        IReadOnlyList<DxCoreNpuAdapter> npus = DxCoreNpuDetector.DiscoverNpuAdapters();
        _npuLuids = new HashSet<string>(npus.Select(n => n.LuidKey), StringComparer.OrdinalIgnoreCase);
    }

    private Dictionary<int, double> SampleGpuUtilizationByPid()
    {
        var result = new Dictionary<int, double>();
        if (_gpuEngineCategory is null)
        {
            return result;
        }

        try
        {
            InstanceDataCollectionCollection data = _gpuEngineCategory.ReadCategory();
            if (!data.Contains("Utilization Percentage"))
            {
                return result;
            }

            InstanceDataCollection? col = data["Utilization Percentage"];
            if (col is null)
            {
                return result;
            }

            var seenInstances = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (InstanceData item in col.Values)
            {
                string instanceName = item.InstanceName;
                seenInstances.Add(instanceName);

                // Exclude NPU-only LUID instances from GPU utilization
                if (_npuLuids.Count > 0)
                {
                    Match luidMatch = LuidRegex.Match(instanceName);
                    if (luidMatch.Success && _npuLuids.Contains(luidMatch.Groups[1].Value))
                    {
                        _prevGpuSamples[instanceName] = item.Sample;
                        continue;
                    }
                }

                CounterSample current = item.Sample;
                if (_prevGpuSamples.TryGetValue(instanceName, out CounterSample previous))
                {
                    try
                    {
                        float util = CounterSample.Calculate(previous, current);
                        if (float.IsFinite(util) && util >= 0.0f)
                        {
                            Match pidMatch = PidRegex.Match(instanceName);
                            if (pidMatch.Success && int.TryParse(
                                pidMatch.Groups[1].Value,
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out int pid))
                            {
                                result[pid] = result.TryGetValue(pid, out double existing)
                                    ? existing + util
                                    : util;
                            }
                        }
                    }
                    catch
                    {
                        // Ignore transient PDH calculation errors
                    }
                }

                _prevGpuSamples[instanceName] = current;
            }

            // Prune exited GPU engine instances so dictionary stays bounded
            if (_prevGpuSamples.Count > seenInstances.Count + 64)
            {
                foreach (string key in _prevGpuSamples.Keys.Where(k => !seenInstances.Contains(k)).ToList())
                {
                    _prevGpuSamples.Remove(key);
                }
            }
        }
        catch
        {
            result.Clear();
        }

        return result;
    }

    private static List<RawProcessEntry> QuerySystemProcesses()
    {
        var entries = new List<RawProcessEntry>(256);
        int bufferSize = 256 * 1024;
        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);

        try
        {
            uint status = NtQuerySystemInformation(
                SystemProcessInformationClass,
                buffer,
                (uint)bufferSize,
                out uint returnLength);

            int attempts = 0;
            while (status == StatusInfoLengthMismatch && attempts < 4)
            {
                Marshal.FreeHGlobal(buffer);
                bufferSize = Math.Max(bufferSize * 2, (int)returnLength + 64 * 1024);
                buffer = Marshal.AllocHGlobal(bufferSize);
                status = NtQuerySystemInformation(
                    SystemProcessInformationClass,
                    buffer,
                    (uint)bufferSize,
                    out returnLength);
                attempts++;
            }

            if (status != 0)
            {
                return entries;
            }

            int offset = 0;
            while (true)
            {
                IntPtr currentPtr = IntPtr.Add(buffer, offset);
                SYSTEM_PROCESS_INFORMATION info = Marshal.PtrToStructure<SYSTEM_PROCESS_INFORMATION>(currentPtr);

                int pid = unchecked((int)info.UniqueProcessId.ToInt64());
                // Omit Windows PID 0 ("System Idle Process") from process sampling and baselines
                if (pid > 0)
                {
                    string name = ReadImageName(info.ImageName, pid);
                    if (!ProcessQueryEngine.IsSystemIdleProcess(pid, name))
                    {
                        DateTimeOffset? createTimeUtc = info.CreateTime > 0
                            ? TryFromFileTimeUtc(info.CreateTime)
                            : null;

                        long workingSet = checked((long)Math.Min(info.WorkingSetSize.ToUInt64(), long.MaxValue));
                        long privateBytes = checked((long)Math.Min(info.PrivatePageCount.ToUInt64(), long.MaxValue));

                        long rawParent = info.InheritedFromUniqueProcessId.ToInt64();
                        int? systemParentPid = rawParent >= 0 && rawParent <= int.MaxValue
                            ? (int)rawParent
                            : null;

                        long? systemIoBytes = null;
                        if (info.ReadTransferCount >= 0 && info.WriteTransferCount >= 0)
                        {
                            ulong combinedIo = (ulong)info.ReadTransferCount + (ulong)info.WriteTransferCount;
                            systemIoBytes = combinedIo <= long.MaxValue ? (long)combinedIo : long.MaxValue;
                        }

                        entries.Add(new RawProcessEntry(
                            Pid: pid,
                            SystemParentPid: systemParentPid,
                            Name: name,
                            WorkingSetBytes: workingSet,
                            PrivateBytes: privateBytes,
                            ThreadCount: (int)info.NumberOfThreads,
                            HandleCount: (int)info.HandleCount,
                            KernelTime100ns: info.KernelTime,
                            UserTime100ns: info.UserTime,
                            SystemIoBytes: systemIoBytes,
                            CreateTimeUtc: createTimeUtc));
                    }
                }

                if (info.NextEntryOffset == 0)
                {
                    break;
                }

                offset += (int)info.NextEntryOffset;
            }
        }
        catch
        {
            // Return whatever was parsed cleanly
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return entries;
    }

    private static string ReadImageName(UNICODE_STRING unicodeString, int pid)
    {
        if (unicodeString.Length > 0 && unicodeString.Buffer != IntPtr.Zero)
        {
            try
            {
                string? raw = Marshal.PtrToStringUni(unicodeString.Buffer, unicodeString.Length / 2);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    return raw;
                }
            }
            catch
            {
                // Fallback below
            }
        }

        return $"PID {pid}";
    }

    private static long? TryReadProcessIoBytes(int pid, out int? parentPid)
    {
        parentPid = null;
        if (pid <= 0)
        {
            return null;
        }

        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            // Read ParentPid via NtQueryInformationProcess(ProcessBasicInformation)
            int pbiSize = Marshal.SizeOf<PROCESS_BASIC_INFORMATION>();
            if (NtQueryInformationProcess(handle, ProcessBasicInformationClass, out PROCESS_BASIC_INFORMATION pbi, (uint)pbiSize, out _) == 0)
            {
                ulong rawParent = pbi.InheritedFromUniqueProcessId.ToUInt64();
                if (rawParent <= int.MaxValue)
                {
                    parentPid = (int)rawParent;
                }
            }

            // Read disk I/O transfer counters via GetProcessIoCounters
            if (GetProcessIoCounters(handle, out IO_COUNTERS io))
            {
                ulong total = io.ReadTransferCount + io.WriteTransferCount;
                return total <= long.MaxValue ? (long)total : long.MaxValue;
            }

            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
            }
        }
    }

    private static bool IsProcessAliveInternal(int pid, ProcessMetricsSnapshot? lastKnown)
    {
        List<RawProcessEntry> rawProcesses = QuerySystemProcesses();
        RawProcessEntry? match = rawProcesses.FirstOrDefault(p => p.Pid == pid);
        return match is not null && !IsPidReused(lastKnown, match.CreateTimeUtc);
    }

    private static bool IsPidReused(ProcessMetricsSnapshot? lastKnown, DateTimeOffset? currentCreateTimeUtc)
    {
        if (lastKnown?.CreateTimeUtc is DateTimeOffset expected &&
            currentCreateTimeUtc is DateTimeOffset actual)
        {
            return Math.Abs((actual - expected).TotalMilliseconds) > 10.0;
        }

        return false;
    }

    private static bool IsSameCreateTimeMismatch(DateTimeOffset? prev, DateTimeOffset? curr)
    {
        if (prev is DateTimeOffset a && curr is DateTimeOffset b)
        {
            return Math.Abs((a - b).TotalMilliseconds) > 10.0;
        }

        return false;
    }

    private static DateTimeOffset? TryFromFileTimeUtc(long fileTime)
    {
        try
        {
            return DateTimeOffset.FromFileTime(fileTime).ToUniversalTime();
        }
        catch
        {
            return null;
        }
    }

    private sealed record RawProcessEntry(
        int Pid,
        int? SystemParentPid,
        string Name,
        long WorkingSetBytes,
        long PrivateBytes,
        int ThreadCount,
        int HandleCount,
        long KernelTime100ns,
        long UserTime100ns,
        long? SystemIoBytes,
        DateTimeOffset? CreateTimeUtc);

    private sealed record ProcessBaselineState(
        DateTimeOffset? CreateTimeUtc,
        long TotalCpu100ns,
        long? IoBytes,
        DateTimeOffset TimestampUtc);

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_PROCESS_INFORMATION
    {
        public uint NextEntryOffset;
        public uint NumberOfThreads;
        public long WorkingSetPrivateSize;
        public uint HardFaultCount;
        public uint NumberOfThreadsHighWatermark;
        public ulong CycleTime;
        public long CreateTime;
        public long UserTime;
        public long KernelTime;
        public UNICODE_STRING ImageName;
        public int BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
        public uint HandleCount;
        public uint SessionId;
        public UIntPtr UniqueProcessKey;
        public UIntPtr PeakVirtualSize;
        public UIntPtr VirtualSize;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
        public UIntPtr PrivatePageCount;
        public long ReadOperationCount;
        public long WriteOperationCount;
        public long OtherOperationCount;
        public long ReadTransferCount;
        public long WriteTransferCount;
        public long OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public UIntPtr AffinityMask;
        public IntPtr BasePriority;
        public UIntPtr UniqueProcessId;
        public UIntPtr InheritedFromUniqueProcessId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("ntdll.dll")]
    private static extern uint NtQuerySystemInformation(
        int systemInformationClass,
        IntPtr systemInformation,
        uint systemInformationLength,
        out uint returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        out PROCESS_BASIC_INFORMATION processInformation,
        uint processInformationLength,
        out uint returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessIoCounters(
        IntPtr hProcess,
        out IO_COUNTERS lpIoCounters);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
