using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Per-drive throughput snapshot from Windows PhysicalDisk counters correlated with Win32_DiskDrive metadata.
/// </summary>
public sealed record NativeStorageDriveSample(
    int? DiskIndex,
    string InstanceName,
    string DisplayName,
    string? Model,
    string? PnpDeviceId,
    double ReadBytesPerSec,
    double WriteBytesPerSec,
    double ActivePercent);

/// <summary>
/// Native Windows telemetry snapshot collected via Win32, NT, PDH, DXCore, and NetworkInterface APIs.
/// </summary>
public sealed record NativeTelemetrySnapshot(
    DateTimeOffset TimestampUtc,
    TimeSpan Uptime,
    int ProcessCount,
    int ThreadCount,
    bool IsElevated,
    string CpuName,
    double CpuTotalLoadPercent,
    double? CpuClockMHz,
    int PhysicalCoreCount,
    int LogicalThreadCount,
    IReadOnlyList<CoreSample> LogicalThreads,
    double? NativeGpuUtilizationPercent,
    double? NativeGpuDedicatedUsedMB,
    double? NativeGpuSharedUsedMB,
    MemoryTelemetry Memory,
    double StorageTotalReadBytesPerSec,
    double StorageTotalWriteBytesPerSec,
    double? StorageMaxActivePercent,
    IReadOnlyList<NativeStorageDriveSample> StorageDrives,
    NetworkTelemetry Network,
    NpuTelemetry Npu,
    BatteryTelemetry Battery);

/// <summary>
/// Collects OS-level CPU, memory, storage, network, NPU, and battery telemetry using native Windows APIs.
/// </summary>
public sealed class NativeWindowsTelemetryProvider : IDisposable
{
    private const int SystemProcessorPerformanceInformationClass = 8;
    private const int RelationProcessorCore = 0;
    private const int ProcessorInformationPowerLevel = 11;
    private const uint StatusInfoLengthMismatch = 0xC0000004;
    private const int AdapterSwitchHysteresisTicks = 3;

