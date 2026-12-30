using System.Diagnostics;
using System.Globalization;
using Tessel.Core;

namespace Tessel.Linux.Telemetry;

/// <summary>
/// Unprivileged native Linux hardware telemetry provider reading <c>/proc</c>, <c>/sys</c>
/// (<c>cpufreq</c>, <c>hwmon</c>, <c>thermal_zone</c>, <c>powercap/intel-rapl</c>, <c>power_supply</c>,
/// <c>drm</c>, <c>accel</c>), and runtime-loaded NVIDIA NVML (<c>libnvidia-ml.so.1</c>).
/// Degrades missing or restricted sensors cleanly to <see langword="null"/> without throwing.
/// </summary>
public sealed class LinuxTelemetryProvider : ITelemetryProvider
{
    private readonly record struct DiskSample(ulong ReadSectors, ulong WriteSectors, ulong IoMs);
    private readonly record struct NetSample(ulong RxBytes, ulong TxBytes);

    private readonly object _sync = new();
    private readonly string _procRoot;
    private readonly string _sysRoot;
    private readonly bool _lazyLoadNvml;
    private INvmlProvider? _nvml;
    private bool _nvmlInitialized;
    private bool _ownsNvml;

    private bool _topologyInitialized;
    private string _cpuName = "CPU";
    private int _physicalCoreCount = 1;
    private int _logicalThreadCount = 1;
    private List<List<int>> _physicalCoreGroups = new();

    private LinuxCpuTimes? _prevTotalCpu;
    private List<LinuxCpuTimes> _prevPerCpu = new();
    private Dictionary<string, DiskSample> _prevDisks = new(StringComparer.Ordinal);
    private Dictionary<string, NetSample> _prevNet = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _prevRaplDomains = new(StringComparer.Ordinal);
    private ulong? _prevNpuBusyUs;
    private long _prevSampleTimestamp;
    private bool _disposed;

    public LinuxTelemetryProvider()
        : this("/proc", "/sys", nvml: null, ownsNvml: true, lazyLoadNvml: true)
    {
    }

    /// <summary>
    /// Creates a provider backed by custom <c>proc</c> and <c>sys</c> root paths and an optional NVML provider
    /// (for deterministic synthetic fixture unit testing across Linux and Windows).
    /// </summary>
    public LinuxTelemetryProvider(
        string procRoot,
        string sysRoot,
        INvmlProvider? nvml = null,
        bool ownsNvml = false,
        bool lazyLoadNvml = false)
    {
        _procRoot = procRoot;
        _sysRoot = sysRoot;
        _nvml = nvml;
        _ownsNvml = ownsNvml;
        _lazyLoadNvml = lazyLoadNvml && nvml is null;
        _nvmlInitialized = !_lazyLoadNvml;
    }

    /// <summary>
    /// Exposes the shared NVML handle without forcing eager driver initialization during construction.
    /// </summary>
    public INvmlProvider? SharedNvml => _nvml;

    /// <summary>
    /// Returns the shared NVML handle, loading <c>libnvidia-ml.so.1</c> lazily on first background use.
    /// </summary>
    public INvmlProvider? GetOrLoadNvml()
    {
        lock (_sync)
        {
            if (_disposed) return null;
            EnsureNvmlInitializedLocked();
            return _nvml;
        }
    }

