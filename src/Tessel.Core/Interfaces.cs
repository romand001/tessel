namespace Tessel.Core;

/// <summary>
/// Provides live system hardware, memory, storage, network, and optional NPU telemetry snapshots.
/// </summary>
public interface ITelemetryProvider : IDisposable
{
    /// <summary>
    /// Samples the current hardware and operating system telemetry snapshot.
    /// </summary>
    Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default);
}

/// <summary>
/// Provides on-demand live per-process telemetry for the Process Picker and Process Detail modals.
/// </summary>
public interface IProcessTelemetryProvider : IDisposable
{
    /// <summary>
    /// Samples all currently visible processes with CPU, memory, disk I/O, and optional GPU utilization.
    /// </summary>
    Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default);

    /// <summary>
    /// Samples a single process by PID, returning an exited snapshot based on <paramref name="lastKnown"/>
    /// if the process has terminated or its PID was reused.
    /// </summary>
    Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        CancellationToken ct = default);
}

/// <summary>
/// Persists and restores user dashboard preferences locally.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads persisted settings or returns defaults if unavailable or corrupt.
    /// </summary>
    AppSettings Load();

    /// <summary>
    /// Persists the supplied user settings.
    /// </summary>
    void Save(AppSettings settings);
}

/// <summary>
/// Live lifecycle state of a remote Tessel agent connection.
/// </summary>
public enum RemoteConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
    AuthFailed,
    CertificateMismatch
}

/// <summary>
/// Agent discovered on the local network via mDNS (_tessel._tcp.local.).
/// </summary>
public sealed record DiscoveredAgent(
    string AgentId,
    string DisplayName,
    string Host,
    int Port,
    string OsKind,
    string FingerprintPrefix);

/// <summary>
/// Bare LAN host discovered via `_ssh._tcp.local.` eligible for one-click SSH agent installation.
/// </summary>
public sealed record DiscoveredLanHost(
    string Hostname,
    string Host,
    int SshPort = 22,
    string OsHint = "SSH");

/// <summary>
/// Result of probing a remote agent's TLS leaf certificate prior to TOFU pairing approval.
/// </summary>
public sealed record TlsProbeResult(
    string Host,
    int Port,
    string CertificateFingerprintSha256);

/// <summary>
/// Secure platform storage for remote agent pairing tokens (DPAPI on Windows, Keychain on macOS,
/// or in-memory test double in unit tests).
/// </summary>
public interface ICredentialStore
{
    string? GetToken(string deviceId);
    void SaveToken(string deviceId, string token);
    void DeleteToken(string deviceId);
}

/// <summary>
/// Discovers Tessel headless agents advertising _tessel._tcp and SSH-capable LAN hosts advertising _ssh._tcp.
/// </summary>
public interface IDeviceDiscoveryService : IDisposable
{
    IReadOnlyList<DiscoveredAgent> DiscoveredAgents { get; }
    IReadOnlyList<DiscoveredLanHost> DiscoveredLanHosts => Array.Empty<DiscoveredLanHost>();
    event EventHandler? DiscoveredAgentsChanged;
    void Start();
    void Stop();
}

/// <summary>
/// Streaming TLS 1.3 tessel-wire/1 client connection to a single remote agent.
/// </summary>
public interface IRemoteAgentClient : IAsyncDisposable
{
    RemoteConnectionState State { get; }
    ServerManifestMessage? Manifest { get; }
    int? LatencyMs { get; }
    string? LastError { get; }

    event EventHandler<RemoteConnectionState>? StateChanged;
    event EventHandler<ServerManifestMessage>? ManifestReceived;
    event EventHandler<SystemTelemetrySnapshot>? TelemetryReceived;
    event EventHandler<IReadOnlyList<ProcessMetricsSnapshot>>? ProcessListReceived;
    event EventHandler<ProcessMetricsSnapshot?>? SingleProcessReceived;
    event EventHandler<int?>? LatencyUpdated;

    Task<TlsProbeResult> ProbeCertificateAsync(string host, int port, CancellationToken ct = default);
    Task<ServerManifestMessage> ConnectAsync(SavedRemoteDevice device, string token, int intervalMs, CancellationToken ct = default);
    Task SetCadenceAsync(int intervalMs, CancellationToken ct = default);
    Task SubscribeProcessesAsync(ProcessSubscriptionMode mode, int? pid = null, CancellationToken ct = default);
    Task UnsubscribeProcessesAsync(CancellationToken ct = default);
    Task DisconnectAsync(CancellationToken ct = default);
}

/// <summary>
/// Factory creating per-pane <see cref="IRemoteAgentClient"/> instances for remote devices.
/// </summary>
public interface IRemoteAgentClientFactory
{
    IRemoteAgentClient CreateClient();
}
