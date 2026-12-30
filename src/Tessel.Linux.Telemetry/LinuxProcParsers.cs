using System.Globalization;
using System.Runtime.InteropServices;

namespace Tessel.Linux.Telemetry;

/// <summary>
/// Aggregate busy and total CPU jiffy counters parsed from a <c>/proc/stat</c> line.
/// </summary>
public readonly record struct LinuxCpuTimes(ulong Busy, ulong Total);

/// <summary>
/// Parsed <c>/proc/&lt;pid&gt;/stat</c> fields used for per-process CPU, RSS, uptime, and PID-reuse checks.
/// </summary>
public readonly record struct LinuxProcStatFields(
    string Name,
    int? ParentPid,
    ulong UtimeTicks,
    ulong StimeTicks,
    int ThreadCount,
    ulong StartTimeTicks,
    long RssPages);

/// <summary>
/// Pure, filesystem-independent parsers for Linux <c>/proc</c> and <c>/sys</c> hardware and process telemetry.
/// </summary>
public static class LinuxProcParsers
{
    private const int ScClkTck = 2;
    private const int ScPageSize = 30;

    [DllImport("libc", EntryPoint = "sysconf")]
    private static extern nint SysconfNative(int name);

    /// <summary>
    /// Queries kernel <c>sysconf(_SC_CLK_TCK)</c> and <c>sysconf(_SC_PAGESIZE)</c> dynamically on Linux
    /// (supporting 4KB x86_64 and 16KB/64KB ARM64 page kernels), falling back to <c>(100.0, 4096)</c>.
    /// </summary>
    public static (double ClockTicksPerSecond, long PageSizeBytes) QueryLinuxSystemUnits()
    {
        if (!OperatingSystem.IsLinux())
        {
            return (100.0, 4096);
        }

        try
        {
            long clk = SysconfNative(ScClkTck);
            long page = SysconfNative(ScPageSize);
            return (clk > 0 ? clk : 100.0, page > 0 ? page : 4096);
        }
        catch
        {
            return (100.0, 4096);
        }
    }

    /// <summary>
    /// Parses jiffy columns after <c>cpu</c> or <c>cpuN</c> in <c>/proc/stat</c>.
    /// </summary>
    public static LinuxCpuTimes ParseCpuTimes(ReadOnlySpan<char> fields)
    {
        ulong total = 0;
        ulong idle = 0;
        int idx = 0;
        int pos = 0;

        while (pos < fields.Length)
        {
            while (pos < fields.Length && char.IsWhiteSpace(fields[pos])) pos++;
            if (pos >= fields.Length) break;

            int start = pos;
            while (pos < fields.Length && !char.IsWhiteSpace(fields[pos])) pos++;

            if (ulong.TryParse(fields[start..pos], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v))
            {
                total += v;
                // Column 3 = idle, column 4 = iowait
                if (idx == 3 || idx == 4)
                {
                    idle += v;
                }
                idx++;
            }
        }

        if (idx < 4)
        {
            return default;
        }

        ulong busy = total >= idle ? total - idle : 0;
        return new LinuxCpuTimes(busy, total);
    }

    /// <summary>
    /// Computes clamped CPU busy percentage [0, 100] from two consecutive <see cref="LinuxCpuTimes"/> samples.
    /// </summary>
    public static double ComputeCpuPercent(LinuxCpuTimes prev, LinuxCpuTimes cur)
    {
        ulong dt = cur.Total >= prev.Total ? cur.Total - prev.Total : 0;
        if (dt == 0)
        {
            return 0.0;
        }

        ulong db = cur.Busy >= prev.Busy ? cur.Busy - prev.Busy : 0;
        return Math.Clamp(((double)db / dt) * 100.0, 0.0, 100.0);
    }

