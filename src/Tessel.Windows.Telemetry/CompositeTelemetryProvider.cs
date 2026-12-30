using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Combines native Windows telemetry (CPU load, memory, storage I/O, network, NPU)
/// with elevated hardware sensor readings—preferring the local <c>TesselSensorService</c> Named Pipe
/// when running and falling back transparently to in-process <see cref="LibreHardwareMonitorProvider"/>—
/// into immutable <see cref="SystemTelemetrySnapshot"/> instances.
/// </summary>
public sealed class CompositeTelemetryProvider : ITelemetryProvider
{
    private const double PipeRetryIntervalSeconds = 5.0;

    private readonly NativeWindowsTelemetryProvider _nativeProvider;
    private readonly LibreHardwareMonitorProvider _lhmProvider;
    private readonly LocalSensorPipeClient? _pipeClient;
    private readonly bool _ownsProviders;
    private readonly bool _progressiveHardwareInit;
    private long _lastPipeProbeTs;
    private volatile bool _usingPipeService;
    private bool _disposed;

    public CompositeTelemetryProvider(bool progressiveHardwareInit = false, bool useLocalSensorPipe = true)
        : this(
            new NativeWindowsTelemetryProvider(),
            new LibreHardwareMonitorProvider(eagerInitialize: false),
            ownsProviders: true,
            progressiveHardwareInit: progressiveHardwareInit,
            pipeClient: useLocalSensorPipe ? new LocalSensorPipeClient() : null)
    {
    }

    public CompositeTelemetryProvider(
        NativeWindowsTelemetryProvider nativeProvider,
        LibreHardwareMonitorProvider lhmProvider,
        bool ownsProviders = false,
        bool progressiveHardwareInit = false,
        LocalSensorPipeClient? pipeClient = null)
    {
        _nativeProvider = nativeProvider ?? throw new ArgumentNullException(nameof(nativeProvider));
        _lhmProvider = lhmProvider ?? throw new ArgumentNullException(nameof(lhmProvider));
        _ownsProviders = ownsProviders;
        _progressiveHardwareInit = progressiveHardwareInit;
        _pipeClient = pipeClient;
        _lhmProvider.SensorsReady += OnHardwareSensorsReady;
    }

    /// <summary>
    /// Raised when deferred PawnIO / LibreHardwareMonitor background initialization finishes so the UI can
    /// trigger an immediate enrichment tick without waiting for the next timer interval.
    /// </summary>
    public event EventHandler? HardwareSensorsReady;

    /// <summary>
    /// True when hardware sensors are currently served by the local elevated <c>TesselSensorService</c> pipe.
    /// </summary>
    public bool IsUsingLocalSensorService => _usingPipeService;

    /// <summary>
    /// Pre-primes fast native CPU/network baselines off the UI thread during startup so the first
    /// post-paint sample completes without sleeping for a delta window.
    /// </summary>
    public void PrePrimeFastBaselines() => _nativeProvider.PrePrimeFastBaselines();

    /// <summary>
    /// Clears the pipe retry backoff so the next sample immediately probes <c>TesselLocalSensors</c>
    /// (for example right after the user clicks Install / Start Sensor Service).
    /// </summary>
    public void TriggerSensorServiceReconnect()
    {
        Interlocked.Exchange(ref _lastPipeProbeTs, 0);
    }

    /// <summary>
    /// Samples both providers and merges their results into a unified <see cref="SystemTelemetrySnapshot"/>.
    /// </summary>
    public async Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ct.ThrowIfCancellationRequested();

        // Run native async sampling and hardware sensor polling (pipe-first, LHM fallback) concurrently
        Task<NativeTelemetrySnapshot> nativeTask = _nativeProvider.SampleAsync(ct);
        Task<LibreHardwareSnapshot> lhmTask = SampleHardwareSensorsAsync(ct);

        await Task.WhenAll(nativeTask, lhmTask).ConfigureAwait(false);

        NativeTelemetrySnapshot native = await nativeTask.ConfigureAwait(false);
        LibreHardwareSnapshot lhm = await lhmTask.ConfigureAwait(false);

        // Skip expensive GPU Engine PDH reads on future ticks once LHM/service supplies GPU utilization
        _nativeProvider.SetExternalGpuUtilizationAvailable(lhm.GpuUtilizationPercent.HasValue);

