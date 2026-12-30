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

    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--minimized" }, false)]
    [InlineData(new[] { "--benchmark-startup" }, true)]
    [InlineData(new[] { "--benchmark-startup=telemetry" }, true)]
    [InlineData(new[] { "--mock-snapshot", "peak-npu-load" }, true)]
    [InlineData(new[] { "--new-instance" }, true)]
    public void StartupProfiler_EvaluatesSingleInstanceBypassAndProcessWallMs(string[] args, bool expectedBypass)
    {
        Assert.Equal(expectedBypass, StartupProfiler.ShouldBypassSingleInstance(args));

        StartupProfiler.MarkProcessMain();
        StartupProfiler.RecordProcessWallMs(42.5);
        StartupProfiler.MarkFirstFrameRendered();
        StartupTimingReport report = StartupProfiler.Snapshot();

        Assert.Equal(42.5, report.ProcessWallMs);
        using JsonDocument doc = JsonDocument.Parse(report.ToJson());
        Assert.True(doc.RootElement.TryGetProperty("processWallMs", out JsonElement wall));
        Assert.Equal(42.5, wall.GetDouble(), 2);
    }

    [Fact]
    public async Task SensorPipeProtocol_AcceptsReadOnlyCommandsAndRoundTripsLengthPrefixedFrames()
    {
        byte[] pingBytes = SensorPipeProtocol.SerializeRequest(new SensorPipeRequest(SensorPipeConstants.ProtocolVersion, SensorPipeConstants.OpPing));
        Assert.True(SensorPipeProtocol.TryValidateRequest(pingBytes, out SensorPipeRequest? pingReq, out string pingErr));
        Assert.Equal(string.Empty, pingErr);
        Assert.Equal(SensorPipeConstants.OpPing, pingReq!.Op);

        byte[] sampleBytes = SensorPipeProtocol.SerializeRequest(new SensorPipeRequest(SensorPipeConstants.ProtocolVersion, SensorPipeConstants.OpSample));
        Assert.True(SensorPipeProtocol.TryValidateRequest(sampleBytes, out SensorPipeRequest? sampleReq, out _));
        Assert.Equal(SensorPipeConstants.OpSample, sampleReq!.Op);

        // Length-prefixed stream round-trip for a full sensor response
        var dto = new SensorPipeSnapshotDto(
            HasHardwareSensors: true,
            CpuName: "AMD Ryzen AI 9 HX PRO 370",
            CpuPackageTempC: 58.5,
            CpuPackagePowerWatts: 28.4,
            CpuClockMHz: 4150.0,
            CpuLoadPercent: 21.3,
            CpuCoreClocksMHz: [4200.0, 4100.0],
            CpuCoreTempsC: [56.0, 58.0],
            CpuCorePowersWatts: [3.1, 2.9],
            GpuName: "AMD Radeon 890M",
            GpuUtilizationPercent: 14.0,
            GpuCoreClockMHz: 1800.0,
            GpuTempC: 49.0,
            GpuHotspotTempC: 53.0,
            GpuPowerWatts: 9.5,
            GpuVramUsedMB: 1024.0,
            GpuVramTotalMB: 4096.0,
            GpuSharedMemoryUsedMB: 512.0,
            StorageTemperatures: [new SensorPipeStorageTempDto("NVMe0", "/nvme/0", 41.0)],
            Fans: [new FanReading("CPU Fan", 1650.0)],
            Temperatures: [new TemperatureReading("CPU", "CPU Package", 58.5)],
            Battery: new BatteryTelemetry(true, 82.0, 15.0, true, "Charging"));

        var response = new SensorPipeResponse(
            SensorPipeConstants.ProtocolVersion,
            Ok: true,
            Ready: true,
            ServiceVersion: "0.7.0",
            Snapshot: dto);

        byte[] serializedResp = SensorPipeProtocol.SerializeResponse(response);
        using var ms = new MemoryStream();
        await SensorPipeProtocol.WriteFrameAsync(ms, serializedResp, SensorPipeConstants.MaxResponseBytes, CancellationToken.None);
        ms.Position = 0;

        (byte[]? readPayload, bool oversized) = await SensorPipeProtocol.ReadFrameAsync(ms, SensorPipeConstants.MaxResponseBytes, CancellationToken.None);
        Assert.False(oversized);
        Assert.NotNull(readPayload);

        SensorPipeResponse? parsed = SensorPipeProtocol.DeserializeResponse(readPayload!);
        Assert.NotNull(parsed);
        Assert.True(parsed!.Ok);
        Assert.True(parsed.Ready);
        Assert.Equal("AMD Ryzen AI 9 HX PRO 370", parsed.Snapshot!.CpuName);
        Assert.Equal(58.5, parsed.Snapshot.CpuPackageTempC);
        Assert.Single(parsed.Snapshot.Fans);
        Assert.Equal(1650.0, parsed.Snapshot.Fans[0].Rpm);
    }

    [Theory]
    [InlineData("{\"v\":1,\"op\":\"kill\"}", SensorPipeConstants.ErrorUnsupportedCommand)]
    [InlineData("{\"v\":1,\"op\":\"exec\"}", SensorPipeConstants.ErrorUnsupportedCommand)]
    [InlineData("{\"v\":1,\"op\":\"write\"}", SensorPipeConstants.ErrorUnsupportedCommand)]
    [InlineData("{\"v\":1,\"op\":\"set_fan\"}", SensorPipeConstants.ErrorUnsupportedCommand)]
    [InlineData("{\"v\":1,\"op\":\"\"}", SensorPipeConstants.ErrorUnsupportedCommand)]
    [InlineData("{\"v\":2,\"op\":\"sample\"}", SensorPipeConstants.ErrorUnsupportedVersion)]
    [InlineData("{\"v\":0,\"op\":\"ping\"}", SensorPipeConstants.ErrorUnsupportedVersion)]
    [InlineData("{not-json", SensorPipeConstants.ErrorInvalidFrame)]
    public void SensorPipeProtocol_RejectsMutatingCommandsAndInvalidPayloads(string rawJson, string expectedError)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(rawJson);
        bool valid = SensorPipeProtocol.TryValidateRequest(bytes, out SensorPipeRequest? req, out string errorCode);

        Assert.False(valid);
        Assert.Null(req);
        Assert.Equal(expectedError, errorCode);
    }

    [Fact]
    public async Task SensorPipeProtocol_RejectsOversizedRequestFramesAbove4KiB()
    {
        byte[] oversizedPayload = new byte[SensorPipeConstants.MaxRequestBytes + 1];
        Array.Fill(oversizedPayload, (byte)'A');

        // Direct validation rejects > 4 KiB
        Assert.False(SensorPipeProtocol.TryValidateRequest(oversizedPayload, out _, out string err));
        Assert.Equal(SensorPipeConstants.ErrorInvalidFrame, err);

        // Stream framing rejects length header > MaxRequestBytes without reading unbounded payload
        using var ms = new MemoryStream();
        byte[] header = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header, SensorPipeConstants.MaxRequestBytes + 64);
        ms.Write(header, 0, header.Length);
        ms.Position = 0;

        (byte[]? payload, bool oversized) = await SensorPipeProtocol.ReadFrameAsync(ms, SensorPipeConstants.MaxRequestBytes, CancellationToken.None);
        Assert.True(oversized);
        Assert.Null(payload);
    }
}
