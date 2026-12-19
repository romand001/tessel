using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// Tests for <see cref="DashboardViewModel"/> cadence switching, Always-on-Top persistence,
/// dynamic NPU visibility, Physical/Logical core history retention, and missing-sensor fallbacks.
/// </summary>
public sealed class DashboardViewModelTests
{
    [Fact]
    public async Task SamplingCadenceSwitch_UpdatesIntervalResizesHistoryAndPersists()
    {
        var telemetry = new FakeTelemetryProvider();
        var processes = new FakeProcessTelemetryProvider();
        var settings = new InMemorySettingsStore();

        using var vm = new DashboardViewModel(telemetry, processes, settings, autoStartPolling: false);

        Assert.Equal(1000, vm.SamplingIntervalMs);
        Assert.True(vm.IsDefaultCadence);
        Assert.Equal(60, vm.HistoryStore.Capacity);

        // Seed 80 ticks at 0.5s cadence (120 capacity)
        vm.SetSamplingIntervalCommand.Execute("500");
        Assert.Equal(500, vm.SamplingIntervalMs);
        Assert.True(vm.IsFastCadence);
        Assert.False(vm.IsDefaultCadence);
        Assert.Equal(120, vm.HistoryStore.Capacity);
        Assert.Equal(500, settings.Current.SamplingIntervalMs);

        for (int i = 0; i < 80; i++)
        {
            await vm.SampleOnceAsync();
        }

        Assert.Equal(80, vm.CpuHistory.Length);

        // Switch to 2s cadence (30 capacity): preserves newest 30 samples
        vm.SetSamplingIntervalCommand.Execute(2000);
        Assert.Equal(2000, vm.SamplingIntervalMs);
        Assert.True(vm.IsSlowCadence);
        Assert.Equal(30, vm.HistoryStore.Capacity);
        Assert.Equal(30, vm.CpuHistory.Length);
        Assert.Equal(2000, settings.Current.SamplingIntervalMs);

        // Switch back to 1s cadence (60 capacity)
        vm.SetSamplingInterval(1000);
        Assert.Equal(1000, vm.SamplingIntervalMs);
        Assert.True(vm.IsDefaultCadence);
        Assert.Equal(60, vm.HistoryStore.Capacity);
        Assert.Equal(30, vm.CpuHistory.Length);
    }

    [Fact]
    public void ToggleAlwaysOnTop_TogglesStateAndPersistsToSettingsStore()
    {
        var settings = new InMemorySettingsStore(new AppSettings { AlwaysOnTop = false });
        using var vm = new DashboardViewModel(
            new FakeTelemetryProvider(),
            new FakeProcessTelemetryProvider(),
            settings,
            autoStartPolling: false);

        Assert.False(vm.AlwaysOnTop);

        vm.ToggleAlwaysOnTopCommand.Execute(null);
        Assert.True(vm.AlwaysOnTop);
        Assert.True(settings.Current.AlwaysOnTop);

        vm.ToggleAlwaysOnTop();
        Assert.False(vm.AlwaysOnTop);
        Assert.False(settings.Current.AlwaysOnTop);
        Assert.Equal(2, settings.SaveCount);
    }

    [Fact]
    public async Task DynamicNpuVisibility_TracksAvailabilityAndPreservesAlignedHistoryGaps()
    {
        bool npuPresent = false;
        double? npuUtil = null;

        var telemetry = new FakeTelemetryProvider(() =>
            TelemetryFixtures.CreateSnapshot(npuAvailable: npuPresent, npuPercent: npuUtil));
        var settings = new InMemorySettingsStore();

        using var vm = new DashboardViewModel(telemetry, new FakeProcessTelemetryProvider(), settings, autoStartPolling: false);

        // Tick 1: NPU absent
        await vm.SampleOnceAsync();
        Assert.False(vm.HasNpu);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.NpuUtilText);
        Assert.Equal(new double?[] { null }, vm.NpuHistory);

        // Tick 2: NPU exposed
        npuPresent = true;
        npuUtil = 42.0;
        await vm.SampleOnceAsync();
        Assert.True(vm.HasNpu);
        Assert.Equal("AMD XDNA NPU", vm.NpuName);
        Assert.Equal("42%", vm.NpuUtilText);
        Assert.Equal(new double?[] { null, 42.0 }, vm.NpuHistory);

