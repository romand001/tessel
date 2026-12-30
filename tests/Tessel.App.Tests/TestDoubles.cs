using Tessel.Core;

namespace Tessel.App.Tests;

internal sealed class FakeTelemetryProvider : ITelemetryProvider
{
    private readonly Func<SystemTelemetrySnapshot> _factory;

    public FakeTelemetryProvider(Func<SystemTelemetrySnapshot>? factory = null)
    {
        _factory = factory ?? (() => TelemetryFixtures.CreateSnapshot());
    }

    public int SampleCallCount { get; private set; }
    public bool IsDisposed { get; private set; }

    public Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        SampleCallCount++;
        return Task.FromResult(_factory());
    }

    public void Dispose()
    {
        IsDisposed = true;
    }
}

internal sealed class FakeProcessTelemetryProvider : IProcessTelemetryProvider
{
    public Func<IReadOnlyList<ProcessMetricsSnapshot>> ProcessesFactory { get; set; } =
        () => TelemetryFixtures.CreateDefaultProcesses();

    public Func<int, ProcessMetricsSnapshot?, ProcessMetricsSnapshot?>? SingleProcessFactory { get; set; }

    public int SampleProcessesCallCount { get; private set; }
    public int SampleSingleCallCount { get; private set; }
    public bool IsDisposed { get; private set; }

    public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        SampleProcessesCallCount++;
        return Task.FromResult(ProcessesFactory());
    }

    public Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        SampleSingleCallCount++;

        if (SingleProcessFactory is not null)
        {
            return Task.FromResult(SingleProcessFactory(pid, lastKnown));
        }

        ProcessMetricsSnapshot? match = ProcessesFactory().FirstOrDefault(p => p.Pid == pid);
        if (match is not null)
        {
            return Task.FromResult<ProcessMetricsSnapshot?>(match);
        }

        return Task.FromResult<ProcessMetricsSnapshot?>(lastKnown is not null ? lastKnown with { IsExited = true } : null);
    }

    public void Dispose()
    {
        IsDisposed = true;
    }
}

internal sealed class InMemorySettingsStore : ISettingsStore
{
    public InMemorySettingsStore(AppSettings? initial = null)
    {
        Current = Clone(initial ?? new AppSettings());
    }

    public AppSettings Current { get; private set; }
    public int LoadCount { get; private set; }
    public int SaveCount { get; private set; }

    public AppSettings Load()
    {
        LoadCount++;
        return Clone(Current);
    }

    public void Save(AppSettings settings)
    {
        SaveCount++;
        Current = Clone(settings);
    }

    private static AppSettings Clone(AppSettings s) => new()
    {
        WindowLeft = s.WindowLeft,
        WindowTop = s.WindowTop,
        WindowWidth = s.WindowWidth,
        WindowHeight = s.WindowHeight,
        AlwaysOnTop = s.AlwaysOnTop,
        SamplingIntervalMs = s.SamplingIntervalMs,
        CoreDisplayMode = s.CoreDisplayMode,
        SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(s.SavedRemoteDevices),
        WorkspaceLayout = s.WorkspaceLayout?.DeepClone(),
        RestoreWorkspaceLayout = s.RestoreWorkspaceLayout,
        LaunchOnStartup = s.LaunchOnStartup,
        MinimizeToTray = s.MinimizeToTray,
        ThemeId = s.ThemeId,
        AccentId = s.AccentId,
        UiScale = s.UiScale,
        ShowSparklineFill = s.ShowSparklineFill,
        ShowHeatmapGlow = s.ShowHeatmapGlow,
        TemperatureUnit = s.TemperatureUnit,
        NetworkUnit = s.NetworkUnit,
        HistoryWindowSeconds = s.HistoryWindowSeconds,
        WarmTempC = s.WarmTempC,
        HotTempC = s.HotTempC,
        WarmLoadPercent = s.WarmLoadPercent,
        HotLoadPercent = s.HotLoadPercent,
        HiddenTiles = new List<DashboardTileId>(s.HiddenTiles),
        NotificationsEnabled = s.NotificationsEnabled,
        NotificationCooldownSeconds = s.NotificationCooldownSeconds,
        NotifyOnThermalAlert = s.NotifyOnThermalAlert,
        ThermalAlertTempC = s.ThermalAlertTempC,
        NotifyOnRemoteDisconnect = s.NotifyOnRemoteDisconnect,
        NotifyOnAppUpdate = s.NotifyOnAppUpdate,
        CustomShortcuts = new Dictionary<string, string>(s.CustomShortcuts, StringComparer.Ordinal),
        AutoCheckUpdates = s.AutoCheckUpdates,
        IncludePrereleases = s.IncludePrereleases,
        RecentCommandIds = new List<string>(s.RecentCommandIds)
    };
}

