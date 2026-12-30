using System.Text.Json;
using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for source-generated <see cref="AppSettingsJsonContext"/> serialization
/// and <see cref="StartupProfiler"/> timing and CLI argument parsing.
/// </summary>
public sealed class StartupOptimizationTests
{
    [Fact]
    public void AppSettingsJsonContext_RoundTripsFullSettingsWithStringEnums()
    {
        var original = new AppSettings
        {
            WindowLeft = 180,
            WindowTop = 95,
            WindowWidth = 1360,
            WindowHeight = 820,
            AlwaysOnTop = true,
            SamplingIntervalMs = AppSettings.FastIntervalMs,
            CoreDisplayMode = CoreDisplayMode.Logical,
            RestoreWorkspaceLayout = true,
            LaunchOnStartup = true,
            MinimizeToTray = true,
            ThemeId = ThemePresetId.MidnightSlate,
            AccentId = AccentPresetId.Emerald,
            UiScale = UiScalePreset.Comfortable,
            ShowSparklineFill = false,
            ShowHeatmapGlow = false,
            TemperatureUnit = TemperatureUnit.Fahrenheit,
            NetworkUnit = NetworkUnit.BytesPerSecond,
            HistoryWindowSeconds = 120,
            WarmTempC = 65,
            HotTempC = 82,
            WarmLoadPercent = 60,
            HotLoadPercent = 88,
            HiddenTiles = [DashboardTileId.Storage, DashboardTileId.Network],
            NotificationsEnabled = true,
            NotificationCooldownSeconds = 90,
            NotifyOnThermalAlert = true,
            ThermalAlertTempC = 84,
            NotifyOnRemoteDisconnect = false,
            NotifyOnAppUpdate = true,
            CustomShortcuts = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [CommandIds.OpenSettings] = "Primary+Shift+K"
            },
            AutoCheckUpdates = false,
            IncludePrereleases = true,
            RecentCommandIds = [CommandIds.OpenSettings, CommandIds.OpenProcessPicker],
            SavedRemoteDevices =
            [
                new SavedRemoteDevice
                {
                    DeviceId = "remote:srv-01",
                    DisplayName = "Build Box",
                    Host = "10.0.0.15",
                    Port = 7483,
                    CertificateFingerprintSha256 = "AA:BB:CC",
                    OsKind = "linux",
                    SshUsername = "ops",
                    SshPort = 2222
                }
            ],
            WorkspaceLayout = new WorkspaceState
            {
                Root = PaneNode.Split(
                    "split-1",
                    SplitAxis.Vertical,
                    0.6,
                    PaneNode.Leaf("pane-1", PaneWorkspaceEngine.LocalDeviceId),
                    PaneNode.Leaf("pane-2", "remote:srv-01")),
                FocusedPaneId = "pane-2",
                MaximizedPaneId = null
            }
        };

        string json = JsonSerializer.Serialize(original, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains("\"MidnightSlate\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Logical\"", json, StringComparison.Ordinal);
        Assert.Contains("\"Vertical\"", json, StringComparison.Ordinal);

        AppSettings? roundTripped = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
        Assert.NotNull(roundTripped);
        Assert.Equal(original.WindowLeft, roundTripped!.WindowLeft);
        Assert.Equal(original.ThemeId, roundTripped.ThemeId);
        Assert.Equal(original.AccentId, roundTripped.AccentId);
        Assert.Equal(original.CoreDisplayMode, roundTripped.CoreDisplayMode);
        Assert.Equal(original.HiddenTiles, roundTripped.HiddenTiles);
        Assert.Equal("Primary+Shift+K", roundTripped.CustomShortcuts[CommandIds.OpenSettings]);
        Assert.Single(roundTripped.SavedRemoteDevices);
        Assert.Equal("remote:srv-01", roundTripped.SavedRemoteDevices[0].DeviceId);
        Assert.NotNull(roundTripped.WorkspaceLayout);
        Assert.Equal(SplitAxis.Vertical, roundTripped.WorkspaceLayout!.Root.Axis);
        Assert.Equal("pane-2", roundTripped.WorkspaceLayout.FocusedPaneId);
    }

    [Fact]
    public void StartupProfiler_RecordsMonotonicMilestonesAndFormatsJson()
    {
        StartupProfiler.MarkProcessMain();
        StartupProfiler.MarkAppInitialized();
        StartupProfiler.MarkWindowCreated();
        StartupProfiler.MarkWindowShown();
        StartupProfiler.MarkFirstFrameRendered();
        StartupProfiler.MarkFirstTelemetryApplied();

        StartupTimingReport report = StartupProfiler.Snapshot();
        Assert.NotNull(report.AppInitMs);
        Assert.NotNull(report.WindowCreatedMs);
        Assert.NotNull(report.WindowShownMs);
        Assert.NotNull(report.TimeToFirstFrameMs);
        Assert.NotNull(report.TimeToFirstTelemetryMs);
        Assert.True(report.TimeToFirstFrameMs!.Value >= report.WindowCreatedMs!.Value);
        Assert.True(report.TimeToFirstTelemetryMs!.Value >= report.TimeToFirstFrameMs.Value);

        string json = report.ToJson();
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("timeToFirstFrameMs", out JsonElement ttfr));
        Assert.True(ttfr.GetDouble() >= 0.0);
        Assert.True(doc.RootElement.TryGetProperty("timeToFirstTelemetryMs", out JsonElement ttlt));
        Assert.True(ttlt.GetDouble() >= 0.0);
    }

    [Theory]
    [InlineData(new string[0], false, false)]
    [InlineData(new[] { "--mock-snapshot", "peak-npu-load" }, false, false)]
    [InlineData(new[] { "--benchmark-startup" }, true, false)]
    [InlineData(new[] { "--benchmark-startup=telemetry" }, true, true)]
    [InlineData(new[] { "--benchmark-startup=full" }, true, true)]
    [InlineData(new[] { "--benchmark-startup", "--wait-telemetry" }, true, true)]
    public void StartupProfiler_ParsesBenchmarkArguments(string[] args, bool expectedFound, bool expectedWaitTelemetry)
    {
        bool found = StartupProfiler.TryParseBenchmarkArgument(args, out bool waitTelemetry);
        Assert.Equal(expectedFound, found);
        Assert.Equal(expectedWaitTelemetry, waitTelemetry);
    }
}