        // Tick 3: NPU disappears again
        npuPresent = false;
        npuUtil = null;
        await vm.SampleOnceAsync();
        Assert.False(vm.HasNpu);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.NpuUtilText);
        Assert.Equal(new double?[] { null, 42.0, null }, vm.NpuHistory);
    }

    [Fact]
    public async Task CoreDisplayModeToggle_SwitchesPhysicalAndLogicalWhilePreservingHistory()
    {
        var telemetry = new FakeTelemetryProvider(() =>
            TelemetryFixtures.CreateSnapshot(cpuPercent: 40.0, physicalCoreCount: 4, logicalThreadCount: 8));
        var settings = new InMemorySettingsStore(new AppSettings { CoreDisplayMode = CoreDisplayMode.Physical });

        using var vm = new DashboardViewModel(telemetry, new FakeProcessTelemetryProvider(), settings, autoStartPolling: false);

        await vm.SampleOnceAsync();
        await vm.SampleOnceAsync();

        Assert.True(vm.IsPhysicalCoresMode);
        Assert.Equal(4, vm.CoreTiles.Count);
        Assert.Equal("C0", vm.CoreTiles[0].Label);
        Assert.Equal(2, vm.CoreTiles[0].History.Length);

        // Toggle to Logical Threads (8 tiles) - rolling history already retained for logical threads too
        vm.SetCoreDisplayModeCommand.Execute(CoreDisplayMode.Logical);
        Assert.True(vm.IsLogicalThreadsMode);
        Assert.Equal(CoreDisplayMode.Logical, settings.Current.CoreDisplayMode);
        Assert.Equal(8, vm.CoreTiles.Count);
        Assert.Equal("T0", vm.CoreTiles[0].Label);
        Assert.Equal(2, vm.CoreTiles[0].History.Length);

        // Toggle back to Physical Cores (4 tiles) via ToggleCoreDisplayModeCommand
        vm.ToggleCoreDisplayModeCommand.Execute(null);
        Assert.True(vm.IsPhysicalCoresMode);
        Assert.Equal(CoreDisplayMode.Physical, settings.Current.CoreDisplayMode);
        Assert.Equal(4, vm.CoreTiles.Count);
        Assert.Equal(2, vm.CoreTiles[0].History.Length);
    }

    [Fact]
    public async Task MissingOptionalSensors_RenderGracefulUnavailableFallback()
    {
        var telemetry = new FakeTelemetryProvider(() =>
            TelemetryFixtures.CreateSnapshot(
                cpuPercent: 18.0,
                packageTempC: null,
                cpuPowerWatts: null,
                gpuAvailable: false,
                fansAvailable: false,
                batteryPresent: false,
                npuAvailable: false,
                npuPercent: null));

        using var vm = new DashboardViewModel(
            telemetry,
            new FakeProcessTelemetryProvider(),
            new InMemorySettingsStore(),
            autoStartPolling: false);

        await vm.SampleOnceAsync();

        Assert.False(vm.HasHardwareSensors);
        Assert.Equal("18%", vm.CpuLoadText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.CpuTempText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.CpuPowerText);

        Assert.Equal(TelemetryFormatter.Unavailable, vm.GpuUtilText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.GpuClockText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.GpuTempText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.GpuHotspotTempText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.GpuPowerText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.GpuVramText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.GpuSharedMemText);

        Assert.False(vm.HasTemperatures);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.PeakTempText);
        Assert.False(vm.HasFans);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.FansSummaryText);
        Assert.False(vm.BatteryIsPresent);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.BatteryChargeText);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.BatteryPowerText);
        Assert.False(vm.HasNpu);
        Assert.Equal(TelemetryFormatter.Unavailable, vm.NpuUtilText);
    }

    [Fact]
    public async Task UpdateViewportSize_ResolvesDispositionsAndPackingPlanAcrossViewports()
    {
        bool npuAvailable = false;
        var telemetry = new FakeTelemetryProvider(() =>
            TelemetryFixtures.CreateSnapshot(npuAvailable: npuAvailable, npuPercent: npuAvailable ? 48.0 : null));

        using var vm = new DashboardViewModel(
            telemetry,
            new FakeProcessTelemetryProvider(),
            new InMemorySettingsStore(),
            autoStartPolling: false);

        await vm.SampleOnceAsync();

        (double W, double H, DashboardLayoutMode Mode, PackingDisposition Disposition)[] cases =
        [
            (1440.0, 900.0, DashboardLayoutMode.Wide, PackingDisposition.LeftAnchored),
            (1080.0, 1080.0, DashboardLayoutMode.Wide, PackingDisposition.TopAnchored),
            (500.0, 800.0, DashboardLayoutMode.Compact, PackingDisposition.TopAnchored),
            (1200.0, 310.0, DashboardLayoutMode.Wide, PackingDisposition.HorizontalRibbon),
            (380.0, 320.0, DashboardLayoutMode.Compact, PackingDisposition.HorizontalRibbon),
            (360.0, 680.0, DashboardLayoutMode.MiniStrip, PackingDisposition.MiniStrip)
        ];

        foreach ((double w, double h, DashboardLayoutMode expectedMode, PackingDisposition expectedDisp) in cases)
        {
            vm.UpdateViewportSize(w, h);
            Assert.Equal(expectedMode, vm.LayoutMode);
            Assert.Equal(expectedDisp, vm.LayoutDisposition);
            Assert.Equal(6, vm.CurrentPackingPlan.Placements.Count);
        }

        // Enabling NPU updates CurrentPackingPlan from 6 to 7 tiles
        npuAvailable = true;
        await vm.SampleOnceAsync();
        Assert.True(vm.HasNpu);
        Assert.Equal(7, vm.CurrentPackingPlan.Placements.Count);
        Assert.Contains(vm.CurrentPackingPlan.Placements, p => p.TileId == DashboardTileId.Npu);
    }

    [Fact]
    public async Task ApplyTelemetrySnapshot_PopulatesHeatmapVisualThermalBarRatioAndTileTooltips()
    {
        var telemetry = new FakeTelemetryProvider(() =>
            TelemetryFixtures.CreateSnapshot(
                cpuPercent: 55.0,
                packageTempC: 68.0,
                npuAvailable: true,
                npuPercent: 31.0,
                physicalCoreCount: 12,
                logicalThreadCount: 24));

        using var vm = new DashboardViewModel(
            telemetry,
            new FakeProcessTelemetryProvider(),
            new InMemorySettingsStore(),
            autoStartPolling: false);

        await vm.SampleOnceAsync();

        // Physical mode heatmap visuals
        Assert.Equal(12, vm.CoreTiles.Count);
        foreach (CoreTileViewModel core in vm.CoreTiles)
        {
            Assert.Equal(SiliconDieHeatmapMapper.Map(core.LoadPercent), core.HeatmapVisual);
        }

        // Logical mode heatmap visuals
        vm.SetCoreDisplayModeCommand.Execute(CoreDisplayMode.Logical);
        Assert.Equal(24, vm.CoreTiles.Count);
        foreach (CoreTileViewModel thread in vm.CoreTiles)
        {
            Assert.Equal(SiliconDieHeatmapMapper.Map(thread.LoadPercent), thread.HeatmapVisual);
        }

        // Thermal bar ratio matches core classifier
        Assert.True(vm.HasTemperatures);
        foreach (TemperatureItemViewModel item in vm.Temperatures)
        {
            Assert.Equal(ThermalThresholdClassifier.ComputeThermalBarRatio(item.TemperatureC), item.ThermalBarRatio, precision: 6);
        }

        // Collapsed-tile tooltips are populated and contain key telemetry
        Assert.Contains("AMD Ryzen Test CPU", vm.CpuTileTooltip);
        Assert.Contains("Test Radeon GPU", vm.GpuTileTooltip);
        Assert.Contains("Memory:", vm.MemoryTileTooltip);
        Assert.Contains("Thermals & Power", vm.ThermalsPowerTileTooltip);
        Assert.Contains("Storage", vm.StorageTileTooltip);
        Assert.Contains("Network", vm.NetworkTileTooltip);
        Assert.Contains("AMD XDNA NPU", vm.NpuTileTooltip);
    }
}
