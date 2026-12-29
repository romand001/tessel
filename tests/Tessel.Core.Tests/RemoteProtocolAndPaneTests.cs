using System.Text.Json;
using Tessel.Core;
using Xunit;

namespace Tessel.Core.Tests;

public sealed class RemoteProtocolAndPaneTests
{
    [Fact]
    public void Reassembler_HandlesHotPlugCountMismatchWithSafeFallbackLabels()
    {
        var manifest = new ServerManifestMessage(
            ProtocolVersion: 1,
            AgentId: "a1",
            Hostname: "srv",
            OsKind: "linux",
            OsVersion: "6.8",
            Arch: "x86_64",
            AgentVersion: "1.0.0",
            CpuName: "Test CPU",
            PhysicalCoreCount: 1,
            LogicalThreadCount: 1,
            PhysicalCoreLabels: ["C0"],
            LogicalThreadLabels: ["T0"],
            GpuName: "Test GPU",
            GpuVramTotalMB: null,
            MemoryTotalGB: 16.0,
            DriveNames: ["nvme0"],
            FanNames: ["FanA"],
            NpuName: null,
            HasBattery: false,
            IsElevated: false,
            HasHardwareSensors: true);

        var tick = new TelemetryTickMessage(
            TimestampUnixMs: 1767000000000L,
            UptimeSeconds: 120,
            ProcessCount: 50,
            ThreadCount: 200,
            CpuTotalLoadPercent: 20,
            CpuClockMHz: 3200,
            CpuPackageTempC: 50,
            CpuPowerWatts: 25,
            PhysicalCoreMetrics: [new WireCoreMetrics(20, 3200, 50, null), new WireCoreMetrics(10, 3000, null, null)],
            LogicalThreadMetrics: [new WireCoreMetrics(20, 3200, 50, null), new WireCoreMetrics(10, 3000, null, null)],
            Gpu: new WireGpuMetrics(null, null, null, null, null, null, null, false),
            Memory: new WireMemoryMetrics(4, 12, null, null, null, 25),
            Temperatures: [],
            Power: new WirePowerMetrics(25, null, null, [1200, 900], new BatteryTelemetry(false, null, null, null, null)),
            Storage: new WireStorageMetrics(0, 0, null, [new WireDriveMetrics(35, 0, 0, 0), new WireDriveMetrics(40, 10, 20, 5)]),
            Network: new NetworkTelemetry("eth0", 100, 50, "1 Gbps", true),
            Npu: new WireNpuMetrics(false, null));

        SystemTelemetrySnapshot snap = RemoteSnapshotReassembler.Reassemble(manifest, tick);
        Assert.Equal(["C0", "C1"], snap.Cpu.PhysicalCores.Select(c => c.Label).ToArray());
        Assert.Equal(["T0", "T1"], snap.Cpu.LogicalThreads.Select(c => c.Label).ToArray());
        Assert.Equal(["nvme0", "Drive #2"], snap.Storage.Drives.Select(d => d.Name).ToArray());
        Assert.Equal(["FanA", "Fan #2"], snap.PowerCooling.Fans.Select(f => f.Name).ToArray());
    }

    [Fact]
    public async Task AsyncStreamFraming_RoundTripsMultipleFramesAndCleanEof()
    {
        using var ms = new MemoryStream();
        byte[] f1 = TesselWireCodec.EncodePing(new PingMessage(1, 1000));
        byte[] f2 = TesselWireCodec.EncodePong(new PongMessage(1, 1000));
        await ms.WriteAsync(f1);
        await ms.WriteAsync(f2);
        ms.Position = 0;

        var r1 = await TesselWireCodec.ReadFrameAsync(ms);
        Assert.NotNull(r1);
        Assert.Equal(WireMessageType.Ping, r1.Value.MessageType);
        Assert.Equal(1UL, TesselWireCodec.DecodePing(r1.Value.Payload).Seq);

        var r2 = await TesselWireCodec.ReadFrameAsync(ms);
        Assert.NotNull(r2);
        Assert.Equal(WireMessageType.Pong, r2.Value.MessageType);
        Assert.Equal(1UL, TesselWireCodec.DecodePong(r2.Value.Payload).Seq);

        var eof = await TesselWireCodec.ReadFrameAsync(ms);
        Assert.Null(eof);
    }

    [Fact]
    public void FixedTimeTokenEquals_ComparesExactTokensSafely()
    {
        Assert.True(RemoteEndpointHelpers.FixedTimeTokenEquals("TESL-1234", "TESL-1234"));
        Assert.False(RemoteEndpointHelpers.FixedTimeTokenEquals("TESL-1234", "TESL-1235"));
        Assert.False(RemoteEndpointHelpers.FixedTimeTokenEquals("TESL-1234", "TESL-123"));
        Assert.False(RemoteEndpointHelpers.FixedTimeTokenEquals("", ""));
        Assert.False(RemoteEndpointHelpers.FixedTimeTokenEquals(null, "a"));
    }

    [Fact]
    public void WorkspaceState_JsonRoundTripAndNormalizeSanitizesDuplicatesAndRatios()
    {
        var raw = new WorkspaceState
        {
            Root = PaneNode.Split("split-1", SplitAxis.Horizontal, 0.99,
                PaneNode.Leaf("pane-1", "local"),
                PaneNode.Split("split-2", SplitAxis.Vertical, 0.01,
                    PaneNode.Leaf("pane-2", "remote:nas"),
                    PaneNode.Leaf("pane-3", "local"))), // duplicate device must collapse!
            FocusedPaneId = "missing-id",
            MaximizedPaneId = "missing-id"
        };

        string json = JsonSerializer.Serialize(raw);
        WorkspaceState? roundTripped = JsonSerializer.Deserialize<WorkspaceState>(json);
        WorkspaceState normalized = PaneWorkspaceEngine.Normalize(roundTripped);

        var leaves = PaneWorkspaceEngine.CollectLeaves(normalized.Root);
        Assert.Equal(2, leaves.Count);
        Assert.Equal(["local", "remote:nas"], leaves.Select(l => l.DeviceId!).ToArray());
        Assert.Equal("pane-1", normalized.FocusedPaneId);
        Assert.Null(normalized.MaximizedPaneId);
        Assert.Equal(PaneWorkspaceEngine.MaxSplitRatio, normalized.Root.Ratio, 6);
    }

    [Fact]
    public void AppSettings_NormalizesSavedRemoteDevicesWithoutPlaintextSecrets()
    {
        var devices = AppSettings.NormalizeSavedRemoteDevices(
        [
            new SavedRemoteDevice { DeviceId = "local", Host = "127.0.0.1" }, // ignored
            new SavedRemoteDevice { DeviceId = "remote:1", DisplayName = "", Host = "10.0.0.5", Port = 0, CertificateFingerprintSha256 = "aabbccddeeff00112233445566778899aabbccddeeff00112233445566778899" },
            new SavedRemoteDevice { DeviceId = "remote:1", DisplayName = "dup", Host = "10.0.0.6", Port = 7483 }
        ]);

        Assert.Single(devices);
        Assert.Equal("remote:1", devices[0].DeviceId);
        Assert.Equal("10.0.0.5", devices[0].DisplayName);
        Assert.Equal(TesselWireConstants.DefaultPort, devices[0].Port);
        Assert.StartsWith("AA:BB:CC:", devices[0].CertificateFingerprintSha256);
    }
}
