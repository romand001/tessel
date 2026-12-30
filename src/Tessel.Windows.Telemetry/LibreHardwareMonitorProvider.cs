using System.Globalization;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Storage device temperature discovered by LibreHardwareMonitor for correlation with PhysicalDisk counters.
/// </summary>
public sealed record LhmStorageTemperature(string Name, string Identifier, double TemperatureC);

/// <summary>
/// Sensor snapshot produced by <see cref="LibreHardwareMonitorProvider"/> using the PawnIO driver backend.
/// </summary>
public sealed record LibreHardwareSnapshot(
    bool HasHardwareSensors,
    string? CpuName,
    double? CpuPackageTempC,
    double? CpuPackagePowerWatts,
    double? CpuClockMHz,
    double? CpuLoadPercent,
    IReadOnlyList<double?> CpuCoreClocksMHz,
    IReadOnlyList<double?> CpuCoreTempsC,
    IReadOnlyList<double?> CpuCorePowersWatts,
    string? GpuName,
    double? GpuUtilizationPercent,
    double? GpuCoreClockMHz,
    double? GpuTempC,
    double? GpuHotspotTempC,
    double? GpuPowerWatts,
    double? GpuVramUsedMB,
    double? GpuVramTotalMB,
    double? GpuSharedMemoryUsedMB,
    IReadOnlyList<LhmStorageTemperature> StorageTemperatures,
    IReadOnlyList<FanReading> Fans,
    IReadOnlyList<TemperatureReading> Temperatures,
    BatteryTelemetry? Battery);

