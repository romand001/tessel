using Tessel.Core;
using Tessel.Linux.Telemetry;

namespace Tessel.Linux.Tests;

internal static class TelemetryFixtures
{
    public static SystemTelemetrySnapshot CreateSnapshot(
        double cpuLoad = 42.0,
        double? packageTempC = 64.0,
        double? gpuPowerWatts = 38.0,
        bool isSharedApu = false,
        bool npuAvailable = false,
        double? npuPercent = null)
    {
        var physicalCores = Enumerable.Range(0, 4)
            .Select(i => new CoreSample(i, $"C{i}", Math.Min(100.0, cpuLoad + i * 7.0), 4200.0, packageTempC.HasValue ? packageTempC.Value - i : null, null))
            .ToArray();

        var logicalThreads = Enumerable.Range(0, 8)
            .Select(i => new CoreSample(i, $"T{i}", Math.Min(100.0, cpuLoad + i * 4.0), 4200.0, packageTempC, null))
            .ToArray();

        var temps = packageTempC.HasValue
            ? new[]
            {
                new TemperatureReading("CPU", "Package id 0", packageTempC.Value),
                new TemperatureReading("GPU", "GPU Edge", Math.Max(30.0, packageTempC.Value - 5.0)),
                new TemperatureReading("Storage", "nvme0n1", 44.0)
            }
            : Array.Empty<TemperatureReading>();

        return new SystemTelemetrySnapshot(
            DateTimeOffset.UtcNow,
            TimeSpan.FromHours(5),
            ProcessCount: 210,
            ThreadCount: 1640,
            IsElevated: false,
            HasHardwareSensors: packageTempC.HasValue,
            Cpu: new CpuTelemetry("AMD Ryzen 9 Linux Test", cpuLoad, 4350.0, packageTempC, 55.0, 4, 8, logicalThreads, physicalCores),
            Gpu: new GpuTelemetry("NVIDIA RTX Linux Test", 34.0, 1850.0, packageTempC.HasValue ? 58.0 : null, 66.0, gpuPowerWatts, 4096.0, 16384.0, null, isSharedApu),
            Memory: new MemoryTelemetry(18.5, 64.0, 45.5, 22.0, 72.0, 12.0, 28.9),
            Temperatures: temps,
            PowerCooling: new PowerCoolingTelemetry(55.0, gpuPowerWatts, gpuPowerWatts.HasValue ? 55.0 + gpuPowerWatts.Value : null, [new FanReading("CPU Fan", 1250)], new BatteryTelemetry(false, null, null, null, null)),
            Storage: new StorageTelemetry(52_428_800, 18_874_368, 22.0, [new StorageDriveTelemetry("nvme0n1", 44.0, 52_428_800, 18_874_368, 22.0)]),
            Network: new NetworkTelemetry("enp5s0", 12_500_000, 1_500_000, "2.5 Gbps", true),
            Npu: new NpuTelemetry(npuAvailable, npuAvailable ? "AMD XDNA NPU" : null, npuAvailable ? (npuPercent ?? 48.0) : null));
    }

    public static IReadOnlyList<ProcessMetricsSnapshot> CreateProcesses() =>
    [
        new ProcessMetricsSnapshot(101, 1, "systemd", 0.2, 24 * 1024 * 1024, 10 * 1024 * 1024, 0, null, 1, 40, TimeSpan.FromHours(5), false, DateTimeOffset.UtcNow.AddHours(-5)),
        new ProcessMetricsSnapshot(420, 101, "dotnet", 18.4, 310 * 1024 * 1024, 240 * 1024 * 1024, 4_194_304, 12.0, 32, 180, TimeSpan.FromMinutes(15), false, DateTimeOffset.UtcNow.AddMinutes(-15)),
        new ProcessMetricsSnapshot(888, 101, "cargo", 62.5, 920 * 1024 * 1024, 800 * 1024 * 1024, 16_777_216, 0.0, 16, 95, TimeSpan.FromMinutes(3), false, DateTimeOffset.UtcNow.AddMinutes(-3))
    ];
}

