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
/// Optional extension implemented by file-backed <see cref="ISettingsStore"/> implementations
/// so the UI can reveal the active settings file without coupling to a platform-specific store type.
/// </summary>
public interface IFileBackedSettingsStore : ISettingsStore
{
    string FilePath { get; }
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
/// Bare network host discovered via `~/.ssh/config`, mDNS (`_ssh._tcp`, `_sftp-ssh._tcp`, `_workstation._tcp`),
/// or on-demand LAN probing eligible for one-click SSH agent installation.
/// </summary>
public sealed record DiscoveredLanHost(
    string Hostname,
    string Host,
    int SshPort = 22,
    string OsHint = "SSH",
    string? SshUsername = null,
    string Source = "mDNS",
    IReadOnlyList<string>? Aliases = null);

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
/// Discovers Tessel headless agents advertising _tessel._tcp and SSH-capable hosts via ~/.ssh/config,
/// broadened mDNS, and on-demand ARP/subnet probing.
/// </summary>
public interface IDeviceDiscoveryService : IDisposable
{
    IReadOnlyList<DiscoveredAgent> DiscoveredAgents { get; }
    IReadOnlyList<DiscoveredLanHost> DiscoveredLanHosts => Array.Empty<DiscoveredLanHost>();
    bool IsScanning => false;
    string? ScanStatusText => null;
    event EventHandler? DiscoveredAgentsChanged;
    void Start();
    void Stop();
    Task RefreshDiscoveryAsync(bool fullSubnetScan = false, CancellationToken ct = default) => Task.CompletedTask;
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

/// <summary>
/// Category of an OS-native notification emitted by Tessel.
/// </summary>
public enum NotificationCategory
{
    Thermal,
    RemoteDisconnect,
    AppUpdate,
    Test
}

/// <summary>
/// Immutable payload for an OS-native notification.
/// </summary>
public sealed record AppNotification(
    NotificationCategory Category,
    string Title,
    string Body,
    string TargetKey);

/// <summary>
/// Delivers OS-native notifications (Windows tray balloon/toast, macOS UNUserNotificationCenter, or test double).
/// </summary>
public interface INotificationService
{
    void Send(AppNotification notification);
}

/// <summary>
/// Registers or removes Tessel from OS login startup (Windows Task Scheduler elevated task / macOS LaunchAgent).
/// </summary>
public interface IStartupRegistrationService
{
    bool IsSupported { get; }
    bool TrySetEnabled(bool enabled, out string? errorMessage);
    bool IsEnabled();
}

/// <summary>
/// Manages the OS system tray / menu bar icon when Minimize-to-Tray is enabled.
/// </summary>
public interface ITrayIconService : IDisposable
{
    bool IsVisible { get; }
    event EventHandler? ShowWindowRequested;
    event EventHandler? CommandPaletteRequested;
    event EventHandler? SettingsRequested;
    event EventHandler? ToggleAlwaysOnTopRequested;
    event EventHandler? RestartRequested;
    event EventHandler? QuitRequested;
    void SetVisible(bool visible);
    void UpdateAlwaysOnTopState(bool alwaysOnTop);
}

/// <summary>
/// Metadata for a discovered GitHub Release update.
/// </summary>
public sealed record ReleaseUpdateInfo(
    string CurrentVersion,
    string LatestVersion,
    string TagName,
    bool IsUpdateAvailable,
    bool IsPrerelease,
    string ReleaseNotes,
    string ReleasePageUrl,
    string? AssetName,
    string? AssetDownloadUrl,
    string? ChecksumsDownloadUrl);

/// <summary>
/// Progress callback payload while downloading and verifying a release installer.
/// </summary>
public sealed record UpdateDownloadProgress(
    string Stage,
    double Fraction,
    long BytesReceived,
    long? TotalBytes);

/// <summary>
/// Outcome of downloading, SHA-256 verifying, and launching a GitHub Release installer.
/// </summary>
public sealed record UpdateInstallResult(
    bool Succeeded,
    string Message,
    string? DownloadedFilePath = null);

/// <summary>
/// Checks GitHub Releases for newer Tessel versions and downloads/verifies/launches the platform installer.
/// </summary>
public interface IAppUpdateService
{
    Task<ReleaseUpdateInfo> CheckForUpdatesAsync(
        string currentVersion,
        bool includePrereleases,
        CancellationToken ct = default);

    Task<UpdateInstallResult> DownloadVerifyAndLaunchAsync(
        ReleaseUpdateInfo updateInfo,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default);
}

/// <summary>
/// Handles app restart, explicit quit, opening folders/URLs, and clipboard copying cleanly behind a test seam.
/// </summary>
public interface IAppLifecycleService
{
    void RestartApplication();
    void QuitApplication();
    void OpenFolderInFileManager(string path);
    void OpenUrlInBrowser(string url);
    void CopyTextToClipboard(string text);
}

/// <summary>
/// Live availability state of the Windows local elevated hardware sensor service.
/// </summary>
public enum SensorServiceState
{
    NotSupported,
    Running,
    NotInstalled,
    Stopped,
    ElevatedInProcess
}

/// <summary>
/// Queries and manages the optional local elevated Windows hardware sensor service behind a testable seam.
/// </summary>
public interface ISensorServiceManager
{
    bool IsSupported { get; }
    SensorServiceState QueryState();
    Task<(bool Succeeded, string Message)> InstallOrStartAsync(CancellationToken ct = default);
    void RestartElevated();
    event EventHandler? StatusChanged;
}