    public Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.Run(() => SampleSync(), ct);
    }

    private void EnsureTopologyInitializedLocked()
    {
        if (_topologyInitialized) return;
        _topologyInitialized = true;

        string? cpuInfo = TryReadText(Path.Combine(_procRoot, "cpuinfo"));
        (_cpuName, _physicalCoreGroups, _logicalThreadCount) = LinuxProcParsers.ParseCpuTopology(
            cpuInfo,
            _sysRoot,
            fallbackLogicalCount: Math.Max(1, Environment.ProcessorCount));
        _physicalCoreCount = Math.Max(1, _physicalCoreGroups.Count);
    }

    private void EnsureNvmlInitializedLocked()
    {
        if (_nvmlInitialized) return;
        _nvmlInitialized = true;
        if (_lazyLoadNvml)
        {
            _nvml = LinuxNvmlHandle.TryLoad();
        }
    }

    internal SystemTelemetrySnapshot SampleSync(double? overrideDeltaSeconds = null)
    {
        lock (_sync)
        {
            EnsureTopologyInitializedLocked();
            EnsureNvmlInitializedLocked();
            long nowTs = Stopwatch.GetTimestamp();
            double dtSec = overrideDeltaSeconds ?? (_prevSampleTimestamp > 0
                ? Math.Max(0.05, Stopwatch.GetElapsedTime(_prevSampleTimestamp, nowTs).TotalSeconds)
                : 1.0);
            _prevSampleTimestamp = nowTs;

            TimeSpan uptime = TimeSpan.FromSeconds(ReadUptimeSeconds());
            (int processCount, int threadCount) = ReadProcessAndThreadCounts();

            // 1. CPU utilization and per-core frequencies
            (double totalCpuPct, List<double> logicalLoads) = SampleCpuLoads();
            List<double?> perCpuClocks = ReadPerCpuClocksMhz(_logicalThreadCount);
            double? avgClock = ComputeAverage(perCpuClocks);

            // 2. Hardware sensors (hwmon + thermal_zone fallback + RAPL)
            HwmonSnapshot hwmon = ReadHwmonSensors();
            if (!hwmon.Temps.Any(t => t.Source == "CPU"))
            {
                hwmon.Temps.AddRange(ReadThermalZones());
            }

            double? cpuPkgTemp = hwmon.Temps.FirstOrDefault(t => t.Source == "CPU")?.TemperatureC;
            double? cpuPowerWatts = SampleRaplWatts(dtSec) ?? hwmon.CpuPowerWatts;

            // 3. GPU metrics (NVML primary, DRM sysfs fallback)
            GpuTelemetry gpu = ReadGpuMetrics(cpuPowerWatts);
            if (gpu.TemperatureC is double gt && !hwmon.Temps.Any(t => t.Source == "GPU"))
            {
                hwmon.Temps.Add(new TemperatureReading("GPU", "GPU Core", gt));
            }

            // 4. Build PhysicalCore and LogicalThread samples
            double?[] logicalCoreTemps = new double?[_logicalThreadCount];
            var physicalCores = new List<CoreSample>(_physicalCoreGroups.Count);

            for (int coreIdx = 0; coreIdx < _physicalCoreGroups.Count; coreIdx++)
            {
                List<int> threads = _physicalCoreGroups[coreIdx];
                double? coreTemp = hwmon.PerCoreTemps.TryGetValue(coreIdx, out double ctVal) ? ctVal : null;
                if (coreTemp.HasValue)
                {
                    foreach (int tid in threads)
                    {
                        if (tid >= 0 && tid < logicalCoreTemps.Length)
                        {
                            logicalCoreTemps[tid] = coreTemp;
                        }
                    }
                }

                if (threads.Count == 0)
                {
                    physicalCores.Add(new CoreSample(coreIdx, $"C{coreIdx}", totalCpuPct, avgClock, coreTemp));
                    continue;
                }

                double loadSum = 0.0;
                double clockSum = 0.0;
                int clockCount = 0;
                foreach (int tid in threads)
                {
                    loadSum += tid >= 0 && tid < logicalLoads.Count ? logicalLoads[tid] : 0.0;
                    if (tid >= 0 && tid < perCpuClocks.Count && perCpuClocks[tid] is double clk)
                    {
                        clockSum += clk;
                        clockCount++;
                    }
                }

                physicalCores.Add(new CoreSample(
                    coreIdx,
                    $"C{coreIdx}",
                    Math.Clamp(loadSum / threads.Count, 0.0, 100.0),
                    clockCount > 0 ? clockSum / clockCount : null,
                    coreTemp));
            }

            var logicalThreads = new List<CoreSample>(_logicalThreadCount);
            for (int i = 0; i < _logicalThreadCount; i++)
            {
                double load = i < logicalLoads.Count ? logicalLoads[i] : totalCpuPct;
                double? clk = i < perCpuClocks.Count ? perCpuClocks[i] : null;
                logicalThreads.Add(new CoreSample(i, $"T{i}", load, clk, logicalCoreTemps[i]));
            }

            var cpu = new CpuTelemetry(
                _cpuName,
                totalCpuPct,
                avgClock,
                cpuPkgTemp,
                cpuPowerWatts,
                _physicalCoreCount,
                _logicalThreadCount,
                logicalThreads,
                physicalCores);

            // 5. Memory, Battery, Storage, Network, NPU
            MemoryTelemetry memory = ReadMemoryMetrics();
            BatteryTelemetry battery = ReadBattery();
            StorageTelemetry storage = SampleStorage(dtSec, hwmon.Temps);
            NetworkTelemetry network = SampleNetwork(dtSec);
            NpuTelemetry npu = SampleNpu(dtSec);

            double? totalSysWatts = (cpuPowerWatts, gpu.PowerWatts) switch
            {
                (double c, double g) => c + g,
                _ when battery.IsPresent && battery.IsCharging == false => battery.PowerWatts,
                _ => null
            };

            var powerCooling = new PowerCoolingTelemetry(
                cpuPowerWatts,
                gpu.PowerWatts,
                totalSysWatts,
                hwmon.Fans,
                battery);

            bool hasSensors = Directory.Exists(Path.Combine(_sysRoot, "class", "hwmon")) ||
                              Directory.Exists(Path.Combine(_sysRoot, "class", "thermal")) ||
                              _nvml is not null;

            return new SystemTelemetrySnapshot(
                DateTimeOffset.UtcNow,
                uptime,
                processCount,
                threadCount,
                IsElevated: ReadIsRoot(),
                HasHardwareSensors: hasSensors,
                Cpu: cpu,
                Gpu: gpu,
                Memory: memory,
                Temperatures: hwmon.Temps,
                PowerCooling: powerCooling,
                Storage: storage,
                Network: network,
                Npu: npu);
        }
    }

    private (double TotalPct, List<double> LogicalLoads) SampleCpuLoads()
    {
        string? stat = TryReadText(Path.Combine(_procRoot, "stat"));
        if (string.IsNullOrEmpty(stat))
        {
            return (0.0, Enumerable.Repeat(0.0, _logicalThreadCount).ToList());
        }

        LinuxCpuTimes totalNow = default;
        var perNow = new List<LinuxCpuTimes>(_logicalThreadCount);

        using var reader = new StringReader(stat);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                totalNow = LinuxProcParsers.ParseCpuTimes(line.AsSpan(4));
            }
            else if (line.StartsWith("cpu", StringComparison.Ordinal))
            {
                int space = line.IndexOf(' ');
                if (space > 3 && AllAsciiDigits(line.AsSpan(3, space - 3)))
                {
                    perNow.Add(LinuxProcParsers.ParseCpuTimes(line.AsSpan(space + 1)));
                }
            }
        }

        double totalPct = _prevTotalCpu is LinuxCpuTimes prevTotal
            ? LinuxProcParsers.ComputeCpuPercent(prevTotal, totalNow)
            : 0.0;
        _prevTotalCpu = totalNow;

        var loads = new List<double>(perNow.Count);
        for (int i = 0; i < perNow.Count; i++)
        {
            double pct = i < _prevPerCpu.Count
                ? LinuxProcParsers.ComputeCpuPercent(_prevPerCpu[i], perNow[i])
                : 0.0;
            loads.Add(pct);
        }

        _prevPerCpu = perNow;
        return (totalPct, loads);
    }

    private List<double?> ReadPerCpuClocksMhz(int logicalCount)
    {
        var result = new List<double?>(logicalCount);
        for (int i = 0; i < logicalCount; i++)
        {
            string path = Path.Combine(_sysRoot, "devices", "system", "cpu", $"cpu{i}", "cpufreq", "scaling_cur_freq");
            if (TryReadDouble(path, out double khz) && khz > 0.0)
            {
                result.Add(khz / 1000.0);
            }
            else
            {
                result.Add(null);
            }
        }

        return result;
    }

    private double? SampleRaplWatts(double dtSec)
    {
        string powercapDir = Path.Combine(_sysRoot, "class", "powercap");
        if (!Directory.Exists(powercapDir)) return null;

        double totalWatts = 0.0;
        bool gotSample = false;

        foreach (string dir in SafeEnumerateDirectories(powercapDir))
        {
            string name = Path.GetFileName(dir);
            if (!name.StartsWith("intel-rapl:", StringComparison.Ordinal)) continue;
            string rest = name["intel-rapl:".Length..];
            if (rest.Contains(':') || !AllAsciiDigits(rest.AsSpan())) continue;

            if (!TryReadUlong(Path.Combine(dir, "energy_uj"), out ulong curUj)) continue;
            ulong maxRangeUj = TryReadUlong(Path.Combine(dir, "max_energy_range_uj"), out ulong mr) ? mr : 0;

            if (_prevRaplDomains.TryGetValue(name, out ulong prevUj))
            {
                ulong deltaUj;
                if (curUj >= prevUj)
                {
                    deltaUj = curUj - prevUj;
                }
                else if (maxRangeUj > prevUj)
                {
                    deltaUj = (maxRangeUj - prevUj) + curUj;
                }
                else
                {
                    _prevRaplDomains[name] = curUj;
                    continue;
                }

                totalWatts += (deltaUj / 1_000_000.0) / dtSec;
                gotSample = true;
            }

            _prevRaplDomains[name] = curUj;
        }

        return gotSample ? Math.Clamp(totalWatts, 0.0, 2000.0) : null;
    }

    private MemoryTelemetry ReadMemoryMetrics()
    {
        string? raw = TryReadText(Path.Combine(_procRoot, "meminfo"));
        var m = LinuxProcParsers.ParseMemInfo(raw);
        return new MemoryTelemetry(
            m.UsedGB,
            m.TotalGB,
            m.AvailableGB,
            m.CommittedGB,
            m.CommitLimitGB,
            m.CachedGB,
            m.UsedPercent);
    }

    private sealed class HwmonSnapshot
    {
        public List<TemperatureReading> Temps { get; } = new();
        public List<FanReading> Fans { get; } = new();
        public Dictionary<int, double> PerCoreTemps { get; } = new();
        public double? CpuPowerWatts { get; set; }
    }

    private HwmonSnapshot ReadHwmonSensors()
    {
        var snap = new HwmonSnapshot();
        string hwmonRoot = Path.Combine(_sysRoot, "class", "hwmon");
        if (!Directory.Exists(hwmonRoot)) return snap;

        string[] dirs = SafeEnumerateDirectories(hwmonRoot).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        foreach (string dir in dirs)
        {
            string chip = (TryReadText(Path.Combine(dir, "name")) ?? string.Empty).Trim();
            string source = chip switch
            {
                "coretemp" or "k10temp" or "zenpower" or "cpu_thermal" or "amd_energy" or "zenergy" => "CPU",
                "amdgpu" or "nouveau" or "i915" or "xe" => "GPU",
                "nvme" or "drivetemp" => "Storage",
                _ => "System"
            };

            // Enumerate actual hwmon sensor files instead of probing 56 speculative paths per chip
            var tempInputs = new SortedDictionary<int, string>();
            var fanInputs = new SortedDictionary<int, string>();
            var powerAverages = new SortedDictionary<int, string>();
            var powerInputs = new SortedDictionary<int, string>();

            foreach (string file in SafeEnumerateFiles(dir))
            {
                string fileName = Path.GetFileName(file);
                if (fileName.StartsWith("temp", StringComparison.Ordinal) &&
                    fileName.EndsWith("_input", StringComparison.Ordinal) &&
                    int.TryParse(fileName.AsSpan(4, fileName.Length - 10), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tIdx))
                {
                    tempInputs[tIdx] = file;
                }
                else if (fileName.StartsWith("fan", StringComparison.Ordinal) &&
                         fileName.EndsWith("_input", StringComparison.Ordinal) &&
                         int.TryParse(fileName.AsSpan(3, fileName.Length - 9), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fIdx))
                {
                    fanInputs[fIdx] = file;
                }
                else if (source == "CPU" &&
                         fileName.StartsWith("power", StringComparison.Ordinal) &&
                         fileName.EndsWith("_average", StringComparison.Ordinal) &&
                         int.TryParse(fileName.AsSpan(5, fileName.Length - 13), NumberStyles.Integer, CultureInfo.InvariantCulture, out int paIdx))
                {
                    powerAverages[paIdx] = file;
                }
                else if (source == "CPU" &&
                         fileName.StartsWith("power", StringComparison.Ordinal) &&
                         fileName.EndsWith("_input", StringComparison.Ordinal) &&
                         int.TryParse(fileName.AsSpan(5, fileName.Length - 11), NumberStyles.Integer, CultureInfo.InvariantCulture, out int piIdx))
                {
                    powerInputs[piIdx] = file;
                }
            }

            foreach ((int idx, string tempPath) in tempInputs)
            {
                if (TryReadDouble(tempPath, out double mc))
                {
                    double c = mc / 1000.0;
                    if (c is >= -20.0 and <= 150.0)
                    {
                        string? rawLabel = TryReadText(Path.Combine(dir, $"temp{idx}_label"))?.Trim();
                        string label = !string.IsNullOrEmpty(rawLabel)
                            ? rawLabel
                            : (string.IsNullOrEmpty(chip) ? $"Temp {idx}" : $"{chip} #{idx}");

                        if (source == "CPU" && LinuxProcParsers.ParseCoreTempIndex(label) is int coreIdx)
                        {
                            snap.PerCoreTemps[coreIdx] = c;
                        }

                        snap.Temps.Add(new TemperatureReading(source, label, c));
                    }
                }
            }

            foreach ((int idx, string fanPath) in fanInputs)
            {
                if (TryReadDouble(fanPath, out double rpm) && rpm is >= 0.0 and <= 20000.0)
                {
                    string? rawFan = TryReadText(Path.Combine(dir, $"fan{idx}_label"))?.Trim();
                    string fanLabel = !string.IsNullOrEmpty(rawFan) ? rawFan : $"Fan #{idx}";
                    snap.Fans.Add(new FanReading(fanLabel, rpm));
                }
            }

            if (source == "CPU" && !snap.CpuPowerWatts.HasValue)
            {
                foreach ((_, string pwrPath) in powerAverages.Concat(powerInputs))
                {
                    if (TryReadDouble(pwrPath, out double uw))
                    {
                        double w = uw / 1_000_000.0;
                        if (w is > 0.0 and <= 2000.0)
                        {
                            snap.CpuPowerWatts = w;
                            break;
                        }
                    }
                }
            }
        }

        return snap;
    }

    private List<TemperatureReading> ReadThermalZones()
    {
        var temps = new List<TemperatureReading>();
        string thermalRoot = Path.Combine(_sysRoot, "class", "thermal");
        if (!Directory.Exists(thermalRoot)) return temps;

        string[] dirs = SafeEnumerateDirectories(thermalRoot)
            .Where(d => Path.GetFileName(d).StartsWith("thermal_zone", StringComparison.Ordinal))
            .OrderBy(d => d, StringComparer.Ordinal)
            .ToArray();

        foreach (string dir in dirs)
        {
            if (!TryReadDouble(Path.Combine(dir, "temp"), out double mc)) continue;
            double c = mc / 1000.0;
            if (c is < -20.0 or > 150.0) continue;

            string ztype = (TryReadText(Path.Combine(dir, "type")) ?? string.Empty).Trim();
            string source = LinuxProcParsers.ClassifyThermalZone(ztype);
            string label = string.IsNullOrEmpty(ztype) ? Path.GetFileName(dir) : ztype;
            temps.Add(new TemperatureReading(source, label, c));
        }

        return temps;
    }

    private GpuTelemetry ReadGpuMetrics(double? cpuPowerWatts)
    {
        // 1. Prefer NVIDIA NVML when available
        if (_nvml?.SampleGpu() is NvmlGpuSnapshot nvmlSnap)
        {
            return new GpuTelemetry(
                nvmlSnap.Name,
                nvmlSnap.UtilizationPercent,
                nvmlSnap.CoreClockMHz,
                nvmlSnap.TemperatureC,
                HotspotTempC: null,
                nvmlSnap.PowerWatts,
                nvmlSnap.VramUsedMB,
                nvmlSnap.VramTotalMB,
                SharedMemoryUsedMB: null,
                IsSharedPackagePower: false);
        }

        // 2. Fallback to AMD / Intel DRM sysfs + card-local hwmon
        string drmRoot = Path.Combine(_sysRoot, "class", "drm");
        if (Directory.Exists(drmRoot))
        {
            string[] cards = SafeEnumerateDirectories(drmRoot)
                .Where(d =>
                {
                    string n = Path.GetFileName(d);
                    return n.StartsWith("card", StringComparison.Ordinal) && !n.Contains('-');
                })
                .OrderBy(d => d, StringComparer.Ordinal)
                .ToArray();

            foreach (string card in cards)
            {
                string dev = Path.Combine(card, "device");
                double? busy = TryReadDouble(Path.Combine(dev, "gpu_busy_percent"), out double bVal)
                    ? Math.Clamp(bVal, 0.0, 100.0)
                    : null;
                double? vramUsed = TryReadDouble(Path.Combine(dev, "mem_info_vram_used"), out double vu)
                    ? vu / (1024.0 * 1024.0)
                    : null;
                double? vramTotal = TryReadDouble(Path.Combine(dev, "mem_info_vram_total"), out double vt)
                    ? vt / (1024.0 * 1024.0)
                    : null;
                double? gttUsed = TryReadDouble(Path.Combine(dev, "mem_info_gtt_used"), out double gtt)
                    ? gtt / (1024.0 * 1024.0)
                    : null;

                double? coreClockMhz = LinuxProcParsers.ParsePpDpmSclkActiveMhz(TryReadText(Path.Combine(dev, "pp_dpm_sclk")));
                if (!coreClockMhz.HasValue && TryReadDouble(Path.Combine(card, "gt_cur_freq_mhz"), out double gtClk) && gtClk > 0.0)
                {
                    coreClockMhz = gtClk;
                }

                double? tempC = null;
                double? hotspotC = null;
                double? powerW = null;

                string cardHwmonRoot = Path.Combine(dev, "hwmon");
                if (Directory.Exists(cardHwmonRoot))
                {
                    foreach (string hw in SafeEnumerateDirectories(cardHwmonRoot))
                    {
                        for (int idx = 1; idx <= 6; idx++)
                        {
                            if (TryReadDouble(Path.Combine(hw, $"temp{idx}_input"), out double tmc))
                            {
                                double tc = tmc / 1000.0;
                                if (tc is >= -20.0 and <= 150.0)
                                {
                                    string lbl = (TryReadText(Path.Combine(hw, $"temp{idx}_label")) ?? string.Empty).ToLowerInvariant();
                                    if (lbl.Contains("junction", StringComparison.Ordinal) || lbl.Contains("hotspot", StringComparison.Ordinal))
                                    {
                                        hotspotC = tc;
                                    }
                                    else if (!tempC.HasValue || lbl.Contains("edge", StringComparison.Ordinal))
                                    {
                                        tempC = tc;
                                    }
                                }
                            }
                        }

                        if (!powerW.HasValue)
                        {
                            bool ok = TryReadDouble(Path.Combine(hw, "power1_average"), out double puw) ||
                                      TryReadDouble(Path.Combine(hw, "power1_input"), out puw);
                            if (ok)
                            {
                                double pw = puw / 1_000_000.0;
                                if (pw is > 0.0 and <= 1000.0) powerW = pw;
                            }
                        }

                        if (!coreClockMhz.HasValue && TryReadDouble(Path.Combine(hw, "freq1_input"), out double hz) && hz > 0.0)
                        {
                            coreClockMhz = hz / 1_000_000.0;
                        }
                    }
                }

                if (busy.HasValue || vramTotal.HasValue || tempC.HasValue || coreClockMhz.HasValue)
                {
                    string vendor = (TryReadText(Path.Combine(dev, "vendor")) ?? string.Empty).Trim();
                    string gpuName = vendor.Equals("0x1002", StringComparison.OrdinalIgnoreCase)
                        ? "AMD Radeon GPU"
                        : vendor.Equals("0x8086", StringComparison.OrdinalIgnoreCase)
                            ? "Intel Graphics"
                            : vendor.Equals("0x10de", StringComparison.OrdinalIgnoreCase)
                                ? "NVIDIA GPU"
                                : "Linux DRM GPU";

                    bool isIntegrated = vendor.Equals("0x8086", StringComparison.OrdinalIgnoreCase) ||
                                        (vendor.Equals("0x1002", StringComparison.OrdinalIgnoreCase) && (vramTotal ?? 0.0) <= 1024.0);
                    bool isSharedPkg = !powerW.HasValue && cpuPowerWatts is > 0.0 && isIntegrated;

                    return new GpuTelemetry(
                        gpuName,
                        busy,
                        coreClockMhz,
                        tempC,
                        hotspotC,
                        powerW,
                        vramUsed,
                        vramTotal,
                        gttUsed,
                        isSharedPkg);
                }
            }
        }

        return new GpuTelemetry("GPU", null, null, null, null, null, null, null, null, false);
    }

    private StorageTelemetry SampleStorage(double dtSec, IReadOnlyList<TemperatureReading> temps)
    {
        List<string> driveNames = DiscoverBlockDrives();
        string? diskstats = TryReadText(Path.Combine(_procRoot, "diskstats"));
        if (string.IsNullOrEmpty(diskstats))
        {
            return new StorageTelemetry(0.0, 0.0, null, Array.Empty<StorageDriveTelemetry>());
        }

        var driveSet = new HashSet<string>(driveNames, StringComparer.Ordinal);
        var current = new Dictionary<string, DiskSample>(StringComparer.Ordinal);

        using (var reader = new StringReader(diskstats))
        {
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                string[] cols = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (cols.Length < 14 || !driveSet.Contains(cols[2])) continue;

                ulong.TryParse(cols[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong readSec);
                ulong.TryParse(cols[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong writeSec);
                ulong.TryParse(cols[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong ioMs);
                current[cols[2]] = new DiskSample(readSec, writeSec, ioMs);
            }
        }

        double totalRead = 0.0;
        double totalWrite = 0.0;
        double? maxActive = null;
        var drives = new List<StorageDriveTelemetry>(driveNames.Count);

        foreach (string name in driveNames)
        {
            double? tempC = temps
                .FirstOrDefault(t => t.Source == "Storage" && t.Label.Contains(name, StringComparison.OrdinalIgnoreCase))
                ?.TemperatureC
                ?? temps.FirstOrDefault(t => t.Source == "Storage")?.TemperatureC;

            if (current.TryGetValue(name, out DiskSample cur))
            {
                if (_prevDisks.TryGetValue(name, out DiskSample prev))
                {
                    double rBps = (cur.ReadSectors >= prev.ReadSectors ? cur.ReadSectors - prev.ReadSectors : 0UL) * 512.0 / dtSec;
                    double wBps = (cur.WriteSectors >= prev.WriteSectors ? cur.WriteSectors - prev.WriteSectors : 0UL) * 512.0 / dtSec;
                    double active = Math.Clamp(((cur.IoMs >= prev.IoMs ? cur.IoMs - prev.IoMs : 0UL) / (dtSec * 1000.0)) * 100.0, 0.0, 100.0);

                    totalRead += rBps;
                    totalWrite += wBps;
                    maxActive = maxActive.HasValue ? Math.Max(maxActive.Value, active) : active;
                    drives.Add(new StorageDriveTelemetry(name, tempC, rBps, wBps, active));
                }
                else
                {
                    drives.Add(new StorageDriveTelemetry(name, tempC, 0.0, 0.0, 0.0));
                }
            }
        }

        _prevDisks = current;
        return new StorageTelemetry(totalRead, totalWrite, maxActive, drives);
    }

    private NetworkTelemetry SampleNetwork(double dtSec)
    {
        string? raw = TryReadText(Path.Combine(_procRoot, "net", "dev"));
        if (string.IsNullOrEmpty(raw))
        {
            return new NetworkTelemetry("None", 0.0, 0.0, null, false);
        }

        string bestName = string.Empty;
        double bestDown = 0.0;
        double bestUp = 0.0;
        double bestScore = -1.0;
        var current = new Dictionary<string, NetSample>(StringComparer.Ordinal);

        using (var reader = new StringReader(raw))
        {
            // Skip two header lines
            _ = reader.ReadLine();
            _ = reader.ReadLine();

            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;

                string iface = line[..colon].Trim();
                if (LinuxProcParsers.IsIgnoredNetworkInterface(iface)) continue;

                string[] cols = line[(colon + 1)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (cols.Length < 10) continue;

                ulong.TryParse(cols[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong rx);
                ulong.TryParse(cols[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong tx);
                current[iface] = new NetSample(rx, tx);

                (double down, double up) = _prevNet.TryGetValue(iface, out NetSample prev)
                    ? ((rx >= prev.RxBytes ? rx - prev.RxBytes : 0UL) / dtSec,
                       (tx >= prev.TxBytes ? tx - prev.TxBytes : 0UL) / dtSec)
                    : (0.0, 0.0);

                string oper = (TryReadText(Path.Combine(_sysRoot, "class", "net", iface, "operstate")) ?? string.Empty).Trim();
                bool isUp = oper.Equals("up", StringComparison.OrdinalIgnoreCase);
                double score = (isUp ? 1_000_000_000.0 : 0.0) + down + up + (rx * 1e-6);

                if (score > bestScore)
                {
                    bestScore = score;
                    bestName = iface;
                    bestDown = down;
                    bestUp = up;
                }
            }
        }

        _prevNet = current;

        if (string.IsNullOrEmpty(bestName))
        {
            return new NetworkTelemetry("None", 0.0, 0.0, null, false);
        }

        string bestOper = (TryReadText(Path.Combine(_sysRoot, "class", "net", bestName, "operstate")) ?? string.Empty).Trim();
        bool connected = bestOper.Equals("up", StringComparison.OrdinalIgnoreCase);
        string? linkSpeed = null;
        if (TryReadDouble(Path.Combine(_sysRoot, "class", "net", bestName, "speed"), out double mbps) && mbps > 0.0)
        {
            linkSpeed = mbps >= 1000.0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} Gbps", mbps / 1000.0)
                : string.Format(CultureInfo.InvariantCulture, "{0:0} Mbps", mbps);
        }

        return new NetworkTelemetry(bestName, bestDown, bestUp, linkSpeed, connected);
    }

    private NpuTelemetry SampleNpu(double dtSec)
    {
        (string Name, string DeviceDir)? found = DetectLinuxNpu();
        if (found is null)
        {
            return new NpuTelemetry(false, null, null);
        }

        string devDir = found.Value.DeviceDir;
        if (TryReadDouble(Path.Combine(devDir, "busy_percent"), out double pct))
        {
            return new NpuTelemetry(true, found.Value.Name, Math.Clamp(pct, 0.0, 100.0));
        }

        if (TryReadUlong(Path.Combine(devDir, "npu_busy_time_us"), out ulong busyUs))
        {
            double? util = _prevNpuBusyUs is ulong prev
                ? Math.Clamp(((busyUs >= prev ? busyUs - prev : 0UL) / (dtSec * 1_000_000.0)) * 100.0, 0.0, 100.0)
                : null;
            _prevNpuBusyUs = busyUs;
            return new NpuTelemetry(true, found.Value.Name, util);
        }

        return new NpuTelemetry(true, found.Value.Name, null);
    }

    private (string Name, string DeviceDir)? DetectLinuxNpu()
    {
        string accelRoot = Path.Combine(_sysRoot, "class", "accel");
        if (!Directory.Exists(accelRoot)) return null;

        string[] accels = SafeEnumerateDirectories(accelRoot)
            .Where(d => Path.GetFileName(d).StartsWith("accel", StringComparison.Ordinal))
            .OrderBy(d => d, StringComparer.Ordinal)
            .ToArray();

        foreach (string accel in accels)
        {
            string dev = Path.Combine(accel, "device");
            string uevent = (TryReadText(Path.Combine(dev, "uevent")) ?? string.Empty).ToLowerInvariant();
            if (uevent.Contains("intel_vpu", StringComparison.Ordinal))
            {
                return ("Intel NPU", dev);
            }

            if (uevent.Contains("amdxdna", StringComparison.Ordinal))
            {
                return ("AMD XDNA NPU", dev);
            }

            try
            {
                string driverPath = Path.Combine(dev, "driver");
                FileSystemInfo? target = Directory.ResolveLinkTarget(driverPath, returnFinalTarget: false);
                string drvName = (target?.Name ?? string.Empty).ToLowerInvariant();
                if (drvName.Contains("vpu", StringComparison.Ordinal) || drvName.Contains("npu", StringComparison.Ordinal))
                {
                    return ("Intel NPU", dev);
                }

                if (drvName.Contains("xdna", StringComparison.Ordinal))
                {
                    return ("AMD XDNA NPU", dev);
                }
            }
            catch
            {
                // Ignore broken or inaccessible symlinks
            }
        }

        return null;
    }

    private List<string> DiscoverBlockDrives()
    {
        string blockRoot = Path.Combine(_sysRoot, "block");
        if (!Directory.Exists(blockRoot)) return new List<string>();

        return SafeEnumerateDirectories(blockRoot)
            .Select(Path.GetFileName)
            .Where(n => LinuxProcParsers.IsPhysicalBlockDevice(n))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
    }

    private BatteryTelemetry ReadBattery()
    {
        string psRoot = Path.Combine(_sysRoot, "class", "power_supply");
        if (!Directory.Exists(psRoot))
        {
            return new BatteryTelemetry(false, null, null, null, null);
        }

        foreach (string dir in SafeEnumerateDirectories(psRoot).OrderBy(d => d, StringComparer.Ordinal))
        {
            string kind = (TryReadText(Path.Combine(dir, "type")) ?? string.Empty).Trim();
            if (!kind.Equals("Battery", StringComparison.Ordinal)) continue;

            double? charge = TryReadDouble(Path.Combine(dir, "capacity"), out double cap) ? cap : null;
            string? status = TryReadText(Path.Combine(dir, "status"))?.Trim();
            if (string.IsNullOrEmpty(status)) status = null;

            double? powerWatts = null;
            if (TryReadDouble(Path.Combine(dir, "power_now"), out double powerUw))
            {
                powerWatts = Math.Abs(powerUw) / 1_000_000.0;
            }
            else if (TryReadDouble(Path.Combine(dir, "current_now"), out double curUa) &&
                     TryReadDouble(Path.Combine(dir, "voltage_now"), out double voltUv))
            {
                powerWatts = LinuxProcParsers.ComputeBatteryWattsFromMicros(curUa, voltUv);
            }

            bool? isCharging = status is not null ? status.Equals("Charging", StringComparison.OrdinalIgnoreCase) : null;
            return new BatteryTelemetry(true, charge, powerWatts, isCharging, status);
        }

        return new BatteryTelemetry(false, null, null, null, null);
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

    private (int Processes, int Threads) ReadProcessAndThreadCounts()
    {
        if (!Directory.Exists(_procRoot)) return (0, 0);

        // Fast path: read total kernel thread count from /proc/loadavg in a single read (avoids opening hundreds of /proc/<pid>/stat files)
        int? loadavgThreads = TryReadLoadavgThreadCount();

        int procs = 0;
        int threads = 0;
        foreach (string dir in SafeEnumerateDirectories(_procRoot))
        {
            string name = Path.GetFileName(dir);
            if (!AllAsciiDigits(name.AsSpan())) continue;

            procs++;
            if (!loadavgThreads.HasValue)
            {
                string? stat = TryReadText(Path.Combine(dir, "stat"));
                if (LinuxProcParsers.TryParseProcStatLine(stat, out LinuxProcStatFields fields))
                {
                    threads += fields.ThreadCount;
                }
                else
                {
                    threads++;
                }
            }
        }

        return (procs, loadavgThreads ?? threads);
    }

    private int? TryReadLoadavgThreadCount()
    {
        string? raw = TryReadText(Path.Combine(_procRoot, "loadavg"));
        if (string.IsNullOrWhiteSpace(raw)) return null;

        // Format: "0.42 0.38 0.31 2/838 3158639" -> field 3 after '/' is total schedulable threads
        string[] parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4) return null;

        int slash = parts[3].IndexOf('/');
        if (slash < 0 || slash + 1 >= parts[3].Length) return null;

        return int.TryParse(parts[3].AsSpan(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int totalThreads) && totalThreads > 0
            ? totalThreads
            : null;
    }

    private bool ReadIsRoot()
    {
        string? status = TryReadText(Path.Combine(_procRoot, "self", "status"));
        if (string.IsNullOrEmpty(status)) return false;

        using var reader = new StringReader(status);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("Uid:", StringComparison.Ordinal))
            {
                string[] cols = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                return cols.Length > 2 && cols[2] == "0";
            }
        }

        return false;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_ownsNvml)
            {
                _nvml?.Dispose();
            }
        }
    }

    private static double? ComputeAverage(List<double?> values)
    {
        double sum = 0.0;
        int count = 0;
        for (int i = 0; i < values.Count; i++)
        {
            if (values[i] is double v && double.IsFinite(v))
            {
                sum += v;
                count++;
            }
        }

        return count > 0 ? sum / count : null;
    }

    private static bool AllAsciiDigits(ReadOnlySpan<char> span)
    {
        if (span.Length == 0) return false;
        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] is < '0' or > '9') return false;
        }
        return true;
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> SafeEnumerateFiles(string path)
    {
        try
        {
            return Directory.EnumerateFiles(path);
        }
        catch
        {
            return Array.Empty<string>();
        }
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

    private static bool TryReadDouble(string path, out double value)
    {
        value = 0.0;
        string? text = TryReadText(path);
        return text is not null &&
               double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
               double.IsFinite(value);
    }

    private static bool TryReadUlong(string path, out ulong value)
    {
        value = 0;
        string? text = TryReadText(path);
        return text is not null &&
               ulong.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }
}