internal sealed class FakeTelemetryProvider(Func<SystemTelemetrySnapshot> factory) : ITelemetryProvider
{
    public Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default) => Task.FromResult(factory());
    public void Dispose() { }
}

internal sealed class FakeProcessTelemetryProvider(IReadOnlyList<ProcessMetricsSnapshot>? initial = null) : IProcessTelemetryProvider
{
    public IReadOnlyList<ProcessMetricsSnapshot> Processes { get; set; } = initial ?? TelemetryFixtures.CreateProcesses();

    public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default) =>
        Task.FromResult(Processes);

    public Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(int pid, ProcessMetricsSnapshot? lastKnown, CancellationToken ct = default)
    {
        ProcessMetricsSnapshot? match = Processes.FirstOrDefault(p => p.Pid == pid);
        return Task.FromResult(match ?? (lastKnown is not null ? lastKnown with { IsExited = true } : null));
    }

    public void Dispose() { }
}

internal sealed class InMemorySettingsStore(AppSettings? initial = null) : ISettingsStore
{
    public AppSettings Current { get; private set; } = initial ?? new AppSettings();
    public int SaveCalls { get; private set; }
    public AppSettings Load() => Current;
    public void Save(AppSettings settings)
    {
        Current = settings;
        SaveCalls++;
    }
}

internal sealed class RecordingNotificationService : INotificationService
{
    public List<AppNotification> Sent { get; } = new();
    public void Send(AppNotification notification) => Sent.Add(notification);
}

internal sealed class RecordingStartupService : IStartupRegistrationService
{
    public bool IsSupported => true;
    public bool Enabled { get; set; }
    public int Calls { get; private set; }
    public bool IsEnabled() => Enabled;
    public bool TrySetEnabled(bool enabled, out string? errorMessage)
    {
        Calls++;
        Enabled = enabled;
        errorMessage = null;
        return true;
    }
}

internal sealed class RecordingTrayService : ITrayIconService
{
    public bool IsVisible { get; private set; }
    public bool AlwaysOnTop { get; private set; }
    public event EventHandler? ShowWindowRequested;
    public event EventHandler? CommandPaletteRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ToggleAlwaysOnTopRequested;
    public event EventHandler? RestartRequested;
    public event EventHandler? QuitRequested;

    public void SetVisible(bool visible) => IsVisible = visible;
    public void UpdateAlwaysOnTopState(bool alwaysOnTop) => AlwaysOnTop = alwaysOnTop;
    public void TriggerQuit() => QuitRequested?.Invoke(this, EventArgs.Empty);
    public void TriggerShow() => ShowWindowRequested?.Invoke(this, EventArgs.Empty);
    public void TriggerCommandPalette() => CommandPaletteRequested?.Invoke(this, EventArgs.Empty);
    public void TriggerSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);
    public void TriggerToggleAlwaysOnTop() => ToggleAlwaysOnTopRequested?.Invoke(this, EventArgs.Empty);
    public void TriggerRestart() => RestartRequested?.Invoke(this, EventArgs.Empty);
    public void Dispose() { }
}

internal sealed class RecordingLifecycleService : IAppLifecycleService
{
    public int RestartCalls { get; private set; }
    public int QuitCalls { get; private set; }
    public string? LastOpenedFolder { get; private set; }
    public string? LastOpenedUrl { get; private set; }
    public string? LastClipboardText { get; private set; }

    public void RestartApplication() => RestartCalls++;
    public void QuitApplication() => QuitCalls++;
    public void OpenFolderInFileManager(string path) => LastOpenedFolder = path;
    public void OpenUrlInBrowser(string url) => LastOpenedUrl = url;
    public void CopyTextToClipboard(string text) => LastClipboardText = text;
}

internal sealed class FakeNvmlProvider(NvmlGpuSnapshot gpu, IReadOnlyDictionary<int, double>? procUtil = null) : INvmlProvider
{
    public NvmlGpuSnapshot? SampleGpu() => gpu;
    public IReadOnlyDictionary<int, double> SampleProcessUtilization() => procUtil ?? new Dictionary<int, double>();
    public void Dispose() { }
}