    /// <summary>
    /// Parses <c>/proc/cpuinfo</c> text (with optional sysfs topology fallback) into CPU model name,
    /// physical-core-to-logical-thread groupings, and total logical thread count.
    /// </summary>
    public static (string ModelName, List<List<int>> PhysicalCoreGroups, int LogicalCount) ParseCpuTopology(
        string? cpuInfoText,
        string? sysRoot = null,
        int fallbackLogicalCount = 1)
    {
        string model = string.Empty;
        var groups = new SortedDictionary<(int PhysId, int CoreId), List<int>>();
        int? curProc = null;
        int curPhys = 0;
        int curCore = 0;
        int logicalCount = 0;

        void FlushCurrent()
        {
            if (curProc is int pid)
            {
                var key = (curPhys, curCore);
                if (!groups.TryGetValue(key, out List<int>? list))
                {
                    list = new List<int>(2);
                    groups[key] = list;
                }

                list.Add(pid);
            }
        }

        if (!string.IsNullOrEmpty(cpuInfoText))
        {
            using var reader = new StringReader(cpuInfoText);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    FlushCurrent();
                    curProc = null;
                    curPhys = 0;
                    curCore = 0;
                    continue;
                }

                int colon = trimmed.IndexOf(':');
                if (colon <= 0) continue;

                string key = trimmed[..colon].Trim();
                string val = trimmed[(colon + 1)..].Trim();

                if (key.Equals("processor", StringComparison.Ordinal))
                {
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id >= 0)
                    {
                        curProc = id;
                        curCore = id;
                        logicalCount = Math.Max(logicalCount, id + 1);
                    }
                }
                else if ((key.Equals("model name", StringComparison.Ordinal) ||
                          key.Equals("Hardware", StringComparison.Ordinal) ||
                          key.Equals("Model", StringComparison.Ordinal)) &&
                         string.IsNullOrEmpty(model) &&
                         !string.IsNullOrEmpty(val))
                {
                    model = val;
                }
                else if (key.Equals("physical id", StringComparison.Ordinal))
                {
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int phys))
                    {
                        curPhys = phys;
                    }
                }
                else if (key.Equals("core id", StringComparison.Ordinal))
                {
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int core))
                    {
                        curCore = core;
                    }
                }
            }

            FlushCurrent();
        }

        if (logicalCount <= 0)
        {
            logicalCount = Math.Max(1, fallbackLogicalCount);
        }

        // On ARM64 / newer kernels where /proc/cpuinfo omits physical id/core id, consult sysfs topology when available
        if (groups.Count == 0 || (groups.Count == logicalCount && !string.IsNullOrWhiteSpace(sysRoot)))
        {
            var sysfsGroups = TryReadSysfsTopology(sysRoot, logicalCount);
            if (sysfsGroups is { Count: > 0 })
            {
                groups = sysfsGroups;
            }
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            model = $"Linux {RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()} CPU";
        }

        List<List<int>> physicalGroups = groups.Count > 0
            ? groups.Values.ToList()
            : Enumerable.Range(0, logicalCount).Select(i => new List<int> { i }).ToList();

        return (model, physicalGroups, logicalCount);
    }

    private static SortedDictionary<(int, int), List<int>>? TryReadSysfsTopology(string? sysRoot, int logicalCount)
    {
        if (string.IsNullOrWhiteSpace(sysRoot)) return null;
        string cpuRoot = Path.Combine(sysRoot, "devices", "system", "cpu");
        if (!Directory.Exists(cpuRoot)) return null;

        var groups = new SortedDictionary<(int, int), List<int>>();
        bool foundAny = false;

        for (int i = 0; i < logicalCount; i++)
        {
            string topoDir = Path.Combine(cpuRoot, $"cpu{i}", "topology");
            string physPath = Path.Combine(topoDir, "physical_package_id");
            string corePath = Path.Combine(topoDir, "core_id");

            if (TryReadInt(corePath, out int coreId))
            {
                int physId = TryReadInt(physPath, out int p) ? p : 0;
                foundAny = true;
                var key = (physId, coreId);
                if (!groups.TryGetValue(key, out List<int>? list))
                {
                    list = new List<int>(2);
                    groups[key] = list;
                }

                list.Add(i);
            }
        }

        return foundAny && groups.Count > 0 ? groups : null;
    }

    /// <summary>
    /// Parses <c>/proc/meminfo</c> contents into total, used, available, committed, commit-limit, cached GB, and used %.
    /// </summary>
    public static (double TotalGB, double UsedGB, double AvailableGB, double? CommittedGB, double? CommitLimitGB, double? CachedGB, double UsedPercent)
        ParseMemInfo(string? memInfoText)
    {
        var vals = new Dictionary<string, ulong>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(memInfoText))
        {
            using var reader = new StringReader(memInfoText);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;

                string key = line[..colon].Trim();
                ReadOnlySpan<char> rest = line.AsSpan(colon + 1).TrimStart();
                int end = 0;
                while (end < rest.Length && !char.IsWhiteSpace(rest[end])) end++;
                if (end > 0 && ulong.TryParse(rest[..end], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong kb))
                {
                    vals[key] = kb;
                }
            }
        }

        static double KbToGb(ulong kb) => kb / (1024.0 * 1024.0);

        ulong totalKb = vals.GetValueOrDefault("MemTotal");
        ulong availKb = vals.TryGetValue("MemAvailable", out ulong ma)
            ? ma
            : vals.GetValueOrDefault("MemFree");
        ulong usedKb = totalKb >= availKb ? totalKb - availKb : 0;
        ulong cachedKb = vals.GetValueOrDefault("Cached")
            + vals.GetValueOrDefault("Buffers")
            + vals.GetValueOrDefault("SReclaimable");

        double totalGb = KbToGb(totalKb);
        double usedGb = KbToGb(usedKb);
        double availGb = KbToGb(availKb);
        double? committedGb = vals.TryGetValue("Committed_AS", out ulong comm) ? KbToGb(comm) : null;
        double? commitLimitGb = vals.TryGetValue("CommitLimit", out ulong cl) ? KbToGb(cl) : null;
        double? cachedGb = cachedKb > 0 ? KbToGb(cachedKb) : null;
        double usedPct = totalKb > 0 ? Math.Clamp(((double)usedKb / totalKb) * 100.0, 0.0, 100.0) : 0.0;

        return (totalGb, usedGb, availGb, committedGb, commitLimitGb, cachedGb, usedPct);
    }

    /// <summary>
    /// Parses a <c>coretemp</c> label such as <c>"Core 0"</c> or <c>"Core 12"</c> into its 0-based core index.
    /// </summary>
    public static int? ParseCoreTempIndex(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        string trimmed = label.Trim();
        if (trimmed.StartsWith("Core ", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(trimmed[5..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
            idx >= 0)
        {
            return idx;
        }

        return null;
    }

    /// <summary>
    /// Parses an AMD <c>pp_dpm_sclk</c> table and returns the currently active (<c>*</c>) GPU clock in MHz.
    /// </summary>
    public static double? ParsePpDpmSclkActiveMhz(string? content)
    {
        if (string.IsNullOrEmpty(content)) return null;

        using var reader = new StringReader(content);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (!line.Contains('*')) continue;

            foreach (string token in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.EndsWith("mhz", StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(token[..^3], NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz) &&
                    double.IsFinite(mhz) && mhz > 0.0)
                {
                    return mhz;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Classifies a Linux <c>/sys/class/thermal/thermal_zone*/type</c> string into <c>"CPU"</c> or <c>"System"</c>.
    /// </summary>
    public static string ClassifyThermalZone(string? zoneType)
    {
        string lower = (zoneType ?? string.Empty).Trim().ToLowerInvariant();
        if (lower.Contains("cpu", StringComparison.Ordinal) ||
            lower.Contains("soc", StringComparison.Ordinal) ||
            lower.Contains("bcm2835", StringComparison.Ordinal) ||
            lower.Contains("x86_pkg", StringComparison.Ordinal) ||
            lower.Contains("tcpu", StringComparison.Ordinal) ||
            lower.Contains("k10temp", StringComparison.Ordinal))
        {
            return "CPU";
        }

        return "System";
    }

    /// <summary>
    /// Computes battery wattage from microamps and microvolts when <c>power_now</c> is unavailable.
    /// </summary>
    public static double? ComputeBatteryWattsFromMicros(double currentNowUa, double voltageNowUv)
    {
        if (!double.IsFinite(currentNowUa) || !double.IsFinite(voltageNowUv) || voltageNowUv <= 0.0)
        {
            return null;
        }

        double watts = (Math.Abs(currentNowUa) * voltageNowUv) / 1_000_000_000_000.0;
        return watts is >= 0.0 and <= 500.0 ? watts : null;
    }

    /// <summary>
    /// Returns true if a <c>/sys/block</c> device name represents a physical block drive (excluding loop/ram/dm/zram/sr).
    /// </summary>
    public static bool IsPhysicalBlockDevice(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return false;
        return !deviceName.StartsWith("loop", StringComparison.Ordinal) &&
               !deviceName.StartsWith("ram", StringComparison.Ordinal) &&
               !deviceName.StartsWith("dm-", StringComparison.Ordinal) &&
               !deviceName.StartsWith("zram", StringComparison.Ordinal) &&
               !deviceName.StartsWith("sr", StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns true if a network interface should be excluded from primary active NIC selection.
    /// </summary>
    public static bool IsIgnoredNetworkInterface(string? iface)
    {
        if (string.IsNullOrWhiteSpace(iface)) return true;
        return iface.Equals("lo", StringComparison.Ordinal) ||
               iface.StartsWith("docker", StringComparison.Ordinal) ||
               iface.StartsWith("veth", StringComparison.Ordinal) ||
               iface.StartsWith("br-", StringComparison.Ordinal) ||
               iface.StartsWith("virbr", StringComparison.Ordinal);
    }

    /// <summary>
    /// Parses a single <c>/proc/&lt;pid&gt;/stat</c> line safely even when the comm name contains spaces or parentheses.
    /// </summary>
    public static bool TryParseProcStatLine(string? statRaw, out LinuxProcStatFields result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(statRaw)) return false;

        int lparen = statRaw.IndexOf('(');
        int rparen = statRaw.LastIndexOf(')');
        if (lparen < 0 || rparen <= lparen) return false;

        string name = statRaw[(lparen + 1)..rparen];
        string[] fields = statRaw[(rparen + 1)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 22) return false;

        int? ppid = int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : null;
        ulong.TryParse(fields[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong utime);
        ulong.TryParse(fields[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong stime);
        int threads = int.TryParse(fields[17], NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) ? Math.Max(1, t) : 1;
        ulong.TryParse(fields[19], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong startTicks);
        long rssPages = long.TryParse(fields[21], NumberStyles.Integer, CultureInfo.InvariantCulture, out long r) ? Math.Max(0, r) : 0;

        result = new LinuxProcStatFields(name, ppid, utime, stime, threads, startTicks, rssPages);
        return true;
    }

    private static bool TryReadInt(string path, out int value)
    {
        value = 0;
        try
        {
            if (!File.Exists(path)) return false;
            string raw = File.ReadAllText(path).Trim();
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
        catch
        {
            return false;
        }
    }
}