/// <summary>
/// Reads hardware temperatures, clocks, power draw, fans, GPU metrics, and battery sensors
/// defensively via LibreHardwareMonitorLib (PawnIO backend, never WinRing0).
/// </summary>
public sealed class LibreHardwareMonitorProvider : IDisposable
{
    private static readonly Regex TrailingIndexRegex = new(@"(?:#|Core\s+#?)(\d+)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _sync = new();
    private readonly UpdateVisitor _visitor = new();
    private Computer? _primaryComputer;
    private Computer? _secondaryComputer;
    private volatile bool _primaryOpened;
    private volatile bool _secondaryOpened;
    private int _bgInitStarted;
    private volatile bool _disposed;

    public LibreHardwareMonitorProvider(bool eagerInitialize = false)
    {
        if (eagerInitialize)
        {
            TryInitializePrimaryComputer();
            TryInitializeSecondaryComputer();
        }
    }

    /// <summary>
    /// Raised once Phase 1 (CPU + GPU) or Phase 2 (Motherboard + Storage + Battery + Controller)
    /// background hardware initialization finishes and sensors are ready to sample.
    /// </summary>
    public event EventHandler? SensorsReady;

    /// <summary>
    /// True once at least Phase 1 (CPU + GPU) of the underlying PawnIO / LibreHardwareMonitor handle has opened.
    /// </summary>
    public bool IsReady => _primaryOpened && !_disposed;

    /// <summary>
    /// True once Phase 2 (Motherboard + Storage + Battery + Controller) has also finished opening.
    /// </summary>
    public bool IsSecondaryReady => _secondaryOpened && !_disposed;

    /// <summary>
    /// Begins opening hardware sensors in two background phases without blocking startup:
    /// Phase 1 opens CPU + GPU first so core temps/watts/VRAM stream rapidly; Phase 2 opens
    /// Motherboard + Storage + Battery + Controller afterward. Safe to invoke repeatedly.
    /// </summary>
    public void StartBackgroundInitialize()
    {
        if (_disposed || (_primaryOpened && _secondaryOpened)) return;
        if (Interlocked.CompareExchange(ref _bgInitStarted, 1, 0) != 0) return;

        _ = Task.Run(() =>
        {
            // Phase 1: Fast core sensors (CPU + GPU)
            bool primaryReady = false;
            lock (_sync)
            {
                if (_disposed) return;
                if (!_primaryOpened)
                {
                    TryInitializePrimaryComputer();
                }
                primaryReady = _primaryOpened;
            }

            if (_disposed)
            {
                CloseAllComputersSafe();
                return;
            }

            if (primaryReady)
            {
                SensorsReady?.Invoke(this, EventArgs.Empty);
            }

            // Phase 2: Secondary board, storage SMART/NVMe, battery, and fan controllers
            bool secondaryReady = false;
            lock (_sync)
            {
                if (_disposed) return;
                if (!_secondaryOpened)
                {
                    TryInitializeSecondaryComputer();
                }
                secondaryReady = _secondaryOpened;
            }

            if (_disposed)
            {
                CloseAllComputersSafe();
                return;
            }

            if (secondaryReady)
            {
                SensorsReady?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    /// <summary>
    /// Samples sensors immediately if already initialized; otherwise kicks off two-phase background
    /// initialization and returns an empty snapshot so first paint and fast OS telemetry never block.
    /// </summary>
    public LibreHardwareSnapshot SampleNonBlocking()
    {
        if (_disposed)
        {
            return EmptySnapshot();
        }

        if (!_primaryOpened)
        {
            StartBackgroundInitialize();
            return EmptySnapshot();
        }

        // Non-blocking lock acquisition avoids stalling telemetry ticks while Phase 2 opens in the background
        if (!Monitor.TryEnter(_sync, 0))
        {
            return EmptySnapshot();
        }

        try
        {
            if (_disposed)
            {
                return EmptySnapshot();
            }

            return RefreshAndExtractLocked();
        }
        finally
        {
            Monitor.Exit(_sync);
        }
    }

    /// <summary>
    /// Updates enabled hardware groups defensively and extracts all available sensor metrics.
    /// Never throws on non-elevated sessions or unsupported hardware.
    /// </summary>
    public LibreHardwareSnapshot Sample()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return EmptySnapshot();
            }

            if (!_primaryOpened)
            {
                TryInitializePrimaryComputer();
            }

            if (!_secondaryOpened)
            {
                TryInitializeSecondaryComputer();
            }

            return RefreshAndExtractLocked();
        }
    }

    /// <summary>
    /// Signals disposal immediately without blocking the caller on an in-flight <c>Computer.Open()</c>.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _primaryOpened = false;
        _secondaryOpened = false;

        // Close immediately if uncontended; otherwise the active background init task closes on exit
        if (Monitor.TryEnter(_sync, 0))
        {
            try
            {
                CloseComputersLocked();
            }
            finally
            {
                Monitor.Exit(_sync);
            }
        }
    }

    private LibreHardwareSnapshot RefreshAndExtractLocked()
    {
        if (_primaryComputer is null && _secondaryComputer is null)
        {
            return EmptySnapshot();
        }

        var combined = new List<IHardware>();

        if (_primaryComputer is not null && _primaryOpened)
        {
            try { _primaryComputer.Accept(_visitor); } catch { /* partial reads remain valid */ }
            try { combined.AddRange(_primaryComputer.Hardware); } catch { /* ignore */ }
        }

        if (_secondaryComputer is not null && _secondaryOpened)
        {
            try { _secondaryComputer.Accept(_visitor); } catch { /* partial reads remain valid */ }
            try { combined.AddRange(_secondaryComputer.Hardware); } catch { /* ignore */ }
        }

        return combined.Count > 0 ? ExtractSnapshotFromHardware(combined) : EmptySnapshot();
    }

    private void TryInitializePrimaryComputer()
    {
        try
        {
            var computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMemoryEnabled = false,
                IsMotherboardEnabled = false,
                IsControllerEnabled = false,
                IsStorageEnabled = false,
                IsNetworkEnabled = false,
                IsBatteryEnabled = false
            };

            computer.Open();
            if (_disposed)
            {
                try { computer.Close(); } catch { /* ignore */ }
                return;
            }

            _primaryComputer = computer;
            _primaryOpened = true;
        }
        catch
        {
            _primaryComputer = null;
            _primaryOpened = false;
        }
    }

    private void TryInitializeSecondaryComputer()
    {
        try
        {
            var computer = new Computer
            {
                IsCpuEnabled = false,
                IsGpuEnabled = false,
                IsMemoryEnabled = false,
                IsMotherboardEnabled = true,
                IsControllerEnabled = true,
                IsStorageEnabled = true,
                IsNetworkEnabled = false,
                IsBatteryEnabled = true
            };

            computer.Open();
            if (_disposed)
            {
                try { computer.Close(); } catch { /* ignore */ }
                return;
            }

            _secondaryComputer = computer;
            _secondaryOpened = true;
        }
        catch
        {
            _secondaryComputer = null;
            _secondaryOpened = false;
        }
    }