    private static readonly Regex DiskIndexRegex = new(@"^(\d+)\b", RegexOptions.Compiled);
    private static readonly Regex LuidRegex = new(@"(luid_0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly string[] VirtualAdapterKeywords =
    [
        "hyper-v",
        "vethernet",
        "wsl",
        "virtualbox",
        "vmware",
        "tap-windows",
        "wintun",
        "wireguard",
        "openvpn",
        "zerotier",
        "tailscale",
        "bluetooth",
        "km-test",
        "teredo",
        "isatap",
        "6to4",
        "kernel debug",
        "pangp",
        "cisco anyconnect",
        "virtual"
    ];

    private readonly object _sync = new();
    private readonly string _cpuName;
    private readonly int _physicalCoreCount;
    private readonly bool _isElevated;
    private volatile IReadOnlyDictionary<int, DiskDriveMetadata> _diskMetadata = new Dictionary<int, DiskDriveMetadata>();

    private CpuProcessorTimes[]? _prevCpuTimes;
    private DateTimeOffset _cpuBaselineTimestampUtc;
    private int _backgroundWarmupStarted;

    private readonly Dictionary<string, CounterSample> _prevDiskSamples = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CounterSample> _prevNpuSamples = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CounterSample> _prevGpuEngineSamples = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, AdapterTrafficState> _adapterStates = new(StringComparer.OrdinalIgnoreCase);
    private string? _activeAdapterId;
    private string? _pendingAdapterId;
    private int _pendingAdapterTicks;

    private IReadOnlyList<DxCoreNpuAdapter>? _cachedDxCoreNpus;
    private DateTimeOffset _lastDxCoreDiscoveryUtc = DateTimeOffset.MinValue;

    private volatile PerformanceCounterCategory? _physicalDiskCategory;
    private volatile PerformanceCounterCategory? _gpuEngineCategory;
    private volatile PerformanceCounterCategory? _gpuAdapterMemoryCategory;
    private volatile PerformanceCounterCategory? _dedicatedNpuCategory;
    private volatile string? _dedicatedNpuCounterName;
    private volatile bool _externalGpuUtilAvailable;
    private int _prePrimeStarted;

    private bool _disposed;

    public NativeWindowsTelemetryProvider()
    {
        // Keep construction sub-millisecond: defer WMI (Win32_DiskDrive) and direct PDH warmup off constructor
        _isElevated = CheckIsElevated();
        _cpuName = ReadCpuName();
        _physicalCoreCount = ReadPhysicalCoreCount();
    }

    /// <summary>
    /// Hints whether an external hardware sensor backend (such as <c>TesselSensorService</c> or LHM)
    /// already provides GPU utilization so redundant <c>GPU Engine</c> PDH reads can be skipped.
    /// </summary>
    public void SetExternalGpuUtilizationAvailable(bool available) => _externalGpuUtilAvailable = available;

    /// <summary>
    /// Starts fast zero-dependency CPU &amp; network baseline priming asynchronously during app startup
    /// so the 80 ms CPU delta window elapses while WPF paints the first window frame (0 ms first-sample sleep),
    /// while keeping heavier WMI (<c>System.Management</c>) and PDH assemblies deferred until post-paint.
    /// </summary>
    public void PrePrimeFastBaselines()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _prePrimeStarted, 1, 0) != 0) return;

        _ = Task.Run(() =>
        {
            lock (_sync)
            {
                if (_disposed || _prevCpuTimes is not null) return;
                PrimeFastBaselinesLocked();
            }
        });
    }

    /// <summary>
    /// Samples all native Windows telemetry metrics asynchronously without blocking the UI thread.
    /// </summary>
    public async Task<NativeTelemetrySnapshot> SampleAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        // Kick off WMI disk metadata and single-pass PDH category discovery in parallel on background threads
        EnsureBackgroundWarmupStarted();

        // Prime fast CPU & network baselines on first sample without waiting on slow WMI/PDH startup
        bool needsPrimeDelay;
        lock (_sync)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(NativeWindowsTelemetryProvider));
            }

            if (_prevCpuTimes is null)
            {
                PrimeFastBaselinesLocked();
            }

            needsPrimeDelay = _prevCpuTimes is null ||
                              (DateTimeOffset.UtcNow - _cpuBaselineTimestampUtc).TotalMilliseconds < 60.0;
        }

        if (needsPrimeDelay)
        {
            await Task.Delay(80, ct).ConfigureAwait(false);
        }

        return await Task.Run(() => SampleInternal(ct), ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _prevDiskSamples.Clear();
            _prevNpuSamples.Clear();
            _prevGpuEngineSamples.Clear();
            _adapterStates.Clear();
        }
    }

    private NativeTelemetrySnapshot SampleInternal(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(NativeWindowsTelemetryProvider));
            }

            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
            TimeSpan uptime = TimeSpan.FromMilliseconds(Math.Max(0L, Environment.TickCount64));

            (double totalCpuLoad, IReadOnlyList<CoreSample> logicalThreads, double? avgClockMHz) = SampleCpu();
            (MemoryTelemetry memory, int processCount, int threadCount) = SampleMemoryAndCounts();
            (double totalRead, double totalWrite, double? maxActive, IReadOnlyList<NativeStorageDriveSample> drives) = SampleStorage();
            NetworkTelemetry network = SampleNetwork(nowUtc);
            (NpuTelemetry npu, double? nativeGpuUtil, double? nativeGpuDedMB, double? nativeGpuSharedMB) = SampleNpuAndGpuFallback(nowUtc);
            BatteryTelemetry battery = SampleBatteryFallback();

            return new NativeTelemetrySnapshot(
                TimestampUtc: nowUtc,
                Uptime: uptime,
                ProcessCount: processCount,
                ThreadCount: threadCount,
                IsElevated: _isElevated,
                CpuName: _cpuName,
                CpuTotalLoadPercent: totalCpuLoad,
                CpuClockMHz: avgClockMHz,
                PhysicalCoreCount: _physicalCoreCount,
                LogicalThreadCount: logicalThreads.Count,
                LogicalThreads: logicalThreads,
                NativeGpuUtilizationPercent: nativeGpuUtil,
                NativeGpuDedicatedUsedMB: nativeGpuDedMB,
                NativeGpuSharedUsedMB: nativeGpuSharedMB,
                Memory: memory,
                StorageTotalReadBytesPerSec: totalRead,
                StorageTotalWriteBytesPerSec: totalWrite,
                StorageMaxActivePercent: maxActive,
                StorageDrives: drives,
                Network: network,
                Npu: npu,
                Battery: battery);
        }
    }

    private void EnsureBackgroundWarmupStarted()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _backgroundWarmupStarted, 1, 0) != 0) return;

        // Run WMI disk metadata discovery and PDH Perflib category enumeration concurrently in background
        _ = Task.Run(() =>
        {
            if (_disposed) return;
            _diskMetadata = LoadDiskDriveMetadata();
        });

        _ = Task.Run(() =>
        {
            if (_disposed) return;
            TryInitializeCategories();
            PrimeCounterCategoryBaselines();
        });
    }

    private void PrimeFastBaselinesLocked()
    {
        try
        {
            _prevCpuTimes = QueryProcessorPerformanceInformation();
            _cpuBaselineTimestampUtc = DateTimeOffset.UtcNow;
        }
        catch
        {
            _prevCpuTimes = null;
        }

        try
        {
            SampleNetwork(DateTimeOffset.UtcNow);
        }
        catch
        {
            // Ignore baseline errors
        }
    }

    private void PrimeCounterCategoryBaselines()
    {
        // PhysicalDisk is already seeded inside TryInitializeCategories(); only seed NPU if present.
        // GPU Engine PDH is lazily read on demand when needed (skipped when LHM/service supplies GPU load and no NPU LUIDs exist).
        PerformanceCounterCategory? npuCat = _dedicatedNpuCategory;
        string? npuCounter = _dedicatedNpuCounterName;

        InstanceDataCollectionCollection? npuData = null;
        try { if (npuCat is not null && npuCounter is not null) npuData = npuCat.ReadCategory(); } catch { }

        lock (_sync)
        {
            if (_disposed) return;
            if (npuData is not null && npuCounter is not null && _prevNpuSamples.Count == 0)
            {
                SeedCounterSamples(npuData, _prevNpuSamples, [npuCounter]);
            }
        }
    }

    private void TryInitializeCategories()
    {
        // Open performance counter categories directly without calling GetCategories() or Exists()
        // (avoids scanning all 212+ Windows Perflib categories for 600-965 ms at startup).
        try
        {
            var disk = new PerformanceCounterCategory("PhysicalDisk");
            InstanceDataCollectionCollection diskData = disk.ReadCategory();
            lock (_sync)
            {
                if (!_disposed && _prevDiskSamples.Count == 0)
                {
                    SeedCounterSamples(diskData, _prevDiskSamples, ["Disk Read Bytes/sec", "Disk Write Bytes/sec", "% Disk Time"]);
                }
            }
            _physicalDiskCategory = disk;
        }
        catch
        {
            _physicalDiskCategory = null;
        }

        // Probe dedicated NPU categories directly without full Perflib enumeration
        try
        {
            foreach (string categoryName in new[] { "NPU Engine", "NPU" })
            {
                try
                {
                    var cat = new PerformanceCounterCategory(categoryName);
                    string? counterName = FindUtilizationCounterName(cat);
                    if (counterName is not null)
                    {
                        _dedicatedNpuCategory = cat;
                        _dedicatedNpuCounterName = counterName;
                        break;
                    }
                }
                catch
                {
                    // Category absent on hosts without dedicated NPU counters
                }
            }
        }
        catch
        {
            _dedicatedNpuCategory = null;
            _dedicatedNpuCounterName = null;
        }

        // Assign GPU fallback categories directly; ReadCategory handles missing categories defensively
        _gpuAdapterMemoryCategory = new PerformanceCounterCategory("GPU Adapter Memory");
        _gpuEngineCategory = new PerformanceCounterCategory("GPU Engine");
    }

    private (double TotalLoad, IReadOnlyList<CoreSample> LogicalThreads, double? AvgClockMHz) SampleCpu()
    {
        CpuProcessorTimes[]? current = QueryProcessorPerformanceInformation();
        double?[] clocks = QueryProcessorClocksMHz(current?.Length ?? Environment.ProcessorCount);

        if (current is null || current.Length == 0)
        {
            int fallbackCount = Math.Max(1, Environment.ProcessorCount);
            var emptyThreads = new CoreSample[fallbackCount];
            for (int i = 0; i < fallbackCount; i++)
            {
                emptyThreads[i] = new CoreSample(i, $"T{i}", 0.0, GetAt(clocks, i), null);
            }

            return (0.0, emptyThreads, AverageFinite(clocks));
        }

        CpuProcessorTimes[]? previous = _prevCpuTimes;
        _prevCpuTimes = current;
        _cpuBaselineTimestampUtc = DateTimeOffset.UtcNow;

        var threads = new CoreSample[current.Length];
        double totalBusyDelta = 0.0;
        double totalTimeDelta = 0.0;

        for (int i = 0; i < current.Length; i++)
        {
            double load = 0.0;
            if (previous is not null && i < previous.Length)
            {
                long idleDelta = current[i].IdleTime - previous[i].IdleTime;
                long kernelDelta = current[i].KernelTime - previous[i].KernelTime;
                long userDelta = current[i].UserTime - previous[i].UserTime;

                // KernelTime includes IdleTime on Windows
                long busyDelta = Math.Max(0L, (kernelDelta - idleDelta) + userDelta);
                long totalDelta = Math.Max(0L, kernelDelta + userDelta);

                if (totalDelta > 0)
                {
                    load = Math.Clamp((busyDelta / (double)totalDelta) * 100.0, 0.0, 100.0);
                    totalBusyDelta += busyDelta;
                    totalTimeDelta += totalDelta;
                }
            }

            threads[i] = new CoreSample(i, $"T{i}", load, GetAt(clocks, i), null);
        }

        double totalLoad = totalTimeDelta > 0
            ? Math.Clamp((totalBusyDelta / totalTimeDelta) * 100.0, 0.0, 100.0)
            : 0.0;

        return (totalLoad, threads, AverageFinite(clocks));
    }

    private static (MemoryTelemetry Memory, int ProcessCount, int ThreadCount) SampleMemoryAndCounts()
    {
        double totalGB = 0.0;
        double availableGB = 0.0;
        double usedGB = 0.0;
        double usedPercent = 0.0;

        try
        {
            var memStatus = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref memStatus) && memStatus.ullTotalPhys > 0)
            {
                const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
                totalGB = memStatus.ullTotalPhys / bytesPerGb;
                availableGB = memStatus.ullAvailPhys / bytesPerGb;
                usedGB = Math.Max(0.0, totalGB - availableGB);
                usedPercent = Math.Clamp((usedGB / totalGB) * 100.0, 0.0, 100.0);
            }
        }
        catch
        {
            // Keep default zeroes on failure
        }

        double? committedGB = null;
        double? commitLimitGB = null;
        double? cachedGB = null;
        int processCount = 0;
        int threadCount = 0;

        try
        {
            var perfInfo = new PERFORMANCE_INFORMATION { cb = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>() };
            if (GetPerformanceInfo(out perfInfo, perfInfo.cb))
            {
                const double bytesPerGb = 1024.0 * 1024.0 * 1024.0;
                double pageSize = perfInfo.PageSize.ToUInt64();
                if (pageSize > 0)
                {
                    committedGB = (perfInfo.CommitTotal.ToUInt64() * pageSize) / bytesPerGb;
                    commitLimitGB = (perfInfo.CommitLimit.ToUInt64() * pageSize) / bytesPerGb;
                    cachedGB = (perfInfo.SystemCache.ToUInt64() * pageSize) / bytesPerGb;
                }

                processCount = (int)perfInfo.ProcessCount;
                threadCount = (int)perfInfo.ThreadCount;
            }
        }
        catch
        {
            // Optional performance info fields remain null
        }

        if (processCount == 0)
        {
            try
            {
                processCount = Process.GetProcesses().Length;
            }
            catch
            {
                // Ignore
            }
        }

        var memory = new MemoryTelemetry(
            UsedGB: usedGB,
            TotalGB: totalGB,
            AvailableGB: availableGB,
            CommittedGB: committedGB,
            CommitLimitGB: commitLimitGB,
            CachedGB: cachedGB,
            UsedPercent: usedPercent);

        return (memory, processCount, threadCount);
    }

    private (double TotalRead, double TotalWrite, double? MaxActive, IReadOnlyList<NativeStorageDriveSample> Drives) SampleStorage()
    {
        if (_physicalDiskCategory is null)
        {
            return (0.0, 0.0, null, Array.Empty<NativeStorageDriveSample>());
        }

        try
        {
                InstanceDataCollectionCollection data = _physicalDiskCategory.ReadCategory();
                Dictionary<string, double> reads = CalculateRates(data, "Disk Read Bytes/sec", _prevDiskSamples, pruneCounterStale: true);
                Dictionary<string, double> writes = CalculateRates(data, "Disk Write Bytes/sec", _prevDiskSamples, pruneCounterStale: true);
                Dictionary<string, double> active = CalculateRates(data, "% Disk Time", _prevDiskSamples, pruneCounterStale: true);

            var instanceNames = new HashSet<string>(reads.Keys, StringComparer.OrdinalIgnoreCase);
            instanceNames.UnionWith(writes.Keys);
            instanceNames.UnionWith(active.Keys);

            var drives = new List<NativeStorageDriveSample>();
            double sumRead = 0.0;
            double sumWrite = 0.0;
            double? maxActive = null;

            foreach (string instanceName in instanceNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            {
                if (instanceName.Equals("_Total", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                double r = Math.Max(0.0, reads.GetValueOrDefault(instanceName));
                double w = Math.Max(0.0, writes.GetValueOrDefault(instanceName));
                double a = Math.Clamp(active.GetValueOrDefault(instanceName), 0.0, 100.0);

                sumRead += r;
                sumWrite += w;
                maxActive = maxActive is null ? a : Math.Max(maxActive.Value, a);

                int? diskIdx = ParseDiskIndex(instanceName);
                DiskDriveMetadata? meta = diskIdx is int idx && _diskMetadata.TryGetValue(idx, out DiskDriveMetadata? found)
                    ? found
                    : null;

                string displayName = meta is not null && !string.IsNullOrWhiteSpace(meta.Model)
                    ? $"{instanceName} ({meta.Model})"
                    : instanceName;

                drives.Add(new NativeStorageDriveSample(
                    DiskIndex: diskIdx,
                    InstanceName: instanceName,
                    DisplayName: displayName,
                    Model: meta?.Model,
                    PnpDeviceId: meta?.PnpDeviceId,
                    ReadBytesPerSec: r,
                    WriteBytesPerSec: w,
                    ActivePercent: a));
            }

            if (drives.Count == 0 && reads.TryGetValue("_Total", out double totalR))
            {
                sumRead = Math.Max(0.0, totalR);
                sumWrite = Math.Max(0.0, writes.GetValueOrDefault("_Total"));
                if (active.TryGetValue("_Total", out double totalA))
                {
                    maxActive = Math.Clamp(totalA, 0.0, 100.0);
                }
            }

            return (sumRead, sumWrite, maxActive, drives);
        }
        catch
        {
            return (0.0, 0.0, null, Array.Empty<NativeStorageDriveSample>());
        }
    }

    private NetworkTelemetry SampleNetwork(DateTimeOffset nowUtc)
    {
        NetworkInterface[] interfaces;
        try
        {
            interfaces = NetworkInterface.GetAllNetworkInterfaces();
        }
        catch
        {
            return new NetworkTelemetry("Unavailable", 0.0, 0.0, null, false);
        }

        var physicalUp = new List<AdapterMeasurement>();
        var virtualUp = new List<AdapterMeasurement>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (NetworkInterface nic in interfaces)
        {
            try
            {
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(nic.Id))
                {
                    continue;
                }

                seenIds.Add(nic.Id);

                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                IPInterfaceStatistics stats = nic.GetIPStatistics();
                long rx = Math.Max(0L, stats.BytesReceived);
                long tx = Math.Max(0L, stats.BytesSent);

                double downBps = 0.0;
                double upBps = 0.0;

                if (_adapterStates.TryGetValue(nic.Id, out AdapterTrafficState? prev))
                {
                    double elapsedSec = (nowUtc - prev.TimestampUtc).TotalSeconds;
                    if (elapsedSec > 0.05)
                    {
                        long rxDelta = rx >= prev.BytesReceived ? rx - prev.BytesReceived : 0L;
                        long txDelta = tx >= prev.BytesSent ? tx - prev.BytesSent : 0L;
                        downBps = rxDelta / elapsedSec;
                        upBps = txDelta / elapsedSec;
                    }
                    else
                    {
                        downBps = prev.LastDownBps;
                        upBps = prev.LastUpBps;
                    }
                }

                _adapterStates[nic.Id] = new AdapterTrafficState(rx, tx, nowUtc, downBps, upBps);

                string label = !string.IsNullOrWhiteSpace(nic.Name)
                    ? nic.Name
                    : (!string.IsNullOrWhiteSpace(nic.Description) ? nic.Description : "Network Adapter");
                var measurement = new AdapterMeasurement(
                    Id: nic.Id,
                    DisplayName: label,
                    Description: nic.Description ?? string.Empty,
                    DownBps: downBps,
                    UpBps: upBps,
                    SpeedBitsPerSec: nic.Speed);

                if (IsVirtualAdapter(nic))
                {
                    virtualUp.Add(measurement);
                }
                else
                {
                    physicalUp.Add(measurement);
                }
            }
            catch
            {
                // Skip adapters that throw during statistics retrieval
            }
        }

        // Prune removed adapter IDs so state dictionary stays bounded
        if (_adapterStates.Count > seenIds.Count + 16)
        {
            foreach (string id in _adapterStates.Keys.Where(k => !seenIds.Contains(k)).ToList())
            {
                _adapterStates.Remove(id);
            }
        }

        List<AdapterMeasurement> pool = physicalUp.Count > 0 ? physicalUp : virtualUp;
        if (pool.Count == 0)
        {
            _activeAdapterId = null;
            _pendingAdapterId = null;
            _pendingAdapterTicks = 0;
            return new NetworkTelemetry("Disconnected", 0.0, 0.0, null, false);
        }

        AdapterMeasurement selected = SelectActiveAdapterWithHysteresis(pool);
        return new NetworkTelemetry(
            AdapterName: selected.DisplayName,
            DownloadBytesPerSec: selected.DownBps,
            UploadBytesPerSec: selected.UpBps,
            LinkSpeedText: FormatLinkSpeed(selected.SpeedBitsPerSec),
            IsConnected: true);
    }

    private AdapterMeasurement SelectActiveAdapterWithHysteresis(List<AdapterMeasurement> pool)
    {
        AdapterMeasurement? current = _activeAdapterId is not null
            ? pool.FirstOrDefault(a => a.Id.Equals(_activeAdapterId, StringComparison.OrdinalIgnoreCase))
            : null;

        AdapterMeasurement top = pool
            .OrderByDescending(a => a.TotalBps)
            .ThenByDescending(a => a.SpeedBitsPerSec)
            .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .First();

        if (current is null)
        {
            _activeAdapterId = top.Id;
            _pendingAdapterId = null;
            _pendingAdapterTicks = 0;
            return top;
        }

        if (top.Id.Equals(current.Id, StringComparison.OrdinalIgnoreCase))
        {
            _pendingAdapterId = null;
            _pendingAdapterTicks = 0;
            return current;
        }

        // Require sustained higher traffic on a competing adapter before switching
        bool significantlyHigher = top.TotalBps > (current.TotalBps * 1.25 + 1024.0);
        if (significantlyHigher)
        {
            if (_pendingAdapterId is not null && _pendingAdapterId.Equals(top.Id, StringComparison.OrdinalIgnoreCase))
            {
                _pendingAdapterTicks++;
            }
            else
            {
                _pendingAdapterId = top.Id;
                _pendingAdapterTicks = 1;
            }

            if (_pendingAdapterTicks >= AdapterSwitchHysteresisTicks)
            {
                _activeAdapterId = top.Id;
                _pendingAdapterId = null;
                _pendingAdapterTicks = 0;
                return top;
            }
        }
        else
        {
            _pendingAdapterId = null;
            _pendingAdapterTicks = 0;
        }

        return current;
    }

    private (NpuTelemetry Npu, double? GpuUtilPercent, double? GpuDedicatedUsedMB, double? GpuSharedUsedMB) SampleNpuAndGpuFallback(DateTimeOffset nowUtc)
    {
        NpuTelemetry? dedicatedNpu = TrySampleDedicatedNpuCategory();

        // Refresh DXCore NPU adapter list occasionally so hot-plug/driver start is picked up cleanly
        if (_cachedDxCoreNpus is null || (nowUtc - _lastDxCoreDiscoveryUtc).TotalSeconds >= 30.0)
        {
            _cachedDxCoreNpus = DxCoreNpuDetector.DiscoverNpuAdapters();
            _lastDxCoreDiscoveryUtc = nowUtc;
        }

        var npuLuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_cachedDxCoreNpus is not null)
        {
            foreach (DxCoreNpuAdapter npuAdapter in _cachedDxCoreNpus)
            {
                npuLuids.Add(npuAdapter.LuidKey);
            }
        }

        double? gpuUtil = null;
        double npuUtilFromGpuEngine = 0.0;
        bool foundLiveNpuCounterInstance = false;
        string? activeNpuName = null;

        // Skip expensive GPU Engine PDH reads (~92 ms/tick) when LHM/service already supplies GPU utilization
        // and no DXCore NPU LUIDs rely on GPU Engine counters.
        bool needGpuEnginePdh = _gpuEngineCategory is not null && (!_externalGpuUtilAvailable || npuLuids.Count > 0);
        if (needGpuEnginePdh)
        {
            try
            {
                InstanceDataCollectionCollection data = _gpuEngineCategory!.ReadCategory();
                Dictionary<string, double> rates = CalculateRates(data, "Utilization Percentage", _prevGpuEngineSamples, pruneCounterStale: true);

                double gpuSum = 0.0;
                bool hasGpuEngineSample = false;

                foreach ((string instanceName, double val) in rates)
                {
                    if (val < 0 || double.IsNaN(val) || double.IsInfinity(val))
                    {
                        continue;
                    }

                    string? luidKey = ExtractLuidKey(instanceName);
                    if (luidKey is not null && npuLuids.Contains(luidKey))
                    {
                        foundLiveNpuCounterInstance = true;
                        npuUtilFromGpuEngine += val;
                        activeNpuName ??= _cachedDxCoreNpus!
                            .FirstOrDefault(n => n.LuidKey.Equals(luidKey, StringComparison.OrdinalIgnoreCase))
                            ?.Name;
                    }
                    else
                    {
                        hasGpuEngineSample = true;
                        gpuSum += val;
                    }
                }

                if (hasGpuEngineSample)
                {
                    gpuUtil = Math.Clamp(gpuSum, 0.0, 100.0);
                }
            }
            catch
            {
                // Keep null fallback on counter errors
            }
        }

        (double? dedicatedMB, double? sharedMB) = SampleGpuAdapterMemoryFallback(npuLuids);

        NpuTelemetry finalNpu;
        if (dedicatedNpu is not null)
        {
            finalNpu = dedicatedNpu;
        }
        else if (foundLiveNpuCounterInstance)
        {
            finalNpu = new NpuTelemetry(
                IsAvailable: true,
                Name: string.IsNullOrWhiteSpace(activeNpuName) ? "NPU" : activeNpuName,
                UtilizationPercent: Math.Clamp(npuUtilFromGpuEngine, 0.0, 100.0));
        }
        else
        {
            finalNpu = new NpuTelemetry(IsAvailable: false, Name: null, UtilizationPercent: null);
        }

        return (finalNpu, gpuUtil, dedicatedMB, sharedMB);
    }

    private NpuTelemetry? TrySampleDedicatedNpuCategory()
    {
        if (_dedicatedNpuCategory is null || _dedicatedNpuCounterName is null)
        {
            return null;
        }

        try
        {
            InstanceDataCollectionCollection data = _dedicatedNpuCategory.ReadCategory();
            Dictionary<string, double> rates = CalculateRates(data, _dedicatedNpuCounterName, _prevNpuSamples, pruneCounterStale: true);
            if (rates.Count == 0)
            {
                return null;
            }

            double sum = 0.0;
            foreach ((string instance, double val) in rates)
            {
                if (!instance.Equals("_Total", StringComparison.OrdinalIgnoreCase) && val >= 0)
                {
                    sum += val;
                }
            }

            if (sum == 0.0 && rates.TryGetValue("_Total", out double total))
            {
                sum = Math.Max(0.0, total);
            }

            string? name = _cachedDxCoreNpus is { Count: > 0 } ? _cachedDxCoreNpus[0].Name : "NPU";
            return new NpuTelemetry(true, name, Math.Clamp(sum, 0.0, 100.0));
        }
        catch
        {
            return null;
        }
    }

    private (double? DedicatedMB, double? SharedMB) SampleGpuAdapterMemoryFallback(HashSet<string> npuLuids)
    {
        if (_gpuAdapterMemoryCategory is null)
        {
            return (null, null);
        }

        try
        {
            InstanceDataCollectionCollection data = _gpuAdapterMemoryCategory.ReadCategory();
            double dedicatedBytes = 0.0;
            double sharedBytes = 0.0;
            bool hasDed = false;
            bool hasShared = false;

            if (data.Contains("Dedicated Usage"))
            {
                InstanceDataCollection? col = data["Dedicated Usage"];
                if (col is not null)
                {
                    foreach (InstanceData item in col.Values)
                    {
                        string? luid = ExtractLuidKey(item.InstanceName);
                        if (luid is not null && npuLuids.Contains(luid))
                        {
                            continue;
                        }

                        hasDed = true;
                        dedicatedBytes = Math.Max(dedicatedBytes, item.Sample.RawValue);
                    }
                }
            }

            if (data.Contains("Shared Usage"))
            {
                InstanceDataCollection? col = data["Shared Usage"];
                if (col is not null)
                {
                    foreach (InstanceData item in col.Values)
                    {
                        string? luid = ExtractLuidKey(item.InstanceName);
                        if (luid is not null && npuLuids.Contains(luid))
                        {
                            continue;
                        }

                        hasShared = true;
                        sharedBytes = Math.Max(sharedBytes, item.Sample.RawValue);
                    }
                }
            }

            const double bytesPerMb = 1024.0 * 1024.0;
            return (
                hasDed ? dedicatedBytes / bytesPerMb : null,
                hasShared ? sharedBytes / bytesPerMb : null);
        }
        catch
        {
            return (null, null);
        }
    }

    private static BatteryTelemetry SampleBatteryFallback()
    {
        try
        {
            if (GetSystemPowerStatus(out SYSTEM_POWER_STATUS status))
            {
                // BatteryFlag 128 = No system battery
                if ((status.BatteryFlag & 128) != 0)
                {
                    return new BatteryTelemetry(false, null, null, null, null);
                }

                double? chargePercent = status.BatteryLifePercent <= 100
                    ? status.BatteryLifePercent
                    : null;

                bool isAcOnline = status.ACLineStatus == 1;
                bool isChargingFlag = (status.BatteryFlag & 8) != 0;
                bool? isCharging = isChargingFlag
                    ? true
                    : (isAcOnline ? null : false);

                string statusText = isCharging switch
                {
                    true => "Charging",
                    false => "Discharging",
                    null => chargePercent >= 99.0 ? "Full" : "AC Power"
                };

                return new BatteryTelemetry(
                    IsPresent: true,
                    ChargePercent: chargePercent,
                    PowerWatts: null,
                    IsCharging: isCharging,
                    StatusText: statusText);
            }
        }
        catch
        {
            // Ignore power status errors
        }

        return new BatteryTelemetry(false, null, null, null, null);
    }

    private static Dictionary<string, double> CalculateRates(
        InstanceDataCollectionCollection categoryData,
        string counterName,
        Dictionary<string, CounterSample> prevSamples,
        bool pruneCounterStale = false)
    {
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        if (!categoryData.Contains(counterName))
        {
            return result;
        }

        InstanceDataCollection? collection = categoryData[counterName];
        if (collection is null)
        {
            return result;
        }

        string prefix = $"{counterName}|";
        HashSet<string>? seenKeys = pruneCounterStale ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;

        foreach (InstanceData instance in collection.Values)
        {
            string key = $"{prefix}{instance.InstanceName}";
            seenKeys?.Add(key);
            CounterSample current = instance.Sample;

            if (prevSamples.TryGetValue(key, out CounterSample previous))
            {
                try
                {
                    float computed = CounterSample.Calculate(previous, current);
                    if (float.IsFinite(computed))
                    {
                        result[instance.InstanceName] = computed;
                    }
                }
                catch
                {
                    // Skip transient PDH calculation reset errors
                }
            }

            prevSamples[key] = current;
        }

        // Prune exited instance keys for this counter so dead pid_* entries never accumulate
        if (seenKeys is not null && prevSamples.Count > seenKeys.Count)
        {
            foreach (string existingKey in prevSamples.Keys
                .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !seenKeys.Contains(k))
                .ToList())
            {
                prevSamples.Remove(existingKey);
            }
        }

        return result;
    }

    private static void SeedCounterSamples(
        InstanceDataCollectionCollection categoryData,
        Dictionary<string, CounterSample> prevSamples,
        string[] counterNames)
    {
        foreach (string counterName in counterNames)
        {
            if (!categoryData.Contains(counterName))
            {
                continue;
            }

            InstanceDataCollection? collection = categoryData[counterName];
            if (collection is null)
            {
                continue;
            }

            foreach (InstanceData instance in collection.Values)
            {
                prevSamples[$"{counterName}|{instance.InstanceName}"] = instance.Sample;
            }
        }
    }

    private static string? FindUtilizationCounterName(PerformanceCounterCategory category)
    {
        try
        {
            string[] instances = category.GetInstanceNames();
            string sampleInstance = instances.Length > 0 ? instances[0] : string.Empty;
            PerformanceCounter[] counters = string.IsNullOrEmpty(sampleInstance)
                ? category.GetCounters()
                : category.GetCounters(sampleInstance);

            foreach (PerformanceCounter c in counters)
            {
                using (c)
                {
                    if (c.CounterName.Contains("Utilization", StringComparison.OrdinalIgnoreCase))
                    {
                        return c.CounterName;
                    }
                }
            }
        }
        catch
        {
            // Ignore
        }

        return null;
    }

    private static string? ExtractLuidKey(string instanceName)
    {
        Match match = LuidRegex.Match(instanceName);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static int? ParseDiskIndex(string instanceName)
    {
        Match match = DiskIndexRegex.Match(instanceName.Trim());
        if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx))
        {
            return idx;
        }

        return null;
    }

    private static bool IsVirtualAdapter(NetworkInterface nic)
    {
        string combined = $"{nic.Name} {nic.Description}".ToLowerInvariant();
        foreach (string keyword in VirtualAdapterKeywords)
        {
            if (combined.Contains(keyword, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string? FormatLinkSpeed(long bitsPerSec)
    {
        if (bitsPerSec <= 0)
        {
            return null;
        }

        if (bitsPerSec >= 1_000_000_000L)
        {
            double gbps = bitsPerSec / 1_000_000_000.0;
            return string.Create(CultureInfo.InvariantCulture, $"{gbps:0.#} Gbps");
        }

        if (bitsPerSec >= 1_000_000L)
        {
            double mbps = bitsPerSec / 1_000_000.0;
            return string.Create(CultureInfo.InvariantCulture, $"{mbps:0} Mbps");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bitsPerSec / 1_000.0:0} Kbps");
    }

    private static bool CheckIsElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string ReadCpuName()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key?.GetValue("ProcessorNameString") is string regName && !string.IsNullOrWhiteSpace(regName))
            {
                return regName.Trim();
            }
        }
        catch
        {
            // Fallback to WMI
        }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                string? name = obj["Name"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name.Trim();
                }
            }
        }
        catch
        {
            // Ignore
        }

        return "CPU";
    }

    private static int ReadPhysicalCoreCount()
    {
        try
        {
            uint len = 0;
            GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref len);
            if (len > 0)
            {
                IntPtr buffer = Marshal.AllocHGlobal((int)len);
                try
                {
                    if (GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref len))
                    {
                        int count = 0;
                        int offset = 0;
                        while (offset + 8 <= len)
                        {
                            int relationship = Marshal.ReadInt32(buffer, offset);
                            int size = Marshal.ReadInt32(buffer, offset + 4);
                            if (size <= 0)
                            {
                                break;
                            }

                            if (relationship == RelationProcessorCore)
                            {
                                count++;
                            }

                            offset += size;
                        }

                        if (count > 0)
                        {
                            return count;
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        catch
        {
            // Fallback to WMI
        }

        try
        {
            int cores = 0;
            using var searcher = new ManagementObjectSearcher("SELECT NumberOfCores FROM Win32_Processor");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                if (obj["NumberOfCores"] is not null && int.TryParse(obj["NumberOfCores"].ToString(), out int c))
                {
                    cores += c;
                }
            }

            if (cores > 0)
            {
                return cores;
            }
        }
        catch
        {
            // Ignore
        }

        return Math.Max(1, Environment.ProcessorCount);
    }

    private static IReadOnlyDictionary<int, DiskDriveMetadata> LoadDiskDriveMetadata()
    {
        var map = new Dictionary<int, DiskDriveMetadata>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Index, Model, PNPDeviceID FROM Win32_DiskDrive");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                if (obj["Index"] is not null && int.TryParse(obj["Index"].ToString(), out int idx))
                {
                    string model = obj["Model"]?.ToString()?.Trim() ?? string.Empty;
                    string pnp = obj["PNPDeviceID"]?.ToString()?.Trim() ?? string.Empty;
                    map[idx] = new DiskDriveMetadata(idx, model, pnp);
                }
            }
        }
        catch
        {
            // Ignore WMI query failures
        }

        return map;
    }

    private static CpuProcessorTimes[]? QueryProcessorPerformanceInformation()
    {
        int structSize = Marshal.SizeOf<CpuProcessorTimes>();
        int count = Math.Max(1, Environment.ProcessorCount);
        int bufferSize = count * structSize;
        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);

        try
        {
            uint status = NtQuerySystemInformation(
                SystemProcessorPerformanceInformationClass,
                buffer,
                (uint)bufferSize,
                out uint returnLength);

            if (status == StatusInfoLengthMismatch && returnLength > 0)
            {
                Marshal.FreeHGlobal(buffer);
                bufferSize = (int)returnLength;
                buffer = Marshal.AllocHGlobal(bufferSize);
                status = NtQuerySystemInformation(
                    SystemProcessorPerformanceInformationClass,
                    buffer,
                    (uint)bufferSize,
                    out returnLength);
            }

            if (status != 0)
            {
                return null;
            }

            int actualBytes = returnLength > 0 ? Math.Min((int)returnLength, bufferSize) : bufferSize;
            int actualCount = actualBytes / structSize;
            if (actualCount <= 0)
            {
                return null;
            }

            var result = new CpuProcessorTimes[actualCount];
            for (int i = 0; i < actualCount; i++)
            {
                IntPtr ptr = IntPtr.Add(buffer, i * structSize);
                result[i] = Marshal.PtrToStructure<CpuProcessorTimes>(ptr);
            }

            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static double?[] QueryProcessorClocksMHz(int logicalCount)
    {
        int count = Math.Max(1, logicalCount);
        var clocks = new double?[count];
        int structSize = Marshal.SizeOf<PROCESSOR_POWER_INFORMATION>();
        int bufferSize = count * structSize;
        IntPtr buffer = Marshal.AllocHGlobal(bufferSize);

        try
        {
            uint status = CallNtPowerInformation(
                ProcessorInformationPowerLevel,
                IntPtr.Zero,
                0,
                buffer,
                (uint)bufferSize);

            if (status != 0)
            {
                return clocks;
            }

            for (int i = 0; i < count; i++)
            {
                IntPtr ptr = IntPtr.Add(buffer, i * structSize);
                PROCESSOR_POWER_INFORMATION info = Marshal.PtrToStructure<PROCESSOR_POWER_INFORMATION>(ptr);
                if (info.CurrentMhz > 0)
                {
                    clocks[i] = info.CurrentMhz;
                }
                else if (info.MaxMhz > 0)
                {
                    clocks[i] = info.MaxMhz;
                }
            }
        }
        catch
        {
            // Ignore power information failures
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return clocks;
    }

    private static double? GetAt(double?[] values, int index)
    {
        return index >= 0 && index < values.Length ? values[index] : null;
    }

    private static double? AverageFinite(double?[] values)
    {
        double sum = 0.0;
        int count = 0;
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is double v && double.IsFinite(v) && v > 0)
            {
                sum += v;
                count++;
            }
        }

        return count > 0 ? sum / count : null;
    }

    private sealed record DiskDriveMetadata(int Index, string Model, string PnpDeviceId);

    private sealed record AdapterTrafficState(
        long BytesReceived,
        long BytesSent,
        DateTimeOffset TimestampUtc,
        double LastDownBps,
        double LastUpBps);

    private sealed record AdapterMeasurement(
        string Id,
        string DisplayName,
        string Description,
        double DownBps,
        double UpBps,
        long SpeedBitsPerSec)
    {
        public double TotalBps => DownBps + UpBps;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CpuProcessorTimes
    {
        public long IdleTime;
        public long KernelTime;
        public long UserTime;
        public long DpcTime;
        public long InterruptTime;
        public uint InterruptCount;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESSOR_POWER_INFORMATION
    {
        public uint Number;
        public uint MaxMhz;
        public uint CurrentMhz;
        public uint MhzLimit;
        public uint MaxIdleState;
        public uint CurrentIdleState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public UIntPtr CommitTotal;
        public UIntPtr CommitLimit;
        public UIntPtr CommitPeak;
        public UIntPtr PhysicalTotal;
        public UIntPtr PhysicalAvailable;
        public UIntPtr SystemCache;
        public UIntPtr KernelTotal;
        public UIntPtr KernelPaged;
        public UIntPtr KernelNonpaged;
        public UIntPtr PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("ntdll.dll")]
    private static extern uint NtQuerySystemInformation(
        int systemInformationClass,
        IntPtr systemInformation,
        uint systemInformationLength,
        out uint returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(
        int relationshipType,
        IntPtr buffer,
        ref uint returnedLength);

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(
        int informationLevel,
        IntPtr inputBuffer,
        uint inputBufferLength,
        IntPtr outputBuffer,
        uint outputBufferLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);
}

internal sealed record DxCoreNpuAdapter(string Name, string LuidKey);

/// <summary>
/// Discovers MCDM / NPU compute accelerators via dxcore.dll so NPU utilization can be matched
/// against Windows GPU Engine PDH counter instances by InstanceLuid.
/// </summary>
internal static class DxCoreNpuDetector
{
    private static Guid IidIdxCoreAdapterFactory = new("78ee5945-c36e-4b13-a669-005dd11c0f06");
    private static Guid IidIdxCoreAdapterList = new("526c7776-40e9-459b-b711-f32ad76dfc28");
    private static Guid IidIdxCoreAdapter = new("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e");

    private static Guid AttrD3D12CoreCompute = new("248e2800-a793-4724-abaa-23a6de1be090");
    private static Guid AttrD3D12GenericML = new("b71b0d41-1088-422f-a27c-0250b7d3a988");
    private static Guid AttrD3D12Graphics = new("0c9ece4d-2f6e-4f01-8c96-e89e331b47b1");
    private static Guid AttrD3D11Graphics = new("8c47866b-7583-450d-f0f0-6bada895af4b");
    private static Guid AttrHardwareTypeNpu = new("d46140c4-add7-451b-9e56-06fe8c3b58ed");

    private static readonly string[] NpuNameKeywords =
    [
        "npu",
        "neural",
        "ai boost",
        "xdna",
        "hexagon",
        "compute accelerator"
    ];

    public static IReadOnlyList<DxCoreNpuAdapter> DiscoverNpuAdapters()
    {
        var byLuid = new Dictionary<string, DxCoreNpuAdapter>(StringComparer.OrdinalIgnoreCase);

        try
        {
            int hr = DXCoreCreateAdapterFactory(ref IidIdxCoreAdapterFactory, out IntPtr factoryPtr);
            if (hr < 0 || factoryPtr == IntPtr.Zero)
            {
                return Array.Empty<DxCoreNpuAdapter>();
            }

            try
            {
                var factory = (IDXCoreAdapterFactory)Marshal.GetObjectForIUnknown(factoryPtr);
                try
                {
                    // Query dedicated NPU hardware attribute first, then Generic ML and Core Compute for MCDM NPUs
                    DiscoverByAttribute(factory, AttrHardwareTypeNpu, isExplicitNpuList: true, byLuid);
                    DiscoverByAttribute(factory, AttrD3D12GenericML, isExplicitNpuList: false, byLuid);
                    DiscoverByAttribute(factory, AttrD3D12CoreCompute, isExplicitNpuList: false, byLuid);
                }
                finally
                {
                    Marshal.ReleaseComObject(factory);
                }
            }
            finally
            {
                Marshal.Release(factoryPtr);
            }
        }
        catch
        {
            // Ignore systems without DXCore or unsupported NPU drivers
        }

        return byLuid.Values.ToList();
    }

    private static void DiscoverByAttribute(
        IDXCoreAdapterFactory factory,
        Guid attribute,
        bool isExplicitNpuList,
        Dictionary<string, DxCoreNpuAdapter> byLuid)
    {
        Guid[] filter = [attribute];
        int hr = factory.CreateAdapterList(1, filter, ref IidIdxCoreAdapterList, out IntPtr listPtr);
        if (hr < 0 || listPtr == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var adapterList = (IDXCoreAdapterList)Marshal.GetObjectForIUnknown(listPtr);
            try
            {
                uint count = adapterList.GetAdapterCount();
                for (uint i = 0; i < count; i++)
                {
                    hr = adapterList.GetAdapter(i, ref IidIdxCoreAdapter, out IntPtr adapterPtr);
                    if (hr < 0 || adapterPtr == IntPtr.Zero)
                    {
                        continue;
                    }

                    try
                    {
                        var adapter = (IDXCoreAdapter)Marshal.GetObjectForIUnknown(adapterPtr);
                        try
                        {
                            DxCoreNpuAdapter? parsed = TryExtractNpuAdapter(adapter, isExplicitNpuList);
                            if (parsed is not null && !byLuid.ContainsKey(parsed.LuidKey))
                            {
                                byLuid[parsed.LuidKey] = parsed;
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(adapter);
                        }
                    }
                    finally
                    {
                        Marshal.Release(adapterPtr);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(adapterList);
            }
        }
        finally
        {
            Marshal.Release(listPtr);
        }
    }

    private static DxCoreNpuAdapter? TryExtractNpuAdapter(IDXCoreAdapter adapter, bool isExplicitNpuList)
    {
        if (!adapter.IsValid())
        {
            return null;
        }

        // Only reject if IsHardware is explicitly false; some MCDM NPU drivers omit the property
        if (TryReadBoolProperty(adapter, DXCoreAdapterProperty.IsHardware, out bool isHardware) && !isHardware)
        {
            return null;
        }

        string description = TryReadDescription(adapter) ?? string.Empty;
        Guid npuAttr = AttrHardwareTypeNpu;
        Guid d3d11Attr = AttrD3D11Graphics;
        Guid d3d12Attr = AttrD3D12Graphics;

        bool explicitNpu = isExplicitNpuList || adapter.IsAttributeSupported(ref npuAttr);
        bool isGraphics = adapter.IsAttributeSupported(ref d3d11Attr) || adapter.IsAttributeSupported(ref d3d12Attr);
        bool nameMatches = NpuNameKeywords.Any(k => description.Contains(k, StringComparison.OrdinalIgnoreCase));

        // Identify NPU via explicit attribute, compute-only non-graphics hardware adapter, or description match
        if (!explicitNpu && isGraphics && !nameMatches)
        {
            return null;
        }

        if (!TryReadLuid(adapter, out LUID luid))
        {
            return null;
        }

        string luidKey = string.Create(CultureInfo.InvariantCulture, $"luid_0x{luid.HighPart:X8}_0x{luid.LowPart:X8}");
        string name = string.IsNullOrWhiteSpace(description) ? "NPU" : description.Trim();
        return new DxCoreNpuAdapter(name, luidKey);
    }

    private static bool TryReadBoolProperty(IDXCoreAdapter adapter, DXCoreAdapterProperty property, out bool value)
    {
        value = false;
        if (!adapter.IsPropertySupported(property))
        {
            return false;
        }

        IntPtr buf = Marshal.AllocHGlobal(1);
        try
        {
            int hr = adapter.GetProperty(property, 1, buf);
            if (hr >= 0)
            {
                value = Marshal.ReadByte(buf) != 0;
                return true;
            }

            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static bool TryReadLuid(IDXCoreAdapter adapter, out LUID luid)
    {
        luid = default;
        if (!adapter.IsPropertySupported(DXCoreAdapterProperty.InstanceLuid))
        {
            return false;
        }

        int size = Marshal.SizeOf<LUID>();
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            int hr = adapter.GetProperty(DXCoreAdapterProperty.InstanceLuid, (nuint)size, buf);
            if (hr >= 0)
            {
                luid = Marshal.PtrToStructure<LUID>(buf);
                return true;
            }

            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static string? TryReadDescription(IDXCoreAdapter adapter)
    {
        if (!adapter.IsPropertySupported(DXCoreAdapterProperty.DriverDescription))
        {
            return null;
        }

        int hr = adapter.GetPropertySize(DXCoreAdapterProperty.DriverDescription, out nuint size);
        if (hr < 0 || size == 0 || size > 4096)
        {
            return null;
        }

        int byteCount = (int)size;
        IntPtr buf = Marshal.AllocHGlobal(byteCount);
        try
        {
            hr = adapter.GetProperty(DXCoreAdapterProperty.DriverDescription, size, buf);
            if (hr < 0)
            {
                return null;
            }

            byte[] bytes = new byte[byteCount];
            Marshal.Copy(buf, bytes, 0, byteCount);
            int nullTerm = Array.IndexOf(bytes, (byte)0);
            int strLen = nullTerm >= 0 ? nullTerm : bytes.Length;
            return Encoding.UTF8.GetString(bytes, 0, strLen);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private enum DXCoreAdapterProperty : uint
    {
        InstanceLuid = 0,
        DriverDescription = 2,
        IsHardware = 11
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [DllImport("dxcore.dll")]
    private static extern int DXCoreCreateAdapterFactory(ref Guid riid, out IntPtr ppvFactory);

    [ComImport]
    [Guid("78ee5945-c36e-4b13-a669-005dd11c0f06")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXCoreAdapterFactory
    {
        [PreserveSig]
        int CreateAdapterList(
            uint numAttributes,
            [MarshalAs(UnmanagedType.LPArray)] Guid[] filterAttributes,
            ref Guid riid,
            out IntPtr ppvAdapterList);
    }

    [ComImport]
    [Guid("526c7776-40e9-459b-b711-f32ad76dfc28")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXCoreAdapterList
    {
        [PreserveSig]
        int GetAdapter(uint index, ref Guid riid, out IntPtr ppvAdapter);

        [PreserveSig]
        uint GetAdapterCount();

        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsStale();
    }

    [ComImport]
    [Guid("f0db4c7f-fe5a-42a2-bd62-f2a6cf6fc83e")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXCoreAdapter
    {
        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsValid();

        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsAttributeSupported(ref Guid attributeGUID);

        [PreserveSig]
        [return: MarshalAs(UnmanagedType.U1)]
        bool IsPropertySupported(DXCoreAdapterProperty property);

        [PreserveSig]
        int GetProperty(DXCoreAdapterProperty property, nuint bufferSize, IntPtr propertyData);

        [PreserveSig]
        int GetPropertySize(DXCoreAdapterProperty property, out nuint bufferSize);
    }
}