internal sealed class FakeRemoteAgentClient : IRemoteAgentClient
{
    public RemoteConnectionState State { get; private set; } = RemoteConnectionState.Disconnected;
    public ServerManifestMessage? Manifest { get; private set; }
    public int? LatencyMs { get; private set; }
    public string? LastError { get; private set; }

    public event EventHandler<RemoteConnectionState>? StateChanged;
    public event EventHandler<ServerManifestMessage>? ManifestReceived;
    public event EventHandler<SystemTelemetrySnapshot>? TelemetryReceived;
    public event EventHandler<IReadOnlyList<ProcessMetricsSnapshot>>? ProcessListReceived;
    public event EventHandler<ProcessMetricsSnapshot?>? SingleProcessReceived;
    public event EventHandler<int?>? LatencyUpdated;

    public string ProbeFingerprint { get; set; } = new('a', 64);

    public Task<TlsProbeResult> ProbeCertificateAsync(string host, int port, CancellationToken ct = default) =>
        Task.FromResult(new TlsProbeResult(host, port, ProbeFingerprint));

    public Task<ServerManifestMessage> ConnectAsync(SavedRemoteDevice device, string token, int intervalMs, CancellationToken ct = default)
    {
        var manifest = new ServerManifestMessage(
            ProtocolVersion: 1,
            AgentId: device.DeviceId,
            Hostname: device.DisplayName,
            OsKind: device.OsKind ?? "linux",
            OsVersion: "Ubuntu 24.04",
            Arch: "x86_64",
            AgentVersion: "0.2.0",
            CpuName: "Remote Xeon",
            PhysicalCoreCount: 4,
            LogicalThreadCount: 8,
            PhysicalCoreLabels: ["C0", "C1", "C2", "C3"],
            LogicalThreadLabels: ["T0", "T1", "T2", "T3", "T4", "T5", "T6", "T7"],
            GpuName: "Remote GPU",
            GpuVramTotalMB: 8192,
            MemoryTotalGB: 32,
            DriveNames: ["nvme0n1"],
            FanNames: [],
            NpuName: null,
            HasBattery: false,
            IsElevated: false,
            HasHardwareSensors: true);

        Manifest = manifest;
        SetState(RemoteConnectionState.Connected);
        ManifestReceived?.Invoke(this, manifest);
        LatencyMs = 4;
        LatencyUpdated?.Invoke(this, 4);
        TelemetryReceived?.Invoke(this, TelemetryFixtures.CreateSnapshot(cpuLoad: 55.0));
        return Task.FromResult(manifest);
    }

    public void SimulateDisconnect() => SetState(RemoteConnectionState.Reconnecting);

    public void PushProcesses(IReadOnlyList<ProcessMetricsSnapshot> list) => ProcessListReceived?.Invoke(this, list);
    public void PushSingleProcess(ProcessMetricsSnapshot? proc) => SingleProcessReceived?.Invoke(this, proc);

    public Task SetCadenceAsync(int intervalMs, CancellationToken ct = default) => Task.CompletedTask;
    public Task SubscribeProcessesAsync(ProcessSubscriptionMode mode, int? pid = null, CancellationToken ct = default) => Task.CompletedTask;
    public Task UnsubscribeProcessesAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task DisconnectAsync(CancellationToken ct = default)
    {
        SetState(RemoteConnectionState.Disconnected);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void SetState(RemoteConnectionState next)
    {
        State = next;
        StateChanged?.Invoke(this, next);
    }
}

internal sealed class FakeRemoteAgentClientFactory(Func<FakeRemoteAgentClient>? factory = null) : IRemoteAgentClientFactory
{
    public List<FakeRemoteAgentClient> Created { get; } = new();

    public IRemoteAgentClient CreateClient()
    {
        FakeRemoteAgentClient c = factory?.Invoke() ?? new FakeRemoteAgentClient();
        Created.Add(c);
        return c;
    }
}