    private void CloseAllComputersSafe()
    {
        lock (_sync)
        {
            CloseComputersLocked();
        }
    }

    private void CloseComputersLocked()
    {
        if (_primaryComputer is not null)
        {
            try { _primaryComputer.Close(); } catch { /* ignore teardown errors */ }
            _primaryComputer = null;
        }

        if (_secondaryComputer is not null)
        {
            try { _secondaryComputer.Close(); } catch { /* ignore teardown errors */ }
            _secondaryComputer = null;
        }
    }

    /// <summary>
    /// Extracts a normalized sensor snapshot from an enumerated set of LibreHardwareMonitor hardware nodes.
    /// Exposed internally so non-elevated tests can verify Ryzen/Radeon sensor routing deterministically.
    /// </summary>
    internal static LibreHardwareSnapshot ExtractSnapshotFromHardware(IEnumerable<IHardware> hardwareList)
    {
        string? cpuName = null;
        double? cpuPackageTempC = null;
        double? cpuPackagePowerWatts = null;
        double? cpuLoadPercent = null;
        var cpuClocksByIndex = new SortedDictionary<int, double>();
        var cpuEffectiveClocksByIndex = new SortedDictionary<int, double>();
        var cpuTempsByIndex = new SortedDictionary<int, double>();
        var cpuPowersByIndex = new SortedDictionary<int, double>();
        var allPrimaryCoreClocks = new List<double>();
        var allEffectiveCoreClocks = new List<double>();
        var allCpuCoreTemps = new List<double>();

        var gpuCandidates = new List<GpuCandidate>();
        var storageTemps = new List<LhmStorageTemperature>();
        var fans = new List<FanReading>();
        var temperatures = new List<TemperatureReading>();
        var seenTempKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFanNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        BatteryTelemetry? battery = null;
        bool hasAnySensor = false;

        foreach (IHardware hardware in hardwareList)
        {
            try
            {
                switch (hardware.HardwareType)
                {
                    case HardwareType.Cpu:
                        ExtractCpu(
                            hardware,
                            ref cpuName,
                            ref cpuPackageTempC,
                            ref cpuPackagePowerWatts,
                            ref cpuLoadPercent,
                            cpuClocksByIndex,
                            cpuEffectiveClocksByIndex,
                            cpuTempsByIndex,
                            cpuPowersByIndex,
                            allPrimaryCoreClocks,
                            allEffectiveCoreClocks,
                            allCpuCoreTemps,
                            temperatures,
                            seenTempKeys,
                            ref hasAnySensor);
                        break;

                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                    case HardwareType.GpuIntel:
                        GpuCandidate? gpu = ExtractGpu(hardware, fans, seenFanNames, temperatures, seenTempKeys, ref hasAnySensor);
                        if (gpu is not null)
                        {
                            gpuCandidates.Add(gpu);
                        }
                        break;

                    case HardwareType.Storage:
                        ExtractStorage(hardware, storageTemps, temperatures, seenTempKeys, ref hasAnySensor);
                        break;

                    case HardwareType.Battery:
                        BatteryTelemetry? parsedBattery = ExtractBattery(hardware, ref hasAnySensor);
                        if (parsedBattery is not null)
                        {
                            battery = parsedBattery;
                        }
                        break;

                    case HardwareType.Motherboard:
                    case HardwareType.SuperIO:
                    case HardwareType.Cooler:
                    case HardwareType.EmbeddedController:
                        ExtractBoardAndCooling(hardware, fans, seenFanNames, temperatures, seenTempKeys, ref hasAnySensor);
                        break;
                }
            }
            catch
            {
                // Ignore individual hardware group failures
            }
        }

        // Fall back to peak core temperature if CPU package sensor was not exposed
        if (cpuPackageTempC is null && allCpuCoreTemps.Count > 0)
        {
            cpuPackageTempC = allCpuCoreTemps.Max();
        }

        // Prefer primary per-core clocks over (Effective) clocks when computing aggregate and per-core frequencies
        foreach ((int idx, double effClock) in cpuEffectiveClocksByIndex)
        {
            if (!cpuClocksByIndex.ContainsKey(idx))
            {
                cpuClocksByIndex[idx] = effClock;
            }
        }

        double? cpuClockMHz = allPrimaryCoreClocks.Count > 0
            ? allPrimaryCoreClocks.Average()
            : (allEffectiveCoreClocks.Count > 0 ? allEffectiveCoreClocks.Average() : null);

        double?[] coreClocks = BuildIndexedArray(cpuClocksByIndex);
        double?[] coreTemps = BuildIndexedArray(cpuTempsByIndex);
        double?[] corePowers = BuildIndexedArray(cpuPowersByIndex);

        GpuCandidate? bestGpu = SelectPrimaryGpu(gpuCandidates);

        return new LibreHardwareSnapshot(
            HasHardwareSensors: hasAnySensor,
            CpuName: cpuName,
            CpuPackageTempC: cpuPackageTempC,
            CpuPackagePowerWatts: cpuPackagePowerWatts,
            CpuClockMHz: cpuClockMHz,
            CpuLoadPercent: cpuLoadPercent,
            CpuCoreClocksMHz: coreClocks,
            CpuCoreTempsC: coreTemps,
            CpuCorePowersWatts: corePowers,
            GpuName: bestGpu?.Name,
            GpuUtilizationPercent: bestGpu?.UtilizationPercent,
            GpuCoreClockMHz: bestGpu?.CoreClockMHz,
            GpuTempC: bestGpu?.TemperatureC,
            GpuHotspotTempC: bestGpu?.HotspotTempC,
            GpuPowerWatts: bestGpu?.PowerWatts,
            GpuVramUsedMB: bestGpu?.VramUsedMB,
            GpuVramTotalMB: bestGpu?.VramTotalMB,
            GpuSharedMemoryUsedMB: bestGpu?.SharedMemoryUsedMB,
            StorageTemperatures: storageTemps,
            Fans: fans,
            Temperatures: temperatures,
            Battery: battery);
    }