        return MergeSnapshots(native, lhm);
    }

    private async Task<LibreHardwareSnapshot> SampleHardwareSensorsAsync(CancellationToken ct)
    {
        if (_pipeClient is not null)
        {
            bool shouldProbePipe = _usingPipeService;
            if (!shouldProbePipe)
            {
                long lastTs = Interlocked.Read(ref _lastPipeProbeTs);
                shouldProbePipe = lastTs == 0 ||
                    System.Diagnostics.Stopwatch.GetElapsedTime(lastTs).TotalSeconds >= PipeRetryIntervalSeconds;
            }

            if (shouldProbePipe)
            {
                Interlocked.Exchange(ref _lastPipeProbeTs, System.Diagnostics.Stopwatch.GetTimestamp());
                LibreHardwareSnapshot? pipeSnap = await _pipeClient.TrySampleAsync(ct: ct).ConfigureAwait(false);
                if (pipeSnap is not null)
                {
                    _usingPipeService = true;
                    return pipeSnap;
                }

                _usingPipeService = false;
            }
        }

        return _progressiveHardwareInit
            ? await Task.Run(() => _lhmProvider.SampleNonBlocking(), ct).ConfigureAwait(false)
            : await Task.Run(() => _lhmProvider.Sample(), ct).ConfigureAwait(false);
    }

    private void OnHardwareSensorsReady(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            HardwareSensorsReady?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lhmProvider.SensorsReady -= OnHardwareSensorsReady;
        if (_ownsProviders)
        {
            _nativeProvider.Dispose();
            _lhmProvider.Dispose();
        }
    }

    internal static SystemTelemetrySnapshot MergeSnapshots(NativeTelemetrySnapshot native, LibreHardwareSnapshot lhm)
    {
        IReadOnlyList<CoreSample> logicalThreads = EnrichLogicalThreads(native.LogicalThreads, native.PhysicalCoreCount, lhm);
        IReadOnlyList<CoreSample> physicalCores = CoreAggregator.AggregatePhysicalCores(
            logicalThreads,
            native.PhysicalCoreCount,
            lhm.CpuCoreClocksMHz,
            lhm.CpuCoreTempsC,
            lhm.CpuCorePowersWatts);

        string cpuName = !string.IsNullOrWhiteSpace(lhm.CpuName) ? lhm.CpuName! : native.CpuName;
        var cpu = new CpuTelemetry(
            Name: cpuName,
            TotalLoadPercent: native.CpuTotalLoadPercent,
            ClockMHz: lhm.CpuClockMHz ?? native.CpuClockMHz,
            PackageTempC: lhm.CpuPackageTempC,
            PowerWatts: lhm.CpuPackagePowerWatts,
            PhysicalCoreCount: native.PhysicalCoreCount,
            LogicalThreadCount: logicalThreads.Count,
            LogicalThreads: logicalThreads,
            PhysicalCores: physicalCores);

        string gpuName = !string.IsNullOrWhiteSpace(lhm.GpuName) ? lhm.GpuName! : "GPU";
        bool isSharedPackagePower = lhm.GpuPowerWatts is null
            && lhm.CpuPackagePowerWatts is > 0.0
            && IntegratedGpuClassifier.IsLikelyIntegratedGpu(gpuName);

        var gpu = new GpuTelemetry(
            Name: gpuName,
            UtilizationPercent: lhm.GpuUtilizationPercent ?? native.NativeGpuUtilizationPercent,
            CoreClockMHz: lhm.GpuCoreClockMHz,
            TemperatureC: lhm.GpuTempC,
            HotspotTempC: lhm.GpuHotspotTempC,
            PowerWatts: lhm.GpuPowerWatts,
            VramUsedMB: lhm.GpuVramUsedMB ?? native.NativeGpuDedicatedUsedMB,
            VramTotalMB: lhm.GpuVramTotalMB,
            SharedMemoryUsedMB: lhm.GpuSharedMemoryUsedMB ?? native.NativeGpuSharedUsedMB,
            IsSharedPackagePower: isSharedPackagePower);

        StorageTelemetry storage = CorrelateStorage(native, lhm.StorageTemperatures);
        BatteryTelemetry battery = MergeBattery(lhm.Battery, native.Battery);

        double? totalSystemWatts = battery is { IsPresent: true, IsCharging: false, PowerWatts: double dischargeW }
            ? Math.Abs(dischargeW)
            : null;

        var powerCooling = new PowerCoolingTelemetry(
            CpuPowerWatts: lhm.CpuPackagePowerWatts,
            GpuPowerWatts: lhm.GpuPowerWatts,
            TotalSystemWatts: totalSystemWatts,
            Fans: lhm.Fans,
            Battery: battery);

        return new SystemTelemetrySnapshot(
            TimestampUtc: native.TimestampUtc,
            Uptime: native.Uptime,
            ProcessCount: native.ProcessCount,
            ThreadCount: native.ThreadCount,
            IsElevated: native.IsElevated,
            HasHardwareSensors: lhm.HasHardwareSensors,
            Cpu: cpu,
            Gpu: gpu,
            Memory: native.Memory,
            Temperatures: lhm.Temperatures,
            PowerCooling: powerCooling,
            Storage: storage,
            Network: native.Network,
            Npu: native.Npu);
    }

    private static IReadOnlyList<CoreSample> EnrichLogicalThreads(
        IReadOnlyList<CoreSample> logicalThreads,
        int physicalCoreCount,
        LibreHardwareSnapshot lhm)
    {
        if (logicalThreads.Count == 0)
        {
            return logicalThreads;
        }

        int coreCount = physicalCoreCount > 0 ? Math.Min(physicalCoreCount, logicalThreads.Count) : logicalThreads.Count;
        int baseGroupSize = logicalThreads.Count / coreCount;
        int remainder = logicalThreads.Count % coreCount;

        var enriched = new CoreSample[logicalThreads.Count];
        int cursor = 0;

        for (int coreIdx = 0; coreIdx < coreCount; coreIdx++)
        {
            int groupSize = baseGroupSize + (coreIdx < remainder ? 1 : 0);
            double? lhmClock = GetAt(lhm.CpuCoreClocksMHz, coreIdx);
            double? lhmTemp = GetAt(lhm.CpuCoreTempsC, coreIdx);
            double? lhmPower = GetAt(lhm.CpuCorePowersWatts, coreIdx);

            for (int j = 0; j < groupSize && cursor < logicalThreads.Count; j++, cursor++)
            {
                CoreSample thread = logicalThreads[cursor];
                enriched[cursor] = new CoreSample(
                    Index: thread.Index,
                    Label: thread.Label,
                    LoadPercent: thread.LoadPercent,
                    ClockMHz: lhmClock ?? thread.ClockMHz,
                    TemperatureC: lhmTemp ?? thread.TemperatureC,
                    PowerWatts: lhmPower ?? thread.PowerWatts);
            }
        }

        return enriched;
    }

    private static StorageTelemetry CorrelateStorage(
        NativeTelemetrySnapshot native,
        IReadOnlyList<LhmStorageTemperature> lhmTemps)
    {
        if (native.StorageDrives.Count == 0)
        {
            if (lhmTemps.Count == 0)
            {
                return new StorageTelemetry(
                    native.StorageTotalReadBytesPerSec,
                    native.StorageTotalWriteBytesPerSec,
                    native.StorageMaxActivePercent,
                    Array.Empty<StorageDriveTelemetry>());
            }

            var lhmOnly = lhmTemps
                .Select(t => new StorageDriveTelemetry(t.Name, t.TemperatureC, null, null, null))
                .ToArray();

            return new StorageTelemetry(
                native.StorageTotalReadBytesPerSec,
                native.StorageTotalWriteBytesPerSec,
                native.StorageMaxActivePercent,
                lhmOnly);
        }

        var usedLhmIndices = new HashSet<int>();
        var drives = new StorageDriveTelemetry[native.StorageDrives.Count];

        for (int i = 0; i < native.StorageDrives.Count; i++)
        {
            NativeStorageDriveSample drive = native.StorageDrives[i];
            double? matchedTemp = MatchDriveTemperature(drive, lhmTemps, usedLhmIndices, native.StorageDrives.Count);

            drives[i] = new StorageDriveTelemetry(
                Name: drive.DisplayName,
                TemperatureC: matchedTemp,
                ReadBytesPerSec: drive.ReadBytesPerSec,
                WriteBytesPerSec: drive.WriteBytesPerSec,
                ActivePercent: drive.ActivePercent);
        }

        return new StorageTelemetry(
            TotalReadBytesPerSec: native.StorageTotalReadBytesPerSec,
            TotalWriteBytesPerSec: native.StorageTotalWriteBytesPerSec,
            MaxActivePercent: native.StorageMaxActivePercent,
            Drives: drives);
    }

    private static double? MatchDriveTemperature(
        NativeStorageDriveSample drive,
        IReadOnlyList<LhmStorageTemperature> lhmTemps,
        HashSet<int> usedLhmIndices,
        int totalNativeDrives)
    {
        if (lhmTemps.Count == 0)
        {
            return null;
        }

        int bestIdx = -1;
        int bestScore = 0;

        string modelNorm = NormalizeDeviceText(drive.Model);
        string pnpNorm = NormalizeDeviceText(drive.PnpDeviceId);

        for (int i = 0; i < lhmTemps.Count; i++)
        {
            if (usedLhmIndices.Contains(i))
            {
                continue;
            }

            string lhmNorm = NormalizeDeviceText(lhmTemps[i].Name);
            if (string.IsNullOrEmpty(lhmNorm))
            {
                continue;
            }

            int score = 0;
            if (!string.IsNullOrEmpty(modelNorm))
            {
                if (lhmNorm.Equals(modelNorm, StringComparison.OrdinalIgnoreCase))
                {
                    score = 100;
                }
                else if (lhmNorm.Contains(modelNorm, StringComparison.OrdinalIgnoreCase) ||
                         modelNorm.Contains(lhmNorm, StringComparison.OrdinalIgnoreCase))
                {
                    score = 80;
                }
                else
                {
                    score = CountSharedTokens(drive.Model!, lhmTemps[i].Name) * 20;
                }
            }

            if (score == 0 && !string.IsNullOrEmpty(pnpNorm) &&
                CountSharedTokens(drive.PnpDeviceId!, lhmTemps[i].Name) > 0)
            {
                score = 30;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        // Single-drive host fallback when model strings differ slightly
        if (bestIdx < 0 && totalNativeDrives == 1 && lhmTemps.Count == 1 && !usedLhmIndices.Contains(0))
        {
            bestIdx = 0;
        }

        if (bestIdx >= 0)
        {
            usedLhmIndices.Add(bestIdx);
            return lhmTemps[bestIdx].TemperatureC;
        }

        return null;
    }

    private static BatteryTelemetry MergeBattery(BatteryTelemetry? lhmBattery, BatteryTelemetry nativeBattery)
    {
        if (lhmBattery is not { IsPresent: true })
        {
            return nativeBattery;
        }

        double? powerWatts = lhmBattery.PowerWatts is double w ? Math.Abs(w) : null;
        double? chargePercent = lhmBattery.ChargePercent ?? nativeBattery.ChargePercent;
        bool? isCharging = lhmBattery.IsCharging ?? nativeBattery.IsCharging;
        string? statusText = !string.IsNullOrWhiteSpace(lhmBattery.StatusText)
            ? lhmBattery.StatusText
            : nativeBattery.StatusText;

        return new BatteryTelemetry(
            IsPresent: true,
            ChargePercent: chargePercent,
            PowerWatts: powerWatts,
            IsCharging: isCharging,
            StatusText: statusText);
    }

    private static string NormalizeDeviceText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return new string(value.Where(char.IsLetterOrDigit).ToArray());
    }

    private static int CountSharedTokens(string left, string right)
    {
        string[] leftTokens = left.Split([' ', '_', '-', '\\', '/', '&'], StringSplitOptions.RemoveEmptyEntries);
        string[] rightTokens = right.Split([' ', '_', '-', '\\', '/', '&'], StringSplitOptions.RemoveEmptyEntries);

        int matches = 0;
        foreach (string lt in leftTokens)
        {
            if (lt.Length < 3)
            {
                continue;
            }

            if (rightTokens.Any(rt => rt.Equals(lt, StringComparison.OrdinalIgnoreCase)))
            {
                matches++;
            }
        }

        return matches;
    }

    private static double? GetAt(IReadOnlyList<double?> list, int index)
    {
        return index >= 0 && index < list.Count ? list[index] : null;
    }
}
