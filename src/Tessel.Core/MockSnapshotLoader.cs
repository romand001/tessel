using System.Globalization;
using System.Text.Json;

namespace Tessel.Core;

/// <summary>
/// Parsed mock snapshot fixture loaded from <c>shared/mock-snapshots/*.json</c>.
/// </summary>
public sealed record MockSnapshotFixture(
    string Name,
    string Description,
    SystemTelemetrySnapshot Snapshot,
    IReadOnlyList<ProcessMetricsSnapshot> Processes);

/// <summary>
/// Loads and resolves shared deterministic mock telemetry snapshots from <c>shared/mock-snapshots/</c>
/// for sensor-free CLI launches, visual verification, and cross-platform tests.
/// </summary>
public static class MockSnapshotLoader
{
    private const string MockSnapshotFlag = "--mock-snapshot";
    private const string MockSnapshotPrefix = "--mock-snapshot=";

    /// <summary>
    /// Extracts the target fixture name or file path from CLI arguments supporting both
    /// <c>--mock-snapshot &lt;value&gt;</c> and <c>--mock-snapshot=&lt;value&gt;</c>.
    /// </summary>
    public static bool TryParseMockSnapshotArgument(IReadOnlyList<string>? args, out string? nameOrPath)
    {
        nameOrPath = null;
        if (args is null || args.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < args.Count; i++)
        {
            string? arg = args[i];
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            // Support --mock-snapshot=<name-or-path>
            if (arg.StartsWith(MockSnapshotPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string inlineValue = arg[MockSnapshotPrefix.Length..].Trim();
                if (!string.IsNullOrWhiteSpace(inlineValue))
                {
                    nameOrPath = inlineValue;
                    return true;
                }

                return false;
            }

            // Support --mock-snapshot <name-or-path>
            if (arg.Equals(MockSnapshotFlag, StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Count)
                {
                    string? next = args[i + 1]?.Trim();
                    if (!string.IsNullOrWhiteSpace(next) && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        nameOrPath = next;
                        return true;
                    }
                }

                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves a fixture by explicit file path or by name (with or without <c>.json</c>)
    /// by walking up parent directories looking for <c>shared/mock-snapshots/&lt;file&gt;</c>.
    /// </summary>
    public static string? ResolveFixturePath(string? nameOrPath, string? searchStartDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(nameOrPath))
        {
            return null;
        }

        string trimmed = nameOrPath.Trim();

        // Check explicit file path first
        try
        {
            if (File.Exists(trimmed))
            {
                return Path.GetFullPath(trimmed);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        string fileName = trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"{trimmed}.json";

        var roots = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(searchStartDirectory))
        {
            roots.Add(searchStartDirectory);
        }

        roots.Add(Environment.CurrentDirectory);
        roots.Add(AppContext.BaseDirectory);

        // Search up to 8 parent levels from each candidate root to locate shared/mock-snapshots/
        foreach (string root in roots)
        {
            string? dir = root;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(dir); depth++)
            {
                string candidate = Path.Combine(dir, "shared", "mock-snapshots", fileName);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }

                dir = Directory.GetParent(dir)?.FullName;
            }
        }

        return null;
    }

    /// <summary>
    /// Attempts to resolve and parse a mock snapshot fixture without throwing on missing or corrupt files.
    /// </summary>
    public static bool TryLoad(
        string? nameOrPath,
        out MockSnapshotFixture? fixture,
        string? searchStartDirectory = null)
    {
        fixture = null;
        string? resolvedPath = ResolveFixturePath(nameOrPath, searchStartDirectory);
        if (resolvedPath is null)
        {
            return false;
        }

        try
        {
            fixture = Load(resolvedPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads and parses a mock snapshot fixture from disk.
    /// </summary>
    public static MockSnapshotFixture Load(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string json = File.ReadAllText(filePath);
        return Parse(json);
    }

    /// <summary>
    /// Parses a shared mock snapshot JSON payload into a <see cref="MockSnapshotFixture"/>.
    /// </summary>
    public static MockSnapshotFixture Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        string name = root.GetProperty("name").GetString() ?? string.Empty;
        string description = root.GetProperty("description").GetString() ?? string.Empty;

        // Parse system telemetry snapshot
        JsonElement s = root.GetProperty("snapshot");
        JsonElement cpu = s.GetProperty("cpu");
        JsonElement gpu = s.GetProperty("gpu");
        JsonElement mem = s.GetProperty("memory");
        JsonElement pwr = s.GetProperty("powerCooling");
        JsonElement bat = pwr.GetProperty("battery");
        JsonElement sto = s.GetProperty("storage");
        JsonElement net = s.GetProperty("network");
        JsonElement npu = s.GetProperty("npu");

        string rawTimestamp = s.GetProperty("timestampUtc").GetString() ?? string.Empty;
        DateTimeOffset timestampUtc = DateTimeOffset.TryParse(
            rawTimestamp,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out DateTimeOffset parsedTs)
            ? parsedTs
            : DateTimeOffset.UnixEpoch;

        var snapshot = new SystemTelemetrySnapshot(
            TimestampUtc: timestampUtc,
            Uptime: TimeSpan.FromSeconds(s.GetProperty("uptimeSeconds").GetDouble()),
            ProcessCount: s.GetProperty("processCount").GetInt32(),
            ThreadCount: s.GetProperty("threadCount").GetInt32(),
            IsElevated: s.GetProperty("isElevated").GetBoolean(),
            HasHardwareSensors: s.GetProperty("hasHardwareSensors").GetBoolean(),
            Cpu: new CpuTelemetry(
                Name: cpu.GetProperty("name").GetString() ?? "CPU",
                TotalLoadPercent: cpu.GetProperty("totalLoadPercent").GetDouble(),
                ClockMHz: GetNullableDouble(cpu, "clockMHz"),
                PackageTempC: GetNullableDouble(cpu, "packageTempC"),
                PowerWatts: GetNullableDouble(cpu, "powerWatts"),
                PhysicalCoreCount: cpu.GetProperty("physicalCoreCount").GetInt32(),
                LogicalThreadCount: cpu.GetProperty("logicalThreadCount").GetInt32(),
                LogicalThreads: cpu.GetProperty("logicalThreads").EnumerateArray().Select(ParseCore).ToArray(),
                PhysicalCores: cpu.GetProperty("physicalCores").EnumerateArray().Select(ParseCore).ToArray()),
            Gpu: new GpuTelemetry(
                Name: gpu.GetProperty("name").GetString() ?? "GPU",
                UtilizationPercent: GetNullableDouble(gpu, "utilizationPercent"),
                CoreClockMHz: GetNullableDouble(gpu, "coreClockMHz"),
                TemperatureC: GetNullableDouble(gpu, "temperatureC"),
                HotspotTempC: GetNullableDouble(gpu, "hotspotTempC"),
                PowerWatts: GetNullableDouble(gpu, "powerWatts"),
                VramUsedMB: GetNullableDouble(gpu, "vramUsedMB"),
                VramTotalMB: GetNullableDouble(gpu, "vramTotalMB"),
                SharedMemoryUsedMB: GetNullableDouble(gpu, "sharedMemoryUsedMB"),
                IsSharedPackagePower: gpu.GetProperty("isSharedPackagePower").GetBoolean()),
            Memory: new MemoryTelemetry(
                UsedGB: mem.GetProperty("usedGB").GetDouble(),
                TotalGB: mem.GetProperty("totalGB").GetDouble(),
                AvailableGB: mem.GetProperty("availableGB").GetDouble(),
                CommittedGB: GetNullableDouble(mem, "committedGB"),
                CommitLimitGB: GetNullableDouble(mem, "commitLimitGB"),
                CachedGB: GetNullableDouble(mem, "cachedGB"),
                UsedPercent: mem.GetProperty("usedPercent").GetDouble()),
            Temperatures: s.GetProperty("temperatures").EnumerateArray().Select(t => new TemperatureReading(
                t.GetProperty("source").GetString() ?? string.Empty,
                t.GetProperty("label").GetString() ?? string.Empty,
                t.GetProperty("temperatureC").GetDouble())).ToArray(),
            PowerCooling: new PowerCoolingTelemetry(
                CpuPowerWatts: GetNullableDouble(pwr, "cpuPowerWatts"),
                GpuPowerWatts: GetNullableDouble(pwr, "gpuPowerWatts"),
                TotalSystemWatts: GetNullableDouble(pwr, "totalSystemWatts"),
                Fans: pwr.GetProperty("fans").EnumerateArray().Select(f => new FanReading(
                    f.GetProperty("name").GetString() ?? string.Empty,
                    f.GetProperty("rpm").GetDouble())).ToArray(),
                Battery: new BatteryTelemetry(
                    IsPresent: bat.GetProperty("isPresent").GetBoolean(),
                    ChargePercent: GetNullableDouble(bat, "chargePercent"),
                    PowerWatts: GetNullableDouble(bat, "powerWatts"),
                    IsCharging: GetNullableBool(bat, "isCharging"),
                    StatusText: GetNullableString(bat, "statusText"))),
            Storage: new StorageTelemetry(
                TotalReadBytesPerSec: sto.GetProperty("totalReadBytesPerSec").GetDouble(),
                TotalWriteBytesPerSec: sto.GetProperty("totalWriteBytesPerSec").GetDouble(),
                MaxActivePercent: GetNullableDouble(sto, "maxActivePercent"),
                Drives: sto.GetProperty("drives").EnumerateArray().Select(d => new StorageDriveTelemetry(
                    d.GetProperty("name").GetString() ?? string.Empty,
                    GetNullableDouble(d, "temperatureC"),
                    GetNullableDouble(d, "readBytesPerSec"),
                    GetNullableDouble(d, "writeBytesPerSec"),
                    GetNullableDouble(d, "activePercent"))).ToArray()),
            Network: new NetworkTelemetry(
                AdapterName: net.GetProperty("adapterName").GetString() ?? string.Empty,
                DownloadBytesPerSec: net.GetProperty("downloadBytesPerSec").GetDouble(),
                UploadBytesPerSec: net.GetProperty("uploadBytesPerSec").GetDouble(),
                LinkSpeedText: GetNullableString(net, "linkSpeedText"),
                IsConnected: net.GetProperty("isConnected").GetBoolean()),
            Npu: new NpuTelemetry(
                IsAvailable: npu.GetProperty("isAvailable").GetBoolean(),
                Name: GetNullableString(npu, "name"),
                UtilizationPercent: GetNullableDouble(npu, "utilizationPercent")));

        // Parse mock process list
        ProcessMetricsSnapshot[] processes = root.GetProperty("processes").EnumerateArray().Select(p => new ProcessMetricsSnapshot(
            Pid: p.GetProperty("pid").GetInt32(),
            ParentPid: GetNullableInt(p, "parentPid"),
            Name: p.GetProperty("name").GetString() ?? string.Empty,
            CpuPercent: p.GetProperty("cpuPercent").GetDouble(),
            WorkingSetBytes: p.GetProperty("workingSetBytes").GetInt64(),
            PrivateBytes: p.GetProperty("privateBytes").GetInt64(),
            DiskBytesPerSec: p.GetProperty("diskBytesPerSec").GetDouble(),
            GpuPercent: GetNullableDouble(p, "gpuPercent"),
            ThreadCount: p.GetProperty("threadCount").GetInt32(),
            HandleCount: p.GetProperty("handleCount").GetInt32(),
            Uptime: GetNullableDouble(p, "uptimeSeconds") is double sec ? TimeSpan.FromSeconds(sec) : null,
            IsExited: p.GetProperty("isExited").GetBoolean())).ToArray();

        return new MockSnapshotFixture(name, description, snapshot, processes);
    }

    private static CoreSample ParseCore(JsonElement el) => new(
        el.GetProperty("index").GetInt32(),
        el.GetProperty("label").GetString() ?? string.Empty,
        el.GetProperty("loadPercent").GetDouble(),
        GetNullableDouble(el, "clockMHz"),
        GetNullableDouble(el, "temperatureC"),
        GetNullableDouble(el, "powerWatts"));

    private static double? GetNullableDouble(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out JsonElement v) && v.ValueKind != JsonValueKind.Null ? v.GetDouble() : null;

    private static int? GetNullableInt(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out JsonElement v) && v.ValueKind != JsonValueKind.Null ? v.GetInt32() : null;

    private static bool? GetNullableBool(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out JsonElement v) && v.ValueKind != JsonValueKind.Null ? v.GetBoolean() : null;

    private static string? GetNullableString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out JsonElement v) && v.ValueKind != JsonValueKind.Null ? v.GetString() : null;
}