    private static void ExtractCpu(
        IHardware hardware,
        ref string? cpuName,
        ref double? packageTempC,
        ref double? packagePowerWatts,
        ref double? cpuLoadPercent,
        SortedDictionary<int, double> clocksByIndex,
        SortedDictionary<int, double> effectiveClocksByIndex,
        SortedDictionary<int, double> tempsByIndex,
        SortedDictionary<int, double> powersByIndex,
        List<double> allPrimaryCoreClocks,
        List<double> allEffectiveCoreClocks,
        List<double> allCoreTemps,
        List<TemperatureReading> temperatures,
        HashSet<string> seenTempKeys,
        ref bool hasAnySensor)
    {
        cpuName ??= SanitizeName(hardware.Name);

        double? tctlTemp = null;
        double? cpuPkgTemp = null;
        double? fallbackCpuTemp = null;
        double? packagePower = null;
        double? fallbackPower = null;

        foreach (ISensor sensor in EnumerateAllSensors(hardware))
        {
            double? value = ReadSensorValue(sensor);
            if (value is null)
            {
                continue;
            }

            string name = sensor.Name ?? string.Empty;

            switch (sensor.SensorType)
            {
                case SensorType.Temperature:
                    // Unprivileged/uninitialized thermal sensors report 0.0°C or negative values; treat as unavailable
                    if (value.Value <= 0.0)
                    {
                        break;
                    }

                    hasAnySensor = true;
                    if (name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                    {
                        tctlTemp ??= value.Value;
                        AddTemperature(temperatures, seenTempKeys, "CPU", name, value.Value);
                    }
                    else if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                    {
                        cpuPkgTemp ??= value.Value;
                        AddTemperature(temperatures, seenTempKeys, "CPU", name, value.Value);
                    }
                    else if (name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                    {
                        allCoreTemps.Add(value.Value);
                        if (TryParseIndex(name, out int coreIdx) && !tempsByIndex.ContainsKey(coreIdx))
                        {
                            tempsByIndex[coreIdx] = value.Value;
                        }
                    }
                    else
                    {
                        fallbackCpuTemp ??= value.Value;
                        if (name.Contains("CCD", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("SoC", StringComparison.OrdinalIgnoreCase))
                        {
                            AddTemperature(temperatures, seenTempKeys, "CPU", name, value.Value);
                        }
                    }
                    break;

                case SensorType.Power:
                    // Unprivileged/uninitialized CPU power MSRs report 0.0 W; treat <= 0 as unavailable
                    if (value.Value > 0.0)
                    {
                        hasAnySensor = true;
                        if (name.Equals("Package", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("CPU Package", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("Package Power", StringComparison.OrdinalIgnoreCase))
                        {
                            packagePower ??= value.Value;
                        }
                        else if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                        {
                            packagePower ??= value.Value;
                        }
                        else if (name.Contains("Core", StringComparison.OrdinalIgnoreCase) &&
                                 TryParseIndex(name, out int powerCoreIdx))
                        {
                            // Route indexed per-core power sensors (e.g., AMD Core #1 (SMU)) away from package fallback
                            if (!powersByIndex.ContainsKey(powerCoreIdx))
                            {
                                powersByIndex[powerCoreIdx] = value.Value;
                            }
                        }
                        else
                        {
                            fallbackPower ??= value.Value;
                        }
                    }
                    break;

                case SensorType.Clock:
                    if (value.Value > 0 && !name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAnySensor = true;
                        bool isAverageSensor = name.Contains("Average", StringComparison.OrdinalIgnoreCase);
                        bool isEffectiveSensor = name.Contains("Effective", StringComparison.OrdinalIgnoreCase);

                        if (!isAverageSensor && name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                        {
                            if (isEffectiveSensor)
                            {
                                allEffectiveCoreClocks.Add(value.Value);
                                if (TryParseIndex(name, out int effIdx) && !effectiveClocksByIndex.ContainsKey(effIdx))
                                {
                                    effectiveClocksByIndex[effIdx] = value.Value;
                                }
                            }
                            else
                            {
                                allPrimaryCoreClocks.Add(value.Value);
                                if (TryParseIndex(name, out int coreIdx) && !clocksByIndex.ContainsKey(coreIdx))
                                {
                                    clocksByIndex[coreIdx] = value.Value;
                                }
                            }
                        }
                    }
                    break;

                case SensorType.Load:
                    if (name.Contains("CPU Total", StringComparison.OrdinalIgnoreCase))
                    {
                        cpuLoadPercent ??= Math.Clamp(value.Value, 0.0, 100.0);
                    }
                    break;
            }
        }

        packageTempC ??= tctlTemp ?? cpuPkgTemp ?? fallbackCpuTemp;
        packagePowerWatts ??= packagePower ?? fallbackPower;
    }

    private static GpuCandidate? ExtractGpu(
        IHardware hardware,
        List<FanReading> fans,
        HashSet<string> seenFanNames,
        List<TemperatureReading> temperatures,
        HashSet<string> seenTempKeys,
        ref bool hasAnySensor)
    {
        string name = SanitizeName(hardware.Name) ?? "GPU";
        double? load = null;
        double? clock = null;
        double? coreTemp = null;
        double? hotspotTemp = null;
        double? fallbackTemp = null;
        double? power = null;
        double? vramUsed = null;
        double? vramTotal = null;
        double? sharedUsed = null;
        int score = hardware.HardwareType == HardwareType.GpuNvidia ? 2 : 1;

        foreach (ISensor sensor in EnumerateAllSensors(hardware))
        {
            double? value = ReadSensorValue(sensor);
            if (value is null)
            {
                continue;
            }

            string sName = sensor.Name ?? string.Empty;

            switch (sensor.SensorType)
            {
                case SensorType.Load:
                    if (sName.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                        sName.Equals("D3D 3D", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAnySensor = true;
                        double clamped = Math.Clamp(value.Value, 0.0, 100.0);
                        if (sName.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
                        {
                            load = clamped;
                        }
                        else
                        {
                            load ??= clamped;
                        }
                    }
                    break;

                case SensorType.Clock:
                    if (value.Value > 0 &&
                        (sName.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                         sName.Contains("Graphics", StringComparison.OrdinalIgnoreCase)))
                    {
                        hasAnySensor = true;
                        clock ??= value.Value;
                    }
                    break;

                case SensorType.Temperature:
                    if (value.Value <= 0.0)
                    {
                        break;
                    }

                    hasAnySensor = true;
                    if (sName.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Hotspot", StringComparison.OrdinalIgnoreCase))
                    {
                        hotspotTemp ??= value.Value;
                        AddTemperature(temperatures, seenTempKeys, "GPU", sName, value.Value);
                    }
                    else if (sName.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                             sName.Contains("GPU Edge", StringComparison.OrdinalIgnoreCase) ||
                             sName.Contains("GPU VR", StringComparison.OrdinalIgnoreCase) == false && sName.Contains("Core", StringComparison.OrdinalIgnoreCase))
                    {
                        coreTemp ??= value.Value;
                        AddTemperature(temperatures, seenTempKeys, "GPU", sName, value.Value);
                    }
                    else
                    {
                        fallbackTemp ??= value.Value;
                        AddTemperature(temperatures, seenTempKeys, "GPU", sName, value.Value);
                    }
                    break;

                case SensorType.Power:
                    if (value.Value > 0.0)
                    {
                        hasAnySensor = true;
                        if (sName.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                            sName.Contains("GPU Power", StringComparison.OrdinalIgnoreCase) ||
                            sName.Contains("ASIC", StringComparison.OrdinalIgnoreCase))
                        {
                            power = value.Value;
                        }
                        else
                        {
                            power ??= value.Value;
                        }
                    }
                    break;

                case SensorType.SmallData:
                case SensorType.Data:
                    double mb = sensor.SensorType == SensorType.Data ? value.Value * 1024.0 : value.Value;
                    if (mb >= 0)
                    {
                        if (sName.Contains("GPU Memory Used", StringComparison.OrdinalIgnoreCase) ||
                            sName.Contains("D3D Dedicated Memory Used", StringComparison.OrdinalIgnoreCase))
                        {
                            hasAnySensor = true;
                            if (sName.Contains("GPU Memory Used", StringComparison.OrdinalIgnoreCase))
                            {
                                vramUsed = mb;
                            }
                            else
                            {
                                vramUsed ??= mb;
                            }
                        }
                        else if (sName.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase))
                        {
                            hasAnySensor = true;
                            vramTotal ??= mb;
                        }
                        else if (sName.Contains("Shared Memory Used", StringComparison.OrdinalIgnoreCase))
                        {
                            hasAnySensor = true;
                            sharedUsed ??= mb;
                        }
                    }
                    break;

                case SensorType.Fan:
                    if (value.Value > 0)
                    {
                        hasAnySensor = true;
                        AddFan(fans, seenFanNames, $"{name} {sName}".Trim(), value.Value);
                    }
                    break;
            }
        }

        double? finalTemp = coreTemp ?? fallbackTemp;
        if (load is null && clock is null && finalTemp is null && power is null && vramUsed is null)
        {
            return null;
        }

        if (finalTemp is not null) score += 2;
        if (vramTotal is not null && vramTotal.Value > 0) score += 1;
        if (load is not null && load.Value > 0) score += 1;

        return new GpuCandidate(
            name,
            score,
            load,
            clock,
            finalTemp,
            hotspotTemp,
            power,
            vramUsed,
            vramTotal,
            sharedUsed);
    }

    private static void ExtractStorage(
        IHardware hardware,
        List<LhmStorageTemperature> storageTemps,
        List<TemperatureReading> temperatures,
        HashSet<string> seenTempKeys,
        ref bool hasAnySensor)
    {
        string driveName = SanitizeName(hardware.Name) ?? "Storage";
        string identifier = hardware.Identifier?.ToString() ?? string.Empty;
        double? driveTemp = null;

        foreach (ISensor sensor in EnumerateAllSensors(hardware))
        {
            if (sensor.SensorType != SensorType.Temperature)
            {
                continue;
            }

            double? value = ReadSensorValue(sensor);
            if (value is null || value.Value <= 0.0)
            {
                continue;
            }

            hasAnySensor = true;
            string sName = sensor.Name ?? "Temperature";
            if (driveTemp is null || sName.Equals("Temperature", StringComparison.OrdinalIgnoreCase))
            {
                driveTemp = value.Value;
            }
        }

        if (driveTemp is double temp)
        {
            storageTemps.Add(new LhmStorageTemperature(driveName, identifier, temp));
            AddTemperature(temperatures, seenTempKeys, "SSD", driveName, temp);
        }
    }

    private static BatteryTelemetry? ExtractBattery(IHardware hardware, ref bool hasAnySensor)
    {
        double? chargePercent = null;
        double? chargeRateWatts = null;
        double? dischargeRateWatts = null;
        double? genericPowerWatts = null;
        double? currentAmps = null;

        foreach (ISensor sensor in EnumerateAllSensors(hardware))
        {
            double? value = ReadSensorValue(sensor);
            if (value is null)
            {
                continue;
            }

            string sName = sensor.Name ?? string.Empty;
            switch (sensor.SensorType)
            {
                case SensorType.Level:
                    if (sName.Contains("Charge", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Level", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAnySensor = true;
                        chargePercent = Math.Clamp(value.Value, 0.0, 100.0);
                    }
                    break;

                case SensorType.Power:
                    hasAnySensor = true;
                    if (sName.Contains("Discharge", StringComparison.OrdinalIgnoreCase))
                    {
                        dischargeRateWatts = Math.Abs(value.Value);
                    }
                    else if (sName.Contains("Charge", StringComparison.OrdinalIgnoreCase))
                    {
                        chargeRateWatts = Math.Abs(value.Value);
                    }
                    else
                    {
                        genericPowerWatts = value.Value;
                    }
                    break;

                case SensorType.Current:
                    if (sName.Contains("Charge", StringComparison.OrdinalIgnoreCase) ||
                        sName.Contains("Current", StringComparison.OrdinalIgnoreCase))
                    {
                        currentAmps = value.Value;
                    }
                    break;
            }
        }

        if (chargePercent is null && chargeRateWatts is null && dischargeRateWatts is null && genericPowerWatts is null)
        {
            return null;
        }

        bool? isCharging = null;
        double? powerWatts = null;

        if (chargeRateWatts is double cr && cr > 0.05)
        {
            isCharging = true;
            powerWatts = cr;
        }
        else if (dischargeRateWatts is double dr && dr > 0.05)
        {
            isCharging = false;
            powerWatts = dr;
        }
        else if (genericPowerWatts is double gp)
        {
            powerWatts = Math.Abs(gp);
            if (gp > 0.05) isCharging = true;
            else if (gp < -0.05) isCharging = false;
        }
        else if (chargeRateWatts is not null || dischargeRateWatts is not null)
        {
            powerWatts = Math.Abs(chargeRateWatts ?? dischargeRateWatts ?? 0.0);
        }

        if (isCharging is null && currentAmps is double amps && Math.Abs(amps) > 0.01)
        {
            isCharging = amps > 0;
        }

        string status = isCharging switch
        {
            true => "Charging",
            false => "Discharging",
            null => chargePercent >= 99.0 ? "Full" : "AC Power"
        };

        return new BatteryTelemetry(
            IsPresent: true,
            ChargePercent: chargePercent,
            PowerWatts: powerWatts is double w ? Math.Abs(w) : null,
            IsCharging: isCharging,
            StatusText: status);
    }

    private static void ExtractBoardAndCooling(
        IHardware hardware,
        List<FanReading> fans,
        HashSet<string> seenFanNames,
        List<TemperatureReading> temperatures,
        HashSet<string> seenTempKeys,
        ref bool hasAnySensor)
    {
        string source = SanitizeName(hardware.Name) ?? hardware.HardwareType.ToString();

        foreach (ISensor sensor in EnumerateAllSensors(hardware))
        {
            double? value = ReadSensorValue(sensor);
            if (value is null)
            {
                continue;
            }

            string sName = sensor.Name ?? string.Empty;
            if (sensor.SensorType == SensorType.Fan && value.Value > 0)
            {
                hasAnySensor = true;
                AddFan(fans, seenFanNames, sName, value.Value);
            }
            else if (sensor.SensorType == SensorType.Temperature && value.Value is > 0.0 and < 150.0)
            {
                hasAnySensor = true;
                AddTemperature(temperatures, seenTempKeys, source, sName, value.Value);
            }
        }
    }

    private static IEnumerable<ISensor> EnumerateAllSensors(IHardware hardware)
    {
        ISensor[]? sensors = null;
        try
        {
            sensors = hardware.Sensors;
        }
        catch
        {
            // Ignore
        }

        if (sensors is not null)
        {
            foreach (ISensor s in sensors)
            {
                yield return s;
            }
        }

        IHardware[]? subHardware = null;
        try
        {
            subHardware = hardware.SubHardware;
        }
        catch
        {
            // Ignore
        }

        if (subHardware is not null)
        {
            foreach (IHardware sub in subHardware)
            {
                foreach (ISensor s in EnumerateAllSensors(sub))
                {
                    yield return s;
                }
            }
        }
    }

    private static double? ReadSensorValue(ISensor sensor)
    {
        try
        {
            float? raw = sensor.Value;
            if (raw is null || !float.IsFinite(raw.Value))
            {
                return null;
            }

            return raw.Value;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseIndex(string sensorName, out int index)
    {
        Match match = TrailingIndexRegex.Match(sensorName);
        if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            // LHM typically numbers CPU cores 1-based (#1..#N); normalize to 0-based when >= 1 if needed,
            // but preserve exact order via SortedDictionary
            index = parsed > 0 ? parsed - 1 : 0;
            return true;
        }

        index = 0;
        return false;
    }

    private static double?[] BuildIndexedArray(SortedDictionary<int, double> map)
    {
        if (map.Count == 0)
        {
            return Array.Empty<double?>();
        }

        int maxKey = map.Keys.Max();
        var result = new double?[maxKey + 1];
        foreach ((int idx, double val) in map)
        {
            result[idx] = val;
        }

        return result;
    }

    private static GpuCandidate? SelectPrimaryGpu(List<GpuCandidate> candidates)
    {
        if (candidates.Count == 0)
        {
            return null;
        }

        return candidates
            .OrderByDescending(c => c.Score)
            .First();
    }

    private static void AddTemperature(
        List<TemperatureReading> list,
        HashSet<string> seenKeys,
        string source,
        string label,
        double tempC)
    {
        string cleanLabel = string.IsNullOrWhiteSpace(label) ? source : label.Trim();
        string key = $"{source}|{cleanLabel}";
        if (seenKeys.Add(key))
        {
            list.Add(new TemperatureReading(source, cleanLabel, tempC));
        }
    }

    private static void AddFan(List<FanReading> fans, HashSet<string> seenNames, string name, double rpm)
    {
        string cleanName = string.IsNullOrWhiteSpace(name) ? $"Fan {fans.Count + 1}" : name.Trim();
        if (seenNames.Add(cleanName))
        {
            fans.Add(new FanReading(cleanName, rpm));
        }
    }

    private static string? SanitizeName(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public static LibreHardwareSnapshot EmptySnapshot() => new(
        HasHardwareSensors: false,
        CpuName: null,
        CpuPackageTempC: null,
        CpuPackagePowerWatts: null,
        CpuClockMHz: null,
        CpuLoadPercent: null,
        CpuCoreClocksMHz: Array.Empty<double?>(),
        CpuCoreTempsC: Array.Empty<double?>(),
        CpuCorePowersWatts: Array.Empty<double?>(),
        GpuName: null,
        GpuUtilizationPercent: null,
        GpuCoreClockMHz: null,
        GpuTempC: null,
        GpuHotspotTempC: null,
        GpuPowerWatts: null,
        GpuVramUsedMB: null,
        GpuVramTotalMB: null,
        GpuSharedMemoryUsedMB: null,
        StorageTemperatures: Array.Empty<LhmStorageTemperature>(),
        Fans: Array.Empty<FanReading>(),
        Temperatures: Array.Empty<TemperatureReading>(),
        Battery: null);

    private sealed record GpuCandidate(
        string Name,
        int Score,
        double? UtilizationPercent,
        double? CoreClockMHz,
        double? TemperatureC,
        double? HotspotTempC,
        double? PowerWatts,
        double? VramUsedMB,
        double? VramTotalMB,
        double? SharedMemoryUsedMB);

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer)
        {
            computer.Traverse(this);
        }

        public void VisitHardware(IHardware hardware)
        {
            try
            {
                hardware.Update();
            }
            catch
            {
                // Keep polling remaining hardware when an individual node fails
            }

            try
            {
                foreach (IHardware subHardware in hardware.SubHardware)
                {
                    subHardware.Accept(this);
                }
            }
            catch
            {
                // Ignore sub-hardware traversal errors
            }
        }

        public void VisitSensor(ISensor sensor) { }

        public void VisitParameter(IParameter parameter) { }
    }
}
