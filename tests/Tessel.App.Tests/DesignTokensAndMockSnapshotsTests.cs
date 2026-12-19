using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Tessel.App.ViewModels;
using Tessel.Core;
using Xunit;

namespace Tessel.App.Tests;

/// <summary>
/// Verifies that the WPF Obsidian Telemetry theme and ViewModels remain strictly aligned with
/// <c>shared/design-tokens.json</c> and render all shared <c>shared/mock-snapshots/*.json</c> fixtures cleanly.
/// </summary>
public sealed class DesignTokensAndMockSnapshotsTests
{
    private static string ResolveSharedPath(params string[] relativeParts)
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, "shared", "design-tokens.json");
            if (File.Exists(candidate))
            {
                return Path.Combine([dir, "shared", .. relativeParts]);
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate repository shared/ directory.");
    }

    [Fact]
    public void ObsidianThemeAndBrushes_MatchSharedDesignTokens()
    {
        StaTestHelper.Run(() =>
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ResolveSharedPath("design-tokens.json")));
            JsonElement root = doc.RootElement;
            JsonElement palette = root.GetProperty("palette");
            JsonElement severity = root.GetProperty("severity");
            JsonElement fillAlpha = root.GetProperty("sparklineFillAlpha");

            var theme = new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Tessel;component/Themes/ObsidianTheme.xaml", UriKind.Absolute)
            };

            AssertThemeColor(theme, "CanvasColor", palette.GetProperty("canvas").GetString()!);
            AssertThemeColor(theme, "CardSurfaceColor", palette.GetProperty("cardSurface").GetString()!);
            AssertThemeColor(theme, "SecondarySurfaceColor", palette.GetProperty("secondarySurface").GetString()!);
            AssertThemeColor(theme, "ElevatedSurfaceColor", palette.GetProperty("elevatedSurface").GetString()!);
            AssertThemeColor(theme, "HairlineBorderColor", palette.GetProperty("hairlineBorder").GetString()!);
            AssertThemeColor(theme, "ActiveBorderColor", palette.GetProperty("activeBorder").GetString()!);
            AssertThemeColor(theme, "PrimaryTextColor", palette.GetProperty("primaryText").GetString()!);
            AssertThemeColor(theme, "SecondaryTextColor", palette.GetProperty("secondaryText").GetString()!);
            AssertThemeColor(theme, "MutedTextColor", palette.GetProperty("mutedText").GetString()!);

            AssertThemeColor(theme, "SeverityUnknownColor", severity.GetProperty("unknown").GetString()!);
            AssertThemeColor(theme, "SeverityNominalColor", severity.GetProperty("nominal").GetString()!);
            AssertThemeColor(theme, "SeverityWarmColor", severity.GetProperty("warm").GetString()!);
            AssertThemeColor(theme, "SeverityHotColor", severity.GetProperty("hot").GetString()!);
            AssertThemeColor(theme, "SecondaryAccentColor", severity.GetProperty("secondaryAccent").GetString()!);
            AssertThemeColor(theme, "EmeraldAccentColor", severity.GetProperty("emeraldAccent").GetString()!);

            // Verify ObsidianBrushes match shared severity tokens and fill alpha specification
            AssertBrushColor(ObsidianBrushes.Unknown, severity.GetProperty("unknown").GetString()!);
            AssertBrushColor(ObsidianBrushes.Nominal, severity.GetProperty("nominal").GetString()!);
            AssertBrushColor(ObsidianBrushes.Warm, severity.GetProperty("warm").GetString()!);
            AssertBrushColor(ObsidianBrushes.Hot, severity.GetProperty("hot").GetString()!);

            byte expectedBrushAlpha = Convert.ToByte(fillAlpha.GetProperty("brushSeverityAlphaHex").GetString()!, 16);
            byte expectedUnknownAlpha = Convert.ToByte(fillAlpha.GetProperty("brushUnknownAlphaHex").GetString()!, 16);
            Assert.Equal(expectedBrushAlpha, ObsidianBrushes.NominalFill.Color.A);
            Assert.Equal(expectedBrushAlpha, ObsidianBrushes.WarmFill.Color.A);
            Assert.Equal(expectedBrushAlpha, ObsidianBrushes.HotFill.Color.A);
            Assert.Equal(expectedUnknownAlpha, ObsidianBrushes.UnknownFill.Color.A);
        });
    }

    [Theory]
    [InlineData("nominal-desktop.json", 6, false, "128.4 W")]
    [InlineData("peak-npu-load.json", 7, true, "Shared (APU)")]
    [InlineData("missing-sensors.json", 6, false, "—")]
    [InlineData("apple-silicon-unified.json", 7, false, "14.6 W")]
    public void DashboardViewModel_RendersAllSharedMockSnapshotsCleanly(
        string fileName,
        int expectedTileCount,
        bool expectedSharedApuPower,
        string expectedGpuPowerText)
    {
        StaTestHelper.Run(() =>
        {
            (SystemTelemetrySnapshot snapshot, IReadOnlyList<ProcessMetricsSnapshot> processes) = LoadMockSnapshot(fileName);

            using var telemetry = new FakeTelemetryProvider(() => snapshot);
            using var procProvider = new FakeProcessTelemetryProvider { ProcessesFactory = () => processes };
            var settings = new InMemorySettingsStore(new AppSettings { WindowWidth = 1240, WindowHeight = 780 });
            using var vm = new DashboardViewModel(telemetry, procProvider, settings, autoStartPolling: false);

            vm.SampleOnceAsync().GetAwaiter().GetResult();

            Assert.Equal(expectedTileCount == 7, vm.HasNpu);
            Assert.Equal(expectedTileCount, vm.CurrentPackingPlan.Placements.Count);
            Assert.Equal(expectedGpuPowerText, vm.GpuPowerText);
            Assert.Equal(expectedSharedApuPower, snapshot.Gpu.IsSharedPackagePower);
        });
    }

    private static void AssertThemeColor(ResourceDictionary theme, string key, string expectedHex)
    {
        Color actual = Assert.IsType<Color>(theme[key]);
        Color expected = (Color)ColorConverter.ConvertFromString(expectedHex);
        Assert.Equal(expected, actual);
    }

    private static void AssertBrushColor(SolidColorBrush brush, string expectedHex)
    {
        Color expected = (Color)ColorConverter.ConvertFromString(expectedHex);
        Assert.Equal(expected, brush.Color);
    }

    private static (SystemTelemetrySnapshot Snapshot, IReadOnlyList<ProcessMetricsSnapshot> Processes) LoadMockSnapshot(string fileName)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ResolveSharedPath("mock-snapshots", fileName)));
        JsonElement root = doc.RootElement;
        JsonElement s = root.GetProperty("snapshot");
        JsonElement cpu = s.GetProperty("cpu");
        JsonElement gpu = s.GetProperty("gpu");
        JsonElement mem = s.GetProperty("memory");
        JsonElement pwr = s.GetProperty("powerCooling");
        JsonElement bat = pwr.GetProperty("battery");
        JsonElement sto = s.GetProperty("storage");
        JsonElement net = s.GetProperty("network");
        JsonElement npu = s.GetProperty("npu");

        var snapshot = new SystemTelemetrySnapshot(
            TimestampUtc: DateTimeOffset.Parse(s.GetProperty("timestampUtc").GetString()!),
            Uptime: TimeSpan.FromSeconds(s.GetProperty("uptimeSeconds").GetDouble()),
            ProcessCount: s.GetProperty("processCount").GetInt32(),
            ThreadCount: s.GetProperty("threadCount").GetInt32(),
            IsElevated: s.GetProperty("isElevated").GetBoolean(),
            HasHardwareSensors: s.GetProperty("hasHardwareSensors").GetBoolean(),
            Cpu: new CpuTelemetry(
                Name: cpu.GetProperty("name").GetString()!,
                TotalLoadPercent: cpu.GetProperty("totalLoadPercent").GetDouble(),
                ClockMHz: GetNullableDouble(cpu, "clockMHz"),
                PackageTempC: GetNullableDouble(cpu, "packageTempC"),
                PowerWatts: GetNullableDouble(cpu, "powerWatts"),
                PhysicalCoreCount: cpu.GetProperty("physicalCoreCount").GetInt32(),
                LogicalThreadCount: cpu.GetProperty("logicalThreadCount").GetInt32(),
                LogicalThreads: cpu.GetProperty("logicalThreads").EnumerateArray().Select(ParseCore).ToArray(),
                PhysicalCores: cpu.GetProperty("physicalCores").EnumerateArray().Select(ParseCore).ToArray()),
            Gpu: new GpuTelemetry(
                Name: gpu.GetProperty("name").GetString()!,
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
                t.GetProperty("source").GetString()!,
                t.GetProperty("label").GetString()!,
                t.GetProperty("temperatureC").GetDouble())).ToArray(),
            PowerCooling: new PowerCoolingTelemetry(
                CpuPowerWatts: GetNullableDouble(pwr, "cpuPowerWatts"),
                GpuPowerWatts: GetNullableDouble(pwr, "gpuPowerWatts"),
                TotalSystemWatts: GetNullableDouble(pwr, "totalSystemWatts"),
                Fans: pwr.GetProperty("fans").EnumerateArray().Select(f => new FanReading(
                    f.GetProperty("name").GetString()!,
                    f.GetProperty("rpm").GetDouble())).ToArray(),
                Battery: new BatteryTelemetry(
                    IsPresent: bat.GetProperty("isPresent").GetBoolean(),
                    ChargePercent: GetNullableDouble(bat, "chargePercent"),
                    PowerWatts: GetNullableDouble(bat, "powerWatts"),
                    IsCharging: bat.GetProperty("isCharging").ValueKind == JsonValueKind.Null ? null : bat.GetProperty("isCharging").GetBoolean(),
                    StatusText: bat.GetProperty("statusText").ValueKind == JsonValueKind.Null ? null : bat.GetProperty("statusText").GetString())),
            Storage: new StorageTelemetry(
                TotalReadBytesPerSec: sto.GetProperty("totalReadBytesPerSec").GetDouble(),
                TotalWriteBytesPerSec: sto.GetProperty("totalWriteBytesPerSec").GetDouble(),
                MaxActivePercent: GetNullableDouble(sto, "maxActivePercent"),
                Drives: sto.GetProperty("drives").EnumerateArray().Select(d => new StorageDriveTelemetry(
                    d.GetProperty("name").GetString()!,
                    GetNullableDouble(d, "temperatureC"),
                    GetNullableDouble(d, "readBytesPerSec"),
                    GetNullableDouble(d, "writeBytesPerSec"),
                    GetNullableDouble(d, "activePercent"))).ToArray()),
            Network: new NetworkTelemetry(
                AdapterName: net.GetProperty("adapterName").GetString()!,
                DownloadBytesPerSec: net.GetProperty("downloadBytesPerSec").GetDouble(),
                UploadBytesPerSec: net.GetProperty("uploadBytesPerSec").GetDouble(),
                LinkSpeedText: net.GetProperty("linkSpeedText").ValueKind == JsonValueKind.Null ? null : net.GetProperty("linkSpeedText").GetString(),
                IsConnected: net.GetProperty("isConnected").GetBoolean()),
            Npu: new NpuTelemetry(
                IsAvailable: npu.GetProperty("isAvailable").GetBoolean(),
                Name: npu.GetProperty("name").ValueKind == JsonValueKind.Null ? null : npu.GetProperty("name").GetString(),
                UtilizationPercent: GetNullableDouble(npu, "utilizationPercent")));

        ProcessMetricsSnapshot[] processes = root.GetProperty("processes").EnumerateArray().Select(p => new ProcessMetricsSnapshot(
            Pid: p.GetProperty("pid").GetInt32(),
            ParentPid: p.GetProperty("parentPid").ValueKind == JsonValueKind.Null ? null : p.GetProperty("parentPid").GetInt32(),
            Name: p.GetProperty("name").GetString()!,
            CpuPercent: p.GetProperty("cpuPercent").GetDouble(),
            WorkingSetBytes: p.GetProperty("workingSetBytes").GetInt64(),
            PrivateBytes: p.GetProperty("privateBytes").GetInt64(),
            DiskBytesPerSec: p.GetProperty("diskBytesPerSec").GetDouble(),
            GpuPercent: GetNullableDouble(p, "gpuPercent"),
            ThreadCount: p.GetProperty("threadCount").GetInt32(),
            HandleCount: p.GetProperty("handleCount").GetInt32(),
            Uptime: GetNullableDouble(p, "uptimeSeconds") is double sec ? TimeSpan.FromSeconds(sec) : null,
            IsExited: p.GetProperty("isExited").GetBoolean())).ToArray();

        return (snapshot, processes);
    }

    private static CoreSample ParseCore(JsonElement el) => new(
        el.GetProperty("index").GetInt32(),
        el.GetProperty("label").GetString()!,
        el.GetProperty("loadPercent").GetDouble(),
        GetNullableDouble(el, "clockMHz"),
        GetNullableDouble(el, "temperatureC"),
        GetNullableDouble(el, "powerWatts"));

    private static double? GetNullableDouble(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out JsonElement v) && v.ValueKind != JsonValueKind.Null ? v.GetDouble() : null;
}