internal static class TelemetryFixtures
{
    public static SystemTelemetrySnapshot CreateSnapshot(
        double cpuPercent = 32.0,
        double? packageTempC = 61.0,
        double? cpuPowerWatts = 24.5,
        bool gpuAvailable = true,
        bool fansAvailable = true,
        bool batteryPresent = true,
        bool npuAvailable = false,
        double? npuPercent = null,
        int physicalCoreCount = 4,
        int logicalThreadCount = 8)
    {
        var threads = new CoreSample[logicalThreadCount];
        for (int i = 0; i < logicalThreadCount; i++)
        {
            threads[i] = new CoreSample(
                Index: i,
                Label: $"T{i}",
                LoadPercent: Math.Clamp(cpuPercent + (i % 4) * 5.0, 0.0, 100.0),
                ClockMHz: 3800.0 + i * 50.0,
                TemperatureC: packageTempC is double pt ? pt - 2.0 + (i % 3) : null);
        }

        IReadOnlyList<CoreSample> physicalCores = CoreAggregator.AggregatePhysicalCores(threads, physicalCoreCount);

        return new SystemTelemetrySnapshot(
            TimestampUtc: DateTimeOffset.UtcNow,
            Uptime: new TimeSpan(1, 2, 3, 4),
            ProcessCount: 185,
            ThreadCount: 2450,
            IsElevated: false,
            HasHardwareSensors: packageTempC is not null,
            Cpu: new CpuTelemetry(
                Name: "AMD Ryzen Test CPU",
                TotalLoadPercent: cpuPercent,
                ClockMHz: 4250.0,
                PackageTempC: packageTempC,
                PowerWatts: cpuPowerWatts,
                PhysicalCoreCount: physicalCoreCount,
                LogicalThreadCount: logicalThreadCount,
                LogicalThreads: threads,
                PhysicalCores: physicalCores),
            Gpu: gpuAvailable
                ? new GpuTelemetry("Test Radeon GPU", 44.0, 1800.0, 58.0, 66.0, 18.2, 2048.0, 8192.0, 512.0)
                : new GpuTelemetry("GPU", null, null, null, null, null, null, null, null),
            Memory: new MemoryTelemetry(16.0, 32.0, 16.0, 19.5, 40.0, 5.2, 50.0),
            Temperatures: packageTempC is double t
                ? [new TemperatureReading("CPU", "Package", t)]
                : Array.Empty<TemperatureReading>(),
            PowerCooling: new PowerCoolingTelemetry(
                CpuPowerWatts: cpuPowerWatts,
                GpuPowerWatts: gpuAvailable ? 18.2 : null,
                TotalSystemWatts: batteryPresent ? 35.0 : null,
                Fans: fansAvailable ? [new FanReading("CPU Fan", 1850)] : Array.Empty<FanReading>(),
                Battery: batteryPresent
                    ? new BatteryTelemetry(true, 88.0, 14.5, false, "Discharging")
                    : new BatteryTelemetry(false, null, null, null, null)),
            Storage: new StorageTelemetry(
                TotalReadBytesPerSec: 12_500_000,
                TotalWriteBytesPerSec: 4_200_000,
                MaxActivePercent: 18.0,
                Drives: [new StorageDriveTelemetry("NVMe0 (C:)", packageTempC is not null ? 41.0 : null, 12_500_000, 4_200_000, 18.0)]),
            Network: new NetworkTelemetry("Wi-Fi 7", 1_250_000, 250_000, "2.4 Gbps", true),
            Npu: new NpuTelemetry(npuAvailable, npuAvailable ? "AMD XDNA NPU" : null, npuPercent));
    }

    public static IReadOnlyList<ProcessMetricsSnapshot> CreateDefaultProcesses() =>
    [
        new(1024, 4, "chrome", 12.5, 420 * 1024 * 1024L, 310 * 1024 * 1024L, 128_000, 8.2, 32, 950, TimeSpan.FromMinutes(45)),
        new(2048, 4, "pwsh", 4.1, 140 * 1024 * 1024L, 95 * 1024 * 1024L, 8_192, null, 12, 410, TimeSpan.FromMinutes(12)),
        new(3072, 1024, "devenv", 38.7, 980 * 1024 * 1024L, 810 * 1024 * 1024L, 4_500_000, 2.5, 64, 2100, TimeSpan.FromHours(2)),
        new(4096, 4, "dwm", 6.2, 96 * 1024 * 1024L, 72 * 1024 * 1024L, 0, 18.4, 18, 620, TimeSpan.FromHours(5))
    ];
}
