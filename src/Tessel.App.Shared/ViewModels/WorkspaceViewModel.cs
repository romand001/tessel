using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Tessel.App.Services;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// No-op telemetry provider placeholder used by remote <see cref="DashboardViewModel"/> panes
/// whose snapshots are pushed externally over a streaming TLS 1.3 connection.
/// </summary>
internal sealed class PushOnlyTelemetryProvider : ITelemetryProvider
{
    public Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default) =>
        Task.FromCanceled<SystemTelemetrySnapshot>(new CancellationToken(canceled: true));

    public void Dispose() { }
}

internal sealed class NoOpProcessTelemetryProvider : IProcessTelemetryProvider
{
    public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ProcessMetricsSnapshot>>(Array.Empty<ProcessMetricsSnapshot>());

    public Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(int pid, ProcessMetricsSnapshot? lastKnown, CancellationToken ct = default) =>
        Task.FromResult(lastKnown);

    public void Dispose() { }
}

/// <summary>
/// Adapter presenting a streaming <see cref="IRemoteAgentClient"/>'s demand-driven process ticks
/// as an <see cref="IProcessTelemetryProvider"/> for <see cref="ProcessPickerViewModel"/> and <see cref="ProcessDetailViewModel"/>.
/// </summary>
internal sealed class RemoteProcessProviderAdapter : IProcessTelemetryProvider
{
    private readonly IRemoteAgentClient _client;
    private readonly object _sync = new();
    private IReadOnlyList<ProcessMetricsSnapshot> _latestList = Array.Empty<ProcessMetricsSnapshot>();
    private ProcessMetricsSnapshot? _latestSingle;
    private TaskCompletionSource<IReadOnlyList<ProcessMetricsSnapshot>>? _pendingList;
    private TaskCompletionSource<ProcessMetricsSnapshot?>? _pendingSingle;

    public RemoteProcessProviderAdapter(IRemoteAgentClient client)
    {
        _client = client;
        _client.ProcessListReceived += OnProcessListReceived;
        _client.SingleProcessReceived += OnSingleProcessReceived;
    }

    public async Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default)
    {
        TaskCompletionSource<IReadOnlyList<ProcessMetricsSnapshot>>? waiter = null;
        lock (_sync)
        {
            if (_latestList.Count > 0)
            {
                return _latestList;
            }
            _pendingList ??= new TaskCompletionSource<IReadOnlyList<ProcessMetricsSnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
            waiter = _pendingList;
        }

        if (_client.State != RemoteConnectionState.Connected)
        {
            return _latestList;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            return await waiter.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch
        {
            lock (_sync) { return _latestList; }
        }
    }

    public async Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(int pid, ProcessMetricsSnapshot? lastKnown, CancellationToken ct = default)
    {
        TaskCompletionSource<ProcessMetricsSnapshot?>? waiter = null;
        lock (_sync)
        {
            if (_latestSingle is not null && _latestSingle.Pid == pid)
            {
                return _latestSingle;
            }
            _pendingSingle ??= new TaskCompletionSource<ProcessMetricsSnapshot?>(TaskCreationOptions.RunContinuationsAsynchronously);
            waiter = _pendingSingle;
        }

        if (_client.State != RemoteConnectionState.Connected)
        {
            return lastKnown;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            return await waiter.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch
        {
            lock (_sync) { return _latestSingle ?? lastKnown; }
        }
    }

    public void ClearCache()
    {
        lock (_sync)
        {
            _latestList = Array.Empty<ProcessMetricsSnapshot>();
            _latestSingle = null;
            _pendingList = null;
            _pendingSingle = null;
        }
    }

    public void Dispose()
    {
        _client.ProcessListReceived -= OnProcessListReceived;
        _client.SingleProcessReceived -= OnSingleProcessReceived;
    }

    private void OnProcessListReceived(object? sender, IReadOnlyList<ProcessMetricsSnapshot> list)
    {
        TaskCompletionSource<IReadOnlyList<ProcessMetricsSnapshot>>? waiter;
        lock (_sync)
        {
            _latestList = list;
            waiter = _pendingList;
            _pendingList = null;
        }
        waiter?.TrySetResult(list);
    }

    private void OnSingleProcessReceived(object? sender, ProcessMetricsSnapshot? proc)
    {
        TaskCompletionSource<ProcessMetricsSnapshot?>? waiter;
        lock (_sync)
        {
            _latestSingle = proc;
            waiter = _pendingSingle;
            _pendingSingle = null;
        }
        waiter?.TrySetResult(proc);
    }
}

/// <summary>
/// Per-pane ViewModel wrapping a device's <see cref="DashboardViewModel"/> alongside remote connection state,
/// latency, header display metadata, and exponential-backoff reconnection lifecycle.
/// </summary>
public sealed class DevicePaneViewModel : ObservableObject, IAsyncDisposable
{
    private readonly SavedRemoteDevice? _remoteDevice;
    private readonly ICredentialStore? _credentialStore;
    private readonly Func<int>? _intervalProvider;
    private readonly RemoteProcessProviderAdapter? _remoteProcessAdapter;
    private readonly IProcessTelemetryProvider _processProvider;
    private readonly Action<Action> _dispatchToUi;

    private CancellationTokenSource? _reconnectCts;
    private Task? _reconnectTask;
    private bool _disposed;

    private string _displayName;
    private string _osTag;
    private string? _agentVersion;
    private readonly string _appVersion;
    private RemoteConnectionState _connectionState;
    private int? _latencyMs;
    private string _statusBadgeText;
    private bool _isFocused;
    private bool _isMaximized;

    public DevicePaneViewModel(
        string deviceId,
        string displayName,
        string osTag,
        DashboardViewModel dashboard,
        IProcessTelemetryProvider processProvider,
        bool ownsDashboard,
        Action<Action> dispatchToUi)
    {
        DeviceId = deviceId;
        IsRemote = false;
        _displayName = displayName;
        _osTag = osTag;
        _appVersion = RemoteAgentDeployer.DefaultAppVersion;
        Dashboard = dashboard;
        _processProvider = processProvider;
        OwnsDashboard = ownsDashboard;
        _dispatchToUi = dispatchToUi;
        _connectionState = RemoteConnectionState.Connected;
        _statusBadgeText = "LOCAL";
    }

    public DevicePaneViewModel(
        SavedRemoteDevice device,
        DashboardViewModel dashboard,
        IRemoteAgentClient remoteClient,
        ICredentialStore credentialStore,
        Func<int> intervalProvider,
        Action<Action> dispatchToUi,
        string appVersion = RemoteAgentDeployer.DefaultAppVersion)
    {
        _remoteDevice = device ?? throw new ArgumentNullException(nameof(device));
        DeviceId = device.DeviceId;
        IsRemote = true;
        _displayName = device.DisplayName;
        _osTag = (device.OsKind ?? "REMOTE").ToUpperInvariant();
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? RemoteAgentDeployer.DefaultAppVersion : appVersion;
        Dashboard = dashboard;
        RemoteClient = remoteClient ?? throw new ArgumentNullException(nameof(remoteClient));
        _credentialStore = credentialStore;
        _intervalProvider = intervalProvider;
        _dispatchToUi = dispatchToUi;
        OwnsDashboard = true;

        _remoteProcessAdapter = new RemoteProcessProviderAdapter(remoteClient);
        _processProvider = _remoteProcessAdapter;
        _connectionState = RemoteConnectionState.Connecting;
        _statusBadgeText = "CONNECTING";

        remoteClient.StateChanged += OnClientStateChanged;
        remoteClient.ManifestReceived += OnClientManifestReceived;
        remoteClient.TelemetryReceived += OnClientTelemetryReceived;
        remoteClient.LatencyUpdated += OnClientLatencyUpdated;
    }

    public string DeviceId { get; }
    public bool IsRemote { get; }
    public bool OwnsDashboard { get; }
    public DashboardViewModel Dashboard { get; }
    public IRemoteAgentClient? RemoteClient { get; }
    public IProcessTelemetryProvider ProcessProvider => _processProvider;

    public string DisplayName
    {
        get => _displayName;
        private set => SetProperty(ref _displayName, value);
    }

    public string OsTag
    {
        get => _osTag;
        private set => SetProperty(ref _osTag, value);
    }

    public event EventHandler<(RemoteConnectionState Previous, RemoteConnectionState Next)>? ConnectionStateTransitioned;

    public RemoteConnectionState ConnectionState
    {
        get => _connectionState;
        private set
        {
            RemoteConnectionState prev = _connectionState;
            if (SetProperty(ref _connectionState, value))
            {
                OnPropertyChanged(nameof(IsDimmed));
                OnPropertyChanged(nameof(IsConnected));
                OnPropertyChanged(nameof(NeedsRepair));
                UpdateStatusBadgeText();
                ConnectionStateTransitioned?.Invoke(this, (prev, value));
            }
        }
    }

    public string? AgentVersion
    {
        get => _agentVersion;
        private set
        {
            if (SetProperty(ref _agentVersion, value))
            {
                OnPropertyChanged(nameof(IsUpdateAvailable));
            }
        }
    }

    public bool IsUpdateAvailable => IsRemote && AgentVersionComparer.IsUpdateAvailable(_agentVersion, _appVersion);
    public bool NeedsRepair => IsRemote && _connectionState is RemoteConnectionState.AuthFailed or RemoteConnectionState.CertificateMismatch;

    public int? LatencyMs
    {
        get => _latencyMs;
        private set
        {
            if (SetProperty(ref _latencyMs, value))
            {
                UpdateStatusBadgeText();
            }
        }
    }

    public string StatusBadgeText
    {
        get => _statusBadgeText;
        private set => SetProperty(ref _statusBadgeText, value);
    }

    public bool IsConnected => !IsRemote || _connectionState == RemoteConnectionState.Connected;
    public bool IsDimmed => IsRemote && _connectionState != RemoteConnectionState.Connected;

    public bool IsFocused
    {
        get => _isFocused;
        set => SetProperty(ref _isFocused, value);
    }

    public bool IsMaximized
    {
        get => _isMaximized;
        set => SetProperty(ref _isMaximized, value);
    }

    /// <summary>
    /// Starts the persistent connect + exponential-backoff reconnect loop for a remote pane.
    /// </summary>
    public void StartRemoteSession()
    {
        if (!IsRemote || RemoteClient is null || _remoteDevice is null || _reconnectCts is not null || _disposed)
        {
            return;
        }

        _reconnectCts = new CancellationTokenSource();
        CancellationToken ct = _reconnectCts.Token;
        _reconnectTask = Task.Run(() => RunReconnectLoopAsync(ct), CancellationToken.None);
    }

    public async Task NotifyProcessSubscribeAsync(ProcessSubscriptionMode mode, int? pid = null, CancellationToken ct = default)
    {
        if (!IsRemote || RemoteClient is null) return;
        _remoteProcessAdapter?.ClearCache();
        if (RemoteClient.State == RemoteConnectionState.Connected)
        {
            try { await RemoteClient.SubscribeProcessesAsync(mode, pid, ct).ConfigureAwait(false); } catch { /* ignore */ }
        }
    }

    public async Task NotifyProcessUnsubscribeAsync(CancellationToken ct = default)
    {
        if (!IsRemote || RemoteClient is null) return;
        _remoteProcessAdapter?.ClearCache();
        if (RemoteClient.State == RemoteConnectionState.Connected)
        {
            try { await RemoteClient.UnsubscribeProcessesAsync(ct).ConfigureAwait(false); } catch { /* ignore */ }
        }
    }

    public async Task NotifyCadenceChangedAsync(int intervalMs, CancellationToken ct = default)
    {
        Dashboard.SyncCadenceFromWorkspace(intervalMs);
        if (IsRemote && RemoteClient is not null && RemoteClient.State == RemoteConnectionState.Connected)
        {
            try { await RemoteClient.SetCadenceAsync(intervalMs, ct).ConfigureAwait(false); } catch { /* ignore */ }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_reconnectCts is not null)
        {
            try { await _reconnectCts.CancelAsync().ConfigureAwait(false); } catch { /* ignore */ }
            _reconnectCts.Dispose();
            _reconnectCts = null;
        }

        if (RemoteClient is not null)
        {
            RemoteClient.StateChanged -= OnClientStateChanged;
            RemoteClient.ManifestReceived -= OnClientManifestReceived;
            RemoteClient.TelemetryReceived -= OnClientTelemetryReceived;
            RemoteClient.LatencyUpdated -= OnClientLatencyUpdated;
            await RemoteClient.DisposeAsync().ConfigureAwait(false);
        }

        _remoteProcessAdapter?.Dispose();

        if (_reconnectTask is not null)
        {
            try { await _reconnectTask.ConfigureAwait(false); } catch { /* ignore */ }
        }

        if (OwnsDashboard)
        {
            Dashboard.Dispose();
        }
    }

    private async Task RunReconnectLoopAsync(CancellationToken ct)
    {
        if (_remoteDevice is null || RemoteClient is null || _credentialStore is null || _intervalProvider is null)
        {
            return;
        }

        int attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            if (RemoteClient.State == RemoteConnectionState.Connected)
            {
                try { await Task.Delay(500, ct).ConfigureAwait(false); } catch { break; }
                attempt = 0;
                continue;
            }

            string? token = _credentialStore.GetToken(_remoteDevice.DeviceId);
            if (string.IsNullOrEmpty(token))
            {
                _dispatchToUi(() => ConnectionState = RemoteConnectionState.AuthFailed);
                return;
            }

            try
            {
                if (attempt > 0)
                {
                    _dispatchToUi(() => ConnectionState = RemoteConnectionState.Reconnecting);
                }

                await RemoteClient.ConnectAsync(_remoteDevice, token, _intervalProvider(), ct).ConfigureAwait(false);
                attempt = 0;
            }
            catch (CertificatePinMismatchException)
            {
                _dispatchToUi(() => ConnectionState = RemoteConnectionState.CertificateMismatch);
                return;
            }
            catch (RemoteAuthenticationException)
            {
                _dispatchToUi(() => ConnectionState = RemoteConnectionState.AuthFailed);
                return;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                _dispatchToUi(() => ConnectionState = RemoteConnectionState.Reconnecting);
                int delayMs = RemoteEndpointHelpers.ComputeReconnectBackoffMs(attempt++);
                try { await Task.Delay(delayMs, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private void OnClientStateChanged(object? sender, RemoteConnectionState next) =>
        _dispatchToUi(() => ConnectionState = next);

    private void OnClientManifestReceived(object? sender, ServerManifestMessage manifest) =>
        _dispatchToUi(() =>
        {
            if (!string.IsNullOrWhiteSpace(manifest.Hostname))
            {
                DisplayName = manifest.Hostname;
            }
            if (!string.IsNullOrWhiteSpace(manifest.OsKind))
            {
                OsTag = manifest.OsKind.ToUpperInvariant();
            }
            if (!string.IsNullOrWhiteSpace(manifest.AgentVersion))
            {
                AgentVersion = manifest.AgentVersion;
            }
        });

    private void OnClientTelemetryReceived(object? sender, SystemTelemetrySnapshot snapshot) =>
        _dispatchToUi(() => Dashboard.ApplyExternalSnapshot(snapshot));

    private void OnClientLatencyUpdated(object? sender, int? rttMs) =>
        _dispatchToUi(() => LatencyMs = rttMs);

    private void UpdateStatusBadgeText()
    {
        if (!IsRemote)
        {
            StatusBadgeText = "LOCAL";
            return;
        }

        StatusBadgeText = _connectionState switch
        {
            RemoteConnectionState.Connected => _latencyMs.HasValue ? $"{_latencyMs.Value} ms" : "ONLINE",
            RemoteConnectionState.Connecting => "CONNECTING",
            RemoteConnectionState.Reconnecting => "RECONNECTING",
            RemoteConnectionState.AuthFailed => "AUTH FAILED",
            RemoteConnectionState.CertificateMismatch => "CERT MISMATCH",
            _ => "OFFLINE"
        };
    }
}

/// <summary>
/// No-op credential store used when <see cref="MainWindow(DashboardViewModel)"/> runs in isolated single-device test mode.
/// </summary>
public sealed class InMemoryCredentialStore : ICredentialStore
{
    private readonly Dictionary<string, string> _tokens = new(StringComparer.Ordinal);

    public string? GetToken(string deviceId) => _tokens.TryGetValue(deviceId, out string? t) ? t : null;
    public void SaveToken(string deviceId, string token) => _tokens[deviceId] = token;
    public void DeleteToken(string deviceId) => _tokens.Remove(deviceId);
}

/// <summary>
/// No-op discovery service for isolated single-device tests without LAN multicast sockets.
/// </summary>
public sealed class NullDeviceDiscoveryService : IDeviceDiscoveryService
{
    public IReadOnlyList<DiscoveredAgent> DiscoveredAgents => Array.Empty<DiscoveredAgent>();
    public event EventHandler? DiscoveredAgentsChanged { add { } remove { } }
    public void Start() { }
    public void Stop() { }
    public void Dispose() { }
}

/// <summary>
/// Root multi-pane workspace ViewModel coordinating binary split-tree state, local & remote device panes,
/// Ctrl+N Device Selector & inline TOFU pairing, focused-pane Ctrl+P process inspection, and persistence.
/// </summary>
public sealed class WorkspaceViewModel : ObservableObject, IDisposable
{
    private readonly ISettingsStore _settingsStore;
    private readonly ICredentialStore _credentialStore;
    private readonly IDeviceDiscoveryService _discoveryService;
    private readonly IRemoteAgentClientFactory _clientFactory;
    private readonly IRemoteAgentDeployerService _deployerService;
    private readonly INotificationService _notificationService;
    private readonly IStartupRegistrationService _startupService;
    private readonly ITrayIconService _trayIconService;
    private readonly IAppUpdateService _updateService;
    private readonly IAppLifecycleService _lifecycleService;
    private readonly ISensorServiceManager _sensorServiceManager;
    private readonly NotificationEvaluator _notificationEvaluator = new();
    private readonly string _appVersion;
    private readonly string _settingsFilePath;
    private readonly bool _ownsLocalDashboard;
    private readonly Action<Action> _dispatchToUi;
    private readonly Dictionary<string, DevicePaneViewModel> _panesByDeviceId = new(StringComparer.Ordinal);

    private WorkspaceState _workspaceState;
    private ShortcutMap _shortcutMap;
    private double _windowWidth = 1240.0;
    private double _workspaceSurfaceWidth = 1240.0;
    private double _workspaceSurfaceHeight = 720.0;
    private bool _isWindowMiniStrip;
    private bool _isDeviceSelectorOpen;
    private bool _isPickerOpen;
    private bool _isDetailOpen;
    private bool _isCommandPaletteOpen;
    private bool _isSettingsOpen;
    private bool _isExplicitQuitRequested;
    private DevicePaneViewModel? _activeProcessPane;
    private CancellationTokenSource? _activeDeployCts;
    private bool _deferredServicesStarted;
    private bool _disposed;

    public WorkspaceViewModel(
        DashboardViewModel localDashboard,
        IProcessTelemetryProvider localProcessProvider,
        ISettingsStore settingsStore,
        ICredentialStore credentialStore,
        IDeviceDiscoveryService discoveryService,
        IRemoteAgentClientFactory clientFactory,
        bool ownsLocalDashboard = false,
        bool startDiscovery = true,
        bool restoreSavedLayout = true,
        Action<Action>? dispatchToUi = null,
        IRemoteAgentDeployerService? deployerService = null,
        string? appVersion = null,
        INotificationService? notificationService = null,
        IStartupRegistrationService? startupService = null,
        ITrayIconService? trayIconService = null,
        IAppUpdateService? updateService = null,
        IAppLifecycleService? lifecycleService = null,
        string? settingsFilePath = null,
        bool checkUpdatesOnStart = false,
        bool applyThemeOnConstruct = true,
        bool deferRemoteConnect = false,
        ISensorServiceManager? sensorServiceManager = null)
    {
        LocalDashboard = localDashboard ?? throw new ArgumentNullException(nameof(localDashboard));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        _discoveryService = discoveryService ?? throw new ArgumentNullException(nameof(discoveryService));
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        _deployerService = deployerService ?? new SshRemoteAgentDeployerService();
        _notificationService = notificationService ?? new NullNotificationService();
        _startupService = startupService ?? new NullStartupRegistrationService();
        _trayIconService = trayIconService ?? new NullTrayIconService();
        _updateService = updateService ?? new NullAppUpdateService();
        _lifecycleService = lifecycleService ?? new NullAppLifecycleService();
        _sensorServiceManager = sensorServiceManager ?? new NullSensorServiceManager();
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? RemoteAgentDeployer.DefaultAppVersion : appVersion.Trim();
        _settingsFilePath = !string.IsNullOrWhiteSpace(settingsFilePath)
            ? settingsFilePath
            : (settingsStore as IFileBackedSettingsStore)?.FilePath ?? string.Empty;
        _ownsLocalDashboard = ownsLocalDashboard;
        _dispatchToUi = dispatchToUi ?? DefaultDispatchToUi;

        Settings = localDashboard.Settings;
        Settings.SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(Settings.SavedRemoteDevices);
        _shortcutMap = new ShortcutMap(Settings.CustomShortcuts);

        DeviceSelector = new DeviceSelectorViewModel();
        ProcessPicker = localDashboard.ProcessPicker;
        ProcessDetail = localDashboard.ProcessDetail;
        CommandPalette = new CommandPaletteViewModel();
        SettingsModal = new SettingsViewModel(
            Settings,
            _shortcutMap,
            _appVersion,
            _settingsFilePath,
            _startupService,
            _notificationService,
            _updateService,
            _lifecycleService,
            BuildDiagnosticsSummary,
            ApplyPreferencesAndSave,
            SetSamplingInterval,
            alwaysOnTop => { if (AlwaysOnTop != alwaysOnTop) ToggleAlwaysOnTop(); },
            minimizeToTray => _trayIconService.SetVisible(minimizeToTray),
            map =>
            {
                _shortcutMap = map;
                CommandPalette.UpdateContext(_shortcutMap, Settings.RecentCommandIds);
                RaiseShortcutLabelsChanged();
            },
            ResetAllSettingsToDefaults,
            _sensorServiceManager);

        _sensorServiceManager.StatusChanged += (_, _) => _dispatchToUi(() => OnPropertyChanged(nameof(ShowEnableSensorsMenuItem)));

        var localPane = new DevicePaneViewModel(
            PaneWorkspaceEngine.LocalDeviceId,
            Environment.MachineName,
            WorkspaceRuntimeHooks.LocalOsTag,
            localDashboard,
            localProcessProvider,
            ownsDashboard: false,
            _dispatchToUi);
        _panesByDeviceId[PaneWorkspaceEngine.LocalDeviceId] = localPane;

        _workspaceState = restoreSavedLayout && Settings.RestoreWorkspaceLayout && Settings.WorkspaceLayout is not null
            ? PaneWorkspaceEngine.Normalize(Settings.WorkspaceLayout)
            : WorkspaceState.CreateDefaultLocal();

        // Ensure every restored remote leaf still exists in SavedRemoteDevices; prune orphaned IDs cleanly
        PruneUnknownSavedPanes();

        LocalDashboard.PropertyChanged += OnLocalDashboardPropertyChanged;
        LocalDashboard.SnapshotApplied += OnLocalSnapshotApplied;
        _discoveryService.DiscoveredAgentsChanged += OnDiscoveredAgentsChanged;

        _trayIconService.ShowWindowRequested += OnTrayShowWindowRequested;
        _trayIconService.CommandPaletteRequested += OnTrayCommandPaletteRequested;
        _trayIconService.SettingsRequested += OnTraySettingsRequested;
        _trayIconService.ToggleAlwaysOnTopRequested += OnTrayToggleAlwaysOnTopRequested;
        _trayIconService.RestartRequested += OnTrayRestartRequested;
        _trayIconService.QuitRequested += OnTrayQuitRequested;
        if (Settings.MinimizeToTray)
        {
            _trayIconService.SetVisible(true);
        }
        _trayIconService.UpdateAlwaysOnTopState(Settings.AlwaysOnTop);

        SetSamplingIntervalCommand = new RelayCommand(param =>
        {
            if (param is int ms) SetSamplingInterval(ms);
            else if (param is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) SetSamplingInterval(parsed);
        });
        ToggleAlwaysOnTopCommand = new RelayCommand(ToggleAlwaysOnTop);
        OpenProcessPickerCommand = new AsyncRelayCommand(() => OpenProcessPickerAsync());
        OpenDeviceSelectorCommand = new RelayCommand(OpenDeviceSelector);
        OpenCommandPaletteCommand = new RelayCommand(OpenCommandPalette);
        OpenSettingsCommand = new RelayCommand(param =>
        {
            if (param is SettingsTabId tab) OpenSettings(tab);
            else if (param is string s && Enum.TryParse(s, ignoreCase: true, out SettingsTabId parsed)) OpenSettings(parsed);
            else OpenSettings(SettingsTabId.General);
        });
        CheckForUpdatesCommand = new AsyncRelayCommand(() => ExecuteCommandAsync(CommandIds.CheckForUpdates));
        RestartAppCommand = new RelayCommand(() => _ = ExecuteCommandAsync(CommandIds.RestartApp));
        QuitAppCommand = new RelayCommand(() => _ = ExecuteCommandAsync(CommandIds.QuitApp));

        EnsureRemotePanesMaterialized(startSessions: !deferRemoteConnect);
        SyncPaneFocusFlags();
        if (applyThemeOnConstruct)
        {
            WorkspaceRuntimeHooks.ApplyTheme(Settings.ThemeId, Settings.AccentId);
        }
        UpdateWindowViewportSize(Settings.WindowWidth, Math.Max(1.0, Settings.WindowHeight - 34.0));
        if (!deferRemoteConnect)
        {
            RefreshDeviceSelectorInventory();
        }

        if (startDiscovery)
        {
            _discoveryService.Start();
        }

        if (checkUpdatesOnStart && Settings.AutoCheckUpdates)
        {
            _ = CheckForUpdatesAndNotifyAsync();
        }
    }

    /// <summary>
    /// Starts background telemetry polling, remote pane connections, LAN discovery, and delayed
    /// release update checks after the main window has rendered its first frame.
    /// </summary>
    public void StartDeferredServices(
        bool startLocalPolling = true,
        bool startDiscovery = true,
        bool checkUpdates = false,
        int updateCheckDelayMs = 2500)
    {
        if (_disposed || _deferredServicesStarted)
        {
            return;
        }

        _deferredServicesStarted = true;

        // Kick off local hardware telemetry polling without blocking UI construction
        if (startLocalPolling && !LocalDashboard.IsPollingPaused)
        {
            LocalDashboard.StartPolling();
        }

        // Populate Device Selector inventory once the window is already painted
        RefreshDeviceSelectorInventory();

        // Start any restored remote pane reconnect loops
        foreach (DevicePaneViewModel pane in _panesByDeviceId.Values)
        {
            if (pane.IsRemote)
            {
                pane.StartRemoteSession();
            }
        }

        // Start mDNS / ~/.ssh/config discovery on a background thread so file/socket setup never blocks UI
        if (startDiscovery)
        {
            _ = Task.Run(() =>
            {
                if (!_disposed)
                {
                    _discoveryService.Start();
                }
            });
        }

        // Delay GitHub Release update check slightly so HttpClient/DNS/TLS does not compete during launch
        if (checkUpdates && Settings.AutoCheckUpdates)
        {
            _ = Task.Run(async () =>
            {
                if (updateCheckDelayMs > 0)
                {
                    await Task.Delay(updateCheckDelayMs).ConfigureAwait(false);
                }

                if (!_disposed)
                {
                    await CheckForUpdatesAndNotifyAsync().ConfigureAwait(false);
                }
            });
        }
    }

    public DashboardViewModel LocalDashboard { get; }
    public AppSettings Settings { get; }
    public DeviceSelectorViewModel DeviceSelector { get; }
    public ProcessPickerViewModel ProcessPicker { get; }
    public ProcessDetailViewModel ProcessDetail { get; }
    public CommandPaletteViewModel CommandPalette { get; }
    public SettingsViewModel SettingsModal { get; }
    public ShortcutMap ShortcutMap => _shortcutMap;

    public ICommand SetSamplingIntervalCommand { get; }
    public ICommand ToggleAlwaysOnTopCommand { get; }
    public ICommand OpenProcessPickerCommand { get; }
    public ICommand OpenDeviceSelectorCommand { get; }
    public ICommand OpenCommandPaletteCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand CheckForUpdatesCommand { get; }
    public ICommand RestartAppCommand { get; }
    public ICommand QuitAppCommand { get; }

    public event EventHandler? WorkspaceLayoutChanged;
    public event EventHandler? ShowWindowRequested;
    public event EventHandler? ResetWindowBoundsRequested;
    public event EventHandler<ResolvedThemePalette>? ThemeApplied;

    public double UiScaleFactor => ThemeCatalog.GetScaleFactor(Settings.UiScale);
    public bool IsExplicitQuitRequested => _isExplicitQuitRequested;

    /// <summary>
    /// True only on Windows when the local sensor service is supported and hardware sensors are currently unavailable.
    /// Drives the subtle conditional "Enable Hardware Sensors…" entry in the TESSEL dropdown menu.
    /// </summary>
    public bool ShowEnableSensorsMenuItem =>
        _sensorServiceManager.IsSupported &&
        !LocalDashboard.HasHardwareSensors &&
        !LocalDashboard.IsElevated;

    public async Task EnableHardwareSensorsAsync(CancellationToken ct = default)
    {
        await SettingsModal.InstallOrStartSensorServiceAsync(ct);
        OnPropertyChanged(nameof(ShowEnableSensorsMenuItem));
        if (!_disposed && !LocalDashboard.IsPollingPaused)
        {
            await LocalDashboard.SampleOnceAsync(ct);
            OnPropertyChanged(nameof(ShowEnableSensorsMenuItem));
        }
    }

    public void RestartElevated() => _sensorServiceManager.RestartElevated();

    // Live formatted shortcut badges for the TESSEL dropdown menu
    public string CommandPaletteShortcutText => _shortcutMap.GetChord(CommandIds.OpenCommandPalette).FormatForWindows();
    public string SettingsShortcutText => _shortcutMap.GetChord(CommandIds.OpenSettings).FormatForWindows();
    public string DevicesShortcutText => _shortcutMap.GetChord(CommandIds.OpenDeviceSelector).FormatForWindows();
    public string ProcessesShortcutText => _shortcutMap.GetChord(CommandIds.OpenProcessPicker).FormatForWindows();
    public string AlwaysOnTopShortcutText => _shortcutMap.GetChord(CommandIds.ToggleAlwaysOnTop).FormatForWindows();
    public string RestartShortcutText => _shortcutMap.GetChord(CommandIds.RestartApp).FormatForWindows();
    public string QuitShortcutText => _shortcutMap.GetChord(CommandIds.QuitApp).FormatForWindows();

    public WorkspaceState WorkspaceState
    {
        get => _workspaceState;
        private set
        {
            _workspaceState = value;
            SyncPaneFocusFlags();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowPaneHeaders));
            OnPropertyChanged(nameof(IsSingleLocalPane));
            OnPropertyChanged(nameof(FocusedPane));
            WorkspaceLayoutChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool ShowPaneHeaders => _workspaceState.ShowPaneHeaders;
    public bool IsSingleLocalPane => !ShowPaneHeaders;

    /// <summary>
    /// Decoupled window-level MiniStrip flag controlling 32px titlebar collapse independently of narrow split panes.
    /// </summary>
    public bool IsWindowMiniStrip
    {
        get => _isWindowMiniStrip;
        private set => SetProperty(ref _isWindowMiniStrip, value);
    }

    public bool AlwaysOnTop => LocalDashboard.AlwaysOnTop;
    public bool IsFastCadence => LocalDashboard.IsFastCadence;
    public bool IsDefaultCadence => LocalDashboard.IsDefaultCadence;
    public bool IsSlowCadence => LocalDashboard.IsSlowCadence;
    public int SamplingIntervalMs => LocalDashboard.SamplingIntervalMs;

    public bool IsDeviceSelectorOpen
    {
        get => _isDeviceSelectorOpen;
        private set
        {
            if (SetProperty(ref _isDeviceSelectorOpen, value))
            {
                OnPropertyChanged(nameof(IsAnyModalOpen));
            }
        }
    }

    public bool IsPickerOpen
    {
        get => _isPickerOpen || LocalDashboard.IsPickerOpen;
        private set
        {
            if (SetProperty(ref _isPickerOpen, value))
            {
                OnPropertyChanged(nameof(IsAnyModalOpen));
            }
        }
    }

    public bool IsDetailOpen
    {
        get => _isDetailOpen || LocalDashboard.IsDetailOpen;
        private set
        {
            if (SetProperty(ref _isDetailOpen, value))
            {
                OnPropertyChanged(nameof(IsAnyModalOpen));
            }
        }
    }

    public bool IsCommandPaletteOpen
    {
        get => _isCommandPaletteOpen;
        private set
        {
            if (SetProperty(ref _isCommandPaletteOpen, value))
            {
                OnPropertyChanged(nameof(IsAnyModalOpen));
            }
        }
    }

    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        private set
        {
            if (SetProperty(ref _isSettingsOpen, value))
            {
                OnPropertyChanged(nameof(IsAnyModalOpen));
            }
        }
    }

    public bool IsAnyModalOpen => _isDeviceSelectorOpen || IsPickerOpen || IsDetailOpen || _isCommandPaletteOpen || _isSettingsOpen;

    public DevicePaneViewModel FocusedPane
    {
        get
        {
            var leaf = PaneWorkspaceEngine.CollectLeaves(_workspaceState.Root)
                .FirstOrDefault(l => l.PaneId == _workspaceState.FocusedPaneId);
            if (leaf?.DeviceId is string devId && _panesByDeviceId.TryGetValue(devId, out var pane))
            {
                return pane;
            }
            return _panesByDeviceId[PaneWorkspaceEngine.LocalDeviceId];
        }
    }

    public DevicePaneViewModel? GetPaneForDevice(string deviceId) =>
        _panesByDeviceId.TryGetValue(deviceId, out var pane) ? pane : null;

    public WorkspaceLayoutPlan ComputeCurrentLayout() =>
        PaneWorkspaceEngine.ComputeLayout(_workspaceState, _workspaceSurfaceWidth, _workspaceSurfaceHeight);

    public void UpdateWindowViewportSize(double windowWidth, double workspaceSurfaceHeight)
    {
        _windowWidth = double.IsFinite(windowWidth) && windowWidth > 0 ? windowWidth : 1240.0;
        _workspaceSurfaceWidth = _windowWidth;
        _workspaceSurfaceHeight = double.IsFinite(workspaceSurfaceHeight) && workspaceSurfaceHeight > 0 ? workspaceSurfaceHeight : 720.0;
        IsWindowMiniStrip = LayoutModeResolver.Resolve(_windowWidth) == DashboardLayoutMode.MiniStrip;

        if (IsSingleLocalPane)
        {
            LocalDashboard.UpdateViewportSize(_workspaceSurfaceWidth, _workspaceSurfaceHeight);
        }
        else
        {
            UpdateAllPaneViewports();
        }
    }

    public void SetSamplingInterval(int ms)
    {
        LocalDashboard.SetSamplingInterval(ms);
        int normalized = LocalDashboard.SamplingIntervalMs;
        foreach (DevicePaneViewModel pane in _panesByDeviceId.Values)
        {
            if (pane.IsRemote)
            {
                _ = pane.NotifyCadenceChangedAsync(normalized);
            }
        }
    }

    public void ToggleAlwaysOnTop()
    {
        LocalDashboard.ToggleAlwaysOnTop();
        _trayIconService.UpdateAlwaysOnTopState(LocalDashboard.AlwaysOnTop);
        SettingsModal.SyncFromSettings(_shortcutMap);
    }

    public void SaveWindowBounds(double left, double top, double width, double height)
    {
        Settings.WorkspaceLayout = _workspaceState.DeepClone();
        LocalDashboard.SaveWindowBounds(left, top, width, height);
    }

    // ---- Modal Routing (Ctrl+Shift+P, Ctrl+,, Ctrl+N, Ctrl+P, Enter, Esc, Ctrl+W) ----

    public void OpenCommandPalette()
    {
        if (_disposed) return;
        CloseAllModalsInternal();
        CommandPalette.ResetForOpen(_shortcutMap, Settings.RecentCommandIds);
        IsCommandPaletteOpen = true;
    }

    public void OpenSettings(SettingsTabId tab = SettingsTabId.General)
    {
        if (_disposed) return;
        CloseAllModalsInternal();
        SettingsModal.SyncFromSettings(_shortcutMap);
        SettingsModal.SelectTab(tab);
        IsSettingsOpen = true;
    }

    public void OpenDeviceSelector()
    {
        if (_disposed) return;
        CloseAllModalsInternal();
        RefreshDeviceSelectorInventory();
        DeviceSelector.ResetForOpen();
        IsDeviceSelectorOpen = true;
        _ = TriggerDiscoveryRefreshAsync(fullSubnetScan: false);
    }

    /// <summary>
    /// Runs an explicit user-triggered `/24` local subnet sweep to locate SSH hosts or Tessel agents
    /// not yet present in `~/.ssh/config`, mDNS, or the local ARP cache.
    /// </summary>
    public Task ScanLanAsync(CancellationToken ct = default) =>
        TriggerDiscoveryRefreshAsync(fullSubnetScan: true, ct);

    private async Task TriggerDiscoveryRefreshAsync(bool fullSubnetScan, CancellationToken ct = default)
    {
        if (_disposed) return;
        try
        {
            await _discoveryService.RefreshDiscoveryAsync(fullSubnetScan, ct).ConfigureAwait(false);
        }
        catch
        {
            // Non-fatal: discovery degrades cleanly when offline or blocked
        }
        finally
        {
            if (!_disposed)
            {
                _dispatchToUi(RefreshDeviceSelectorInventory);
            }
        }
    }

    public async Task OpenProcessPickerAsync(CancellationToken ct = default)
    {
        if (_disposed) return;
        IsDeviceSelectorOpen = false;
        IsCommandPaletteOpen = false;
        IsSettingsOpen = false;

        DevicePaneViewModel target = FocusedPane;
        if (_activeProcessPane is not null && _activeProcessPane != target && _activeProcessPane.IsRemote)
        {
            await _activeProcessPane.NotifyProcessUnsubscribeAsync(ct);
        }

        _activeProcessPane = target;
        string? badgeName = (ShowPaneHeaders || target.IsRemote) ? target.DisplayName : null;
        ProcessPicker.SetProcessSource(target.ProcessProvider, badgeName);
        ProcessDetail.SetProcessSource(target.ProcessProvider, badgeName);

        IsDetailOpen = false;
        IsPickerOpen = true;

        if (target.IsRemote)
        {
            await target.NotifyProcessSubscribeAsync(ProcessSubscriptionMode.All, null, ct);
        }

        await LocalDashboard.OpenProcessPickerAsync(ct);
    }

    public async Task OpenProcessDetailAsync(int pid, CancellationToken ct = default)
    {
        if (_disposed) return;
        DevicePaneViewModel target = _activeProcessPane ?? FocusedPane;
        IsPickerOpen = false;
        IsDetailOpen = true;

        if (target.IsRemote)
        {
            await target.NotifyProcessSubscribeAsync(ProcessSubscriptionMode.Single, pid, ct);
        }

        await LocalDashboard.OpenProcessDetailAsync(pid, ct);
    }

    public void CloseActiveModal()
    {
        if (IsCommandPaletteOpen)
        {
            IsCommandPaletteOpen = false;
            return;
        }

        if (IsSettingsOpen)
        {
            if (SettingsModal.IsRecordingShortcut)
            {
                SettingsModal.CancelRecording();
                return;
            }
            IsSettingsOpen = false;
            return;
        }

        if (IsDeviceSelectorOpen)
        {
            if (DeviceSelector.IsPairingMode)
            {
                DeviceSelector.CancelPairingStep();
                return;
            }
            if (DeviceSelector.IsDeployMode)
            {
                CancelSshDeploy();
                return;
            }
            IsDeviceSelectorOpen = false;
            return;
        }

        CloseProcessModalsOnly();
    }

    /// <summary>
    /// Executes any canonical command ID from the Command Palette, shortcut dispatcher, or TESSEL menu,
    /// recording palette-visible commands in MRU history.
    /// </summary>
    public async Task ExecuteCommandAsync(string commandId, bool recordMru = false)
    {
        if (_disposed || string.IsNullOrWhiteSpace(commandId)) return;

        if (recordMru && CommandPaletteEngine.TryGetCommand(commandId, out CommandDefinition? cmdDef) && cmdDef is { ShowInPalette: true })
        {
            Settings.RecentCommandIds = CommandPaletteEngine.RecordRecent(Settings.RecentCommandIds, commandId);
            _settingsStore.Save(Settings);
        }

        switch (commandId)
        {
            case CommandIds.OpenCommandPalette:
                OpenCommandPalette();
                break;
            case CommandIds.OpenSettings:
            case CommandIds.SettingsGeneral:
                OpenSettings(SettingsTabId.General);
                break;
            case CommandIds.SettingsAppearance:
                OpenSettings(SettingsTabId.Appearance);
                break;
            case CommandIds.SettingsTelemetry:
                OpenSettings(SettingsTabId.Telemetry);
                break;
            case CommandIds.SettingsNotifications:
                OpenSettings(SettingsTabId.Notifications);
                break;
            case CommandIds.SettingsShortcuts:
                OpenSettings(SettingsTabId.Shortcuts);
                break;
            case CommandIds.SettingsUpdatesAbout:
                OpenSettings(SettingsTabId.UpdatesAbout);
                break;
            case CommandIds.ToggleAlwaysOnTop:
                ToggleAlwaysOnTop();
                break;
            case CommandIds.CheckForUpdates:
                OpenSettings(SettingsTabId.UpdatesAbout);
                await CheckForUpdatesAndNotifyAsync();
                break;
            case CommandIds.RestartApp:
                _isExplicitQuitRequested = true;
                _settingsStore.Save(Settings);
                _lifecycleService.RestartApplication();
                break;
            case CommandIds.QuitApp:
                _isExplicitQuitRequested = true;
                _settingsStore.Save(Settings);
                _lifecycleService.QuitApplication();
                break;
            case CommandIds.OpenDeviceSelector:
                OpenDeviceSelector();
                break;
            case CommandIds.OpenProcessPicker:
                await OpenProcessPickerAsync();
                break;
            case CommandIds.RefreshSensors:
                await LocalDashboard.SampleOnceAsync();
                break;
            case CommandIds.CopySnapshot:
                _lifecycleService.CopyTextToClipboard(BuildTelemetrySnapshotText());
                break;
            case CommandIds.OpenSettingsFolder:
                _lifecycleService.OpenFolderInFileManager(_settingsFilePath);
                break;
            case CommandIds.ToggleMaximizePane:
                ToggleMaximizeFocusedPane();
                break;
            case CommandIds.ClosePane:
                if (IsAnyModalOpen) CloseActiveModal();
                else CloseFocusedPane();
                break;
            case CommandIds.ResetWorkspaceSinglePane:
                ResetWorkspaceToSingleLocalPane();
                break;
            case CommandIds.ResetWindowBounds:
                ResetWindowBoundsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case CommandIds.FocusPaneLeft:
                FocusDirection(PaneDirection.Left);
                break;
            case CommandIds.FocusPaneRight:
                FocusDirection(PaneDirection.Right);
                break;
            case CommandIds.FocusPaneUp:
                FocusDirection(PaneDirection.Up);
                break;
            case CommandIds.FocusPaneDown:
                FocusDirection(PaneDirection.Down);
                break;
            case CommandIds.MovePaneLeft:
                MoveFocusedPane(PaneDirection.Left);
                break;
            case CommandIds.MovePaneRight:
                MoveFocusedPane(PaneDirection.Right);
                break;
            case CommandIds.MovePaneUp:
                MoveFocusedPane(PaneDirection.Up);
                break;
            case CommandIds.MovePaneDown:
                MoveFocusedPane(PaneDirection.Down);
                break;
            case CommandIds.ResizePaneGrow:
                ResizeFocusedPane(PaneWorkspaceEngine.DefaultResizeStep);
                break;
            case CommandIds.ResizePaneShrink:
                ResizeFocusedPane(-PaneWorkspaceEngine.DefaultResizeStep);
                break;
            case CommandIds.CadenceFast:
                SetSamplingInterval(AppSettings.FastIntervalMs);
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.CadenceDefault:
                SetSamplingInterval(AppSettings.DefaultIntervalMs);
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.CadenceSlow:
                SetSamplingInterval(AppSettings.SlowIntervalMs);
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.ToggleCoreDisplayMode:
                Settings.CoreDisplayMode = LocalDashboard.CoreDisplayMode == CoreDisplayMode.Physical
                    ? CoreDisplayMode.Logical
                    : CoreDisplayMode.Physical;
                ApplyPreferencesAndSave();
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.ToggleTemperatureUnit:
                Settings.TemperatureUnit = Settings.TemperatureUnit == TemperatureUnit.Celsius
                    ? TemperatureUnit.Fahrenheit
                    : TemperatureUnit.Celsius;
                ApplyPreferencesAndSave();
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.ClearHistory:
                foreach (DevicePaneViewModel pane in _panesByDeviceId.Values)
                {
                    pane.Dashboard.ClearHistory();
                }
                break;
            case CommandIds.TogglePausePolling:
                foreach (DevicePaneViewModel pane in _panesByDeviceId.Values)
                {
                    pane.Dashboard.TogglePausePolling();
                }
                break;
            case CommandIds.ThemeObsidianDark:
                Settings.ThemeId = ThemePresetId.ObsidianDark;
                ApplyPreferencesAndSave();
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.ThemeMidnightSlate:
                Settings.ThemeId = ThemePresetId.MidnightSlate;
                ApplyPreferencesAndSave();
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.ThemeDaylightLight:
                Settings.ThemeId = ThemePresetId.DaylightLight;
                ApplyPreferencesAndSave();
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
            case CommandIds.ThemeHighContrast:
                Settings.ThemeId = ThemePresetId.HighContrast;
                ApplyPreferencesAndSave();
                SettingsModal.SyncFromSettings(_shortcutMap);
                break;
        }
    }

    public void ResetWorkspaceToSingleLocalPane()
    {
        foreach (var kv in _panesByDeviceId.ToArray())
        {
            if (kv.Value.IsRemote)
            {
                _panesByDeviceId.Remove(kv.Key);
                _ = kv.Value.DisposeAsync();
            }
        }

        WorkspaceState = WorkspaceState.CreateDefaultLocal();
        UpdateWindowViewportSize(_windowWidth, _workspaceSurfaceHeight);
        PersistWorkspaceLayout();
        RefreshDeviceSelectorInventory();
    }

    public async Task CheckForUpdatesAndNotifyAsync(CancellationToken ct = default)
    {
        ReleaseUpdateInfo? info = await SettingsModal.CheckForUpdatesAsync(ct);
        if (info is not null)
        {
            AppNotification? notif = _notificationEvaluator.EvaluateAppUpdate(Settings, info, DateTimeOffset.UtcNow);
            if (notif is not null)
            {
                _notificationService.Send(notif);
            }
        }
    }

    public void RequestExplicitQuit()
    {
        _isExplicitQuitRequested = true;
    }

    // ---- Pane Operations (Alt+Arrows, Alt+Shift+Arrows, Alt+=/-, Ctrl+E, Ctrl+W) ----

    public void FocusPane(string paneId)
    {
        WorkspaceState = PaneWorkspaceEngine.FocusPane(_workspaceState, paneId);
        PersistWorkspaceLayout();
    }

    public void FocusDirection(PaneDirection direction)
    {
        WorkspaceState = PaneWorkspaceEngine.FocusDirection(_workspaceState, direction, _workspaceSurfaceWidth, _workspaceSurfaceHeight);
        UpdateAllPaneViewports();
        PersistWorkspaceLayout();
    }

    public void MoveFocusedPane(PaneDirection direction)
    {
        WorkspaceState = PaneWorkspaceEngine.MoveStructural(_workspaceState, direction, _workspaceSurfaceWidth, _workspaceSurfaceHeight);
        UpdateAllPaneViewports();
        PersistWorkspaceLayout();
    }

    public void ResizeFocusedPane(double deltaRatio)
    {
        WorkspaceState = PaneWorkspaceEngine.ResizeFocused(_workspaceState, deltaRatio);
        UpdateAllPaneViewports();
        PersistWorkspaceLayout();
    }

    public void SetSplitRatio(string splitId, double newRatio)
    {
        WorkspaceState = PaneWorkspaceEngine.SetSplitRatio(_workspaceState, splitId, newRatio);
        UpdateAllPaneViewports();
        PersistWorkspaceLayout();
    }

    public void ToggleMaximizeFocusedPane()
    {
        WorkspaceState = PaneWorkspaceEngine.ToggleMaximize(_workspaceState);
        UpdateAllPaneViewports();
        PersistWorkspaceLayout();
    }

    public void CloseFocusedPane() => ClosePane(_workspaceState.FocusedPaneId);

    public void ClosePane(string paneId)
    {
        var previousDevices = PaneWorkspaceEngine.CollectLeaves(_workspaceState.Root)
            .Select(l => l.DeviceId!)
            .ToHashSet(StringComparer.Ordinal);

        WorkspaceState next = PaneWorkspaceEngine.ClosePane(_workspaceState, paneId);
        WorkspaceState = next;

        var currentDevices = PaneWorkspaceEngine.CollectLeaves(next.Root)
            .Select(l => l.DeviceId!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (string removedId in previousDevices.Except(currentDevices))
        {
            if (removedId != PaneWorkspaceEngine.LocalDeviceId && _panesByDeviceId.Remove(removedId, out var pane))
            {
                _ = pane.DisposeAsync();
            }
        }

        UpdateAllPaneViewports();
        RefreshDeviceSelectorInventory();
        PersistWorkspaceLayout();
    }

    /// <summary>
    /// Opens an already-paired device (or Local) directly, opens inline SSH deploy for LAN SSH entries,
    /// or starts the inline TLS TOFU probe for unpaired agents.
    /// </summary>
    public async Task ActivateDeviceSelectorItemAsync(DeviceSelectorItemViewModel item, bool invertAxis = false, CancellationToken ct = default)
    {
        if (item.Kind == DeviceSelectorEntryKind.Local)
        {
            OpenOrFocusDevice(PaneWorkspaceEngine.LocalDeviceId, invertAxis);
            IsDeviceSelectorOpen = false;
            return;
        }

        if (item.IsSshInstallEntry)
        {
            DeviceSelector.BeginDeployStep(
                host: item.Host,
                sshPort: item.SshPort,
                agentPort: item.Port,
                isUpdate: false,
                targetDeviceId: null,
                osHint: item.OsTag.Equals("WINDOWS", StringComparison.OrdinalIgnoreCase) ? "windows" : "linux",
                targetVersion: _appVersion,
                sshUsername: item.SshUsername ?? item.DiscoveredLanHost?.SshUsername);
            return;
        }

        if (item.Kind == DeviceSelectorEntryKind.SavedRemote && item.SavedDevice is not null)
        {
            string? token = _credentialStore.GetToken(item.SavedDevice.DeviceId);
            if (!string.IsNullOrEmpty(token))
            {
                OpenOrFocusRemoteDevice(item.SavedDevice, invertAxis);
                IsDeviceSelectorOpen = false;
                return;
            }
        }

        // Unpaired LAN agent or manual host:port -> probe TLS certificate fingerprint for TOFU confirmation
        await ProbeAndBeginPairingAsync(
            item.Host,
            item.Port,
            item.DiscoveredAgent?.DisplayName ?? item.SavedDevice?.DisplayName ?? item.Host,
            item.DiscoveredAgent?.OsKind ?? item.SavedDevice?.OsKind ?? "remote",
            invertAxis,
            ct);
    }

    /// <summary>
    /// Removes a saved remote device from settings, deletes its OS-stored token, and closes its open pane if any.
    /// </summary>
    public void ForgetSavedRemoteDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || deviceId == PaneWorkspaceEngine.LocalDeviceId)
        {
            return;
        }

        // Close any open pane(s) displaying this device first
        PaneNode? openLeaf = PaneWorkspaceEngine.CollectLeaves(_workspaceState.Root)
            .FirstOrDefault(l => l.DeviceId == deviceId);
        if (openLeaf?.PaneId is string paneId)
        {
            ClosePane(paneId);
        }
        else if (_panesByDeviceId.Remove(deviceId, out var detachedPane))
        {
            _ = detachedPane.DisposeAsync();
        }

        _credentialStore.DeleteToken(deviceId);
        Settings.SavedRemoteDevices.RemoveAll(d => string.Equals(d.DeviceId, deviceId, StringComparison.Ordinal));
        Settings.SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(Settings.SavedRemoteDevices);
        _settingsStore.Save(Settings);
        RefreshDeviceSelectorInventory();
    }

    /// <summary>
    /// Opens the Device Selector and re-probes a saved remote device's TLS certificate for inline TOFU re-pairing.
    /// </summary>
    public async Task BeginRepairSavedDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        SavedRemoteDevice? saved = Settings.SavedRemoteDevices.FirstOrDefault(d => d.DeviceId == deviceId);
        if (saved is null) return;

        OpenDeviceSelector();
        await ProbeAndBeginPairingAsync(saved.Host, saved.Port, saved.DisplayName, saved.OsKind ?? "remote", invertAxis: false, ct);
    }

    /// <summary>
    /// Opens the Device Selector directly into the inline SSH Update form for a saved remote device.
    /// </summary>
    public void OpenSshUpdateForDevice(string deviceId)
    {
        SavedRemoteDevice? saved = Settings.SavedRemoteDevices.FirstOrDefault(d => d.DeviceId == deviceId);
        if (saved is null) return;

        OpenDeviceSelector();
        DeviceSelector.BeginDeployStep(
            host: saved.Host,
            sshPort: saved.SshPort ?? 22,
            agentPort: saved.Port,
            isUpdate: true,
            targetDeviceId: saved.DeviceId,
            osHint: saved.OsKind ?? "linux",
            targetVersion: _appVersion,
            sshUsername: saved.SshUsername);
    }

    /// <summary>
    /// Cancels any in-flight SSH deploy subprocess and exits deploy mode cleanly.
    /// </summary>
    public void CancelSshDeploy()
    {
        CancellationTokenSource? cts = _activeDeployCts;
        _activeDeployCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        DeviceSelector.CancelDeployStep();
    }

    /// <summary>
    /// Executes the inline SSH install/update workflow and automatically pairs or reconnects the target device.
    /// </summary>
    public async Task<bool> ConfirmSshDeployAsync(CancellationToken ct = default)
    {
        if (DeviceSelector.IsDeploying)
        {
            return false;
        }

        string host = DeviceSelector.DeployHost.Trim();
        if (string.IsNullOrEmpty(host))
        {
            DeviceSelector.DeployError = "Enter a target hostname or IP address.";
            return false;
        }

        int sshPort = int.TryParse(DeviceSelector.DeploySshPortText, out int sp) && sp is >= 1 and <= 65535 ? sp : 22;
        int agentPort = int.TryParse(DeviceSelector.DeployAgentPortText, out int ap) && ap is >= 1 and <= 65535
            ? ap
            : TesselWireConstants.DefaultPort;

        DeviceSelector.IsDeploying = true;
        DeviceSelector.DeployError = string.Empty;
        DeviceSelector.DeployStatusMessage = $"Connecting to {host} via SSH...";

        var deployCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationToken deployToken = deployCts.Token;
        _activeDeployCts?.Dispose();
        _activeDeployCts = deployCts;

        var progress = new Progress<string>(msg => _dispatchToUi(() =>
        {
            if (ReferenceEquals(_activeDeployCts, deployCts) && !deployToken.IsCancellationRequested)
            {
                DeviceSelector.DeployStatusMessage = msg;
            }
        }));
        var req = new RemoteDeployRequest(
            Host: host,
            Username: DeviceSelector.DeployUsername.Trim(),
            SshPort: sshPort,
            AgentPort: agentPort,
            TargetVersion: DeviceSelector.DeployTargetVersion,
            LocalArchivePath: string.IsNullOrWhiteSpace(DeviceSelector.DeployLocalArchivePath)
                ? null
                : DeviceSelector.DeployLocalArchivePath.Trim());

        RemoteDeployResult result;
        try
        {
            result = await _deployerService.DeployViaSshAsync(req, progress, deployToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            if (ReferenceEquals(_activeDeployCts, deployCts))
            {
                _activeDeployCts = null;
                DeviceSelector.IsDeploying = false;
                deployCts.Dispose();
            }
        }

        if (deployToken.IsCancellationRequested)
        {
            return false;
        }

        if (!result.Success)
        {
            DeviceSelector.DeployError = result.Summary;
            return false;
        }

        DeviceSelector.DeployStatusMessage = result.Summary;

        if (result.Status is ParsedAgentStatus status)
        {
            string canonicalId = $"remote:{status.AgentId}";
            string osKind = status.AgentId.StartsWith("mac-", StringComparison.OrdinalIgnoreCase)
                ? "macos"
                : status.AgentId.StartsWith("win-", StringComparison.OrdinalIgnoreCase)
                    ? "windows"
                    : "linux";

            var saved = new SavedRemoteDevice
            {
                DeviceId = canonicalId,
                DisplayName = status.Hostname,
                Host = host,
                Port = status.Port,
                CertificateFingerprintSha256 = RemoteEndpointHelpers.NormalizeFingerprint(status.FingerprintSha256),
                OsKind = osKind,
                SshUsername = string.IsNullOrWhiteSpace(req.Username) ? null : req.Username,
                SshPort = req.SshPort
            };

            UpsertSavedRemoteDevice(saved);
            _credentialStore.SaveToken(canonicalId, status.Token);
            RestartRemotePaneIfOpen(saved);
            OpenOrFocusRemoteDevice(saved, invertAxis: false);
            IsDeviceSelectorOpen = false;
            return true;
        }

        // If update succeeded without status output, persist SSH metadata and restart existing pane so it reconnects
        if (DeviceSelector.DeployTargetDeviceId is string targetId)
        {
            SavedRemoteDevice? existing = Settings.SavedRemoteDevices.FirstOrDefault(d => d.DeviceId == targetId);
            if (existing is not null)
            {
                existing.SshUsername = string.IsNullOrWhiteSpace(req.Username) ? existing.SshUsername : req.Username;
                existing.SshPort = req.SshPort;
                UpsertSavedRemoteDevice(existing);
                RestartRemotePaneIfOpen(existing);
            }
        }
        return true;
    }

    private async Task ProbeAndBeginPairingAsync(
        string host,
        int port,
        string displayName,
        string osKind,
        bool invertAxis,
        CancellationToken ct)
    {
        DeviceSelector.IsProbingOrPairing = true;
        DeviceSelector.PairingError = string.Empty;
        try
        {
            await using IRemoteAgentClient probeClient = _clientFactory.CreateClient();
            TlsProbeResult probe = await probeClient.ProbeCertificateAsync(host, port, ct);
            DeviceSelector.BeginPairingStep(
                host,
                port,
                displayName,
                osKind,
                probe.CertificateFingerprintSha256,
                invertAxis);
        }
        catch (Exception ex)
        {
            DeviceSelector.IsProbingOrPairing = false;
            DeviceSelector.PairingError = $"Could not reach {host}:{port}: {ex.Message}";
        }
    }

    /// <summary>
    /// Completes inline TOFU pairing: verifies token over pinned TLS 1.3, persists device + OS-encrypted token, and opens pane.
    /// </summary>
    public async Task<bool> ConfirmInlinePairingAsync(CancellationToken ct = default)
    {
        string token = DeviceSelector.PairingTokenInput.Trim();
        if (string.IsNullOrEmpty(token))
        {
            DeviceSelector.PairingError = "Enter the agent's pairing token.";
            return false;
        }

        DeviceSelector.IsProbingOrPairing = true;
        DeviceSelector.PairingError = string.Empty;

        var tempDevice = new SavedRemoteDevice
        {
            DeviceId = $"pending:{DeviceSelector.PairingHost}:{DeviceSelector.PairingPort}",
            DisplayName = DeviceSelector.PairingDisplayName,
            Host = DeviceSelector.PairingHost,
            Port = DeviceSelector.PairingPort,
            CertificateFingerprintSha256 = DeviceSelector.PairingFingerprintSha256,
            OsKind = DeviceSelector.PairingOsKind
        };

        try
        {
            await using IRemoteAgentClient verifyClient = _clientFactory.CreateClient();
            ServerManifestMessage manifest = await verifyClient.ConnectAsync(tempDevice, token, SamplingIntervalMs, ct);
            await verifyClient.DisconnectAsync(ct);

            string canonicalId = $"remote:{manifest.AgentId}";
            SavedRemoteDevice? prior = Settings.SavedRemoteDevices.FirstOrDefault(d => d.DeviceId == canonicalId);
            var saved = new SavedRemoteDevice
            {
                DeviceId = canonicalId,
                DisplayName = string.IsNullOrWhiteSpace(manifest.Hostname) ? DeviceSelector.PairingHost : manifest.Hostname,
                Host = DeviceSelector.PairingHost,
                Port = DeviceSelector.PairingPort,
                CertificateFingerprintSha256 = RemoteEndpointHelpers.NormalizeFingerprint(DeviceSelector.PairingFingerprintSha256),
                OsKind = manifest.OsKind,
                SshUsername = prior?.SshUsername,
                SshPort = prior?.SshPort
            };

            UpsertSavedRemoteDevice(saved);
            _credentialStore.SaveToken(canonicalId, token);
            RestartRemotePaneIfOpen(saved);

            OpenOrFocusRemoteDevice(saved, DeviceSelector.PendingInvertAxis);
            DeviceSelector.IsProbingOrPairing = false;
            IsDeviceSelectorOpen = false;
            return true;
        }
        catch (RemoteAuthenticationException)
        {
            DeviceSelector.IsProbingOrPairing = false;
            DeviceSelector.PairingError = "Authentication failed — check the pairing token.";
            return false;
        }
        catch (CertificatePinMismatchException ex)
        {
            DeviceSelector.IsProbingOrPairing = false;
            DeviceSelector.PairingError = ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            DeviceSelector.IsProbingOrPairing = false;
            DeviceSelector.PairingError = $"Pairing failed: {ex.Message}";
            return false;
        }
    }

    public void OpenOrFocusDevice(string deviceId, bool invertAxis = false)
    {
        if (deviceId != PaneWorkspaceEngine.LocalDeviceId && !_panesByDeviceId.ContainsKey(deviceId))
        {
            SavedRemoteDevice? saved = Settings.SavedRemoteDevices.FirstOrDefault(d => d.DeviceId == deviceId);
            if (saved is null) return;
            CreateAndStartRemotePane(saved);
        }

        WorkspaceState = PaneWorkspaceEngine.OpenOrFocusDevice(
            _workspaceState,
            deviceId,
            _workspaceSurfaceWidth,
            _workspaceSurfaceHeight,
            invertAxis);
        UpdateAllPaneViewports();
        RefreshDeviceSelectorInventory();
        PersistWorkspaceLayout();
    }

    public void OpenOrFocusRemoteDevice(SavedRemoteDevice device, bool invertAxis = false)
    {
        UpsertSavedRemoteDevice(device);
        if (!_panesByDeviceId.ContainsKey(device.DeviceId))
        {
            CreateAndStartRemotePane(device);
        }
        OpenOrFocusDevice(device.DeviceId, invertAxis);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        CancelSshDeploy();

        LocalDashboard.PropertyChanged -= OnLocalDashboardPropertyChanged;
        LocalDashboard.SnapshotApplied -= OnLocalSnapshotApplied;
        _discoveryService.DiscoveredAgentsChanged -= OnDiscoveredAgentsChanged;
        _discoveryService.Dispose();
        _trayIconService.ShowWindowRequested -= OnTrayShowWindowRequested;
        _trayIconService.CommandPaletteRequested -= OnTrayCommandPaletteRequested;
        _trayIconService.SettingsRequested -= OnTraySettingsRequested;
        _trayIconService.ToggleAlwaysOnTopRequested -= OnTrayToggleAlwaysOnTopRequested;
        _trayIconService.RestartRequested -= OnTrayRestartRequested;
        _trayIconService.QuitRequested -= OnTrayQuitRequested;
        _trayIconService.Dispose();

        foreach (var kv in _panesByDeviceId.ToArray())
        {
            if (kv.Value.IsRemote)
            {
                _ = kv.Value.DisposeAsync();
            }
        }

        if (_ownsLocalDashboard)
        {
            LocalDashboard.Dispose();
        }
    }

    // ---- Internal Helpers ----

    private void CloseAllModalsInternal()
    {
        IsCommandPaletteOpen = false;
        IsSettingsOpen = false;
        IsDeviceSelectorOpen = false;
        CloseProcessModalsOnly();
    }

    private void ApplyPreferencesAndSave()
    {
        ResolvedThemePalette palette = WorkspaceRuntimeHooks.ApplyTheme(Settings.ThemeId, Settings.AccentId);
        ThemeApplied?.Invoke(this, palette);
        OnPropertyChanged(nameof(UiScaleFactor));

        LocalDashboard.ApplyPreferences(Settings);
        foreach (DevicePaneViewModel pane in _panesByDeviceId.Values)
        {
            if (pane.IsRemote)
            {
                pane.Dashboard.ApplyPreferences(Settings);
            }
        }

        _settingsStore.Save(Settings);
    }

    private void ResetAllSettingsToDefaults()
    {
        var defaults = new AppSettings
        {
            WindowLeft = Settings.WindowLeft,
            WindowTop = Settings.WindowTop,
            WindowWidth = Settings.WindowWidth,
            WindowHeight = Settings.WindowHeight,
            SavedRemoteDevices = Settings.SavedRemoteDevices,
            WorkspaceLayout = Settings.WorkspaceLayout
        };

        Settings.AlwaysOnTop = defaults.AlwaysOnTop;
        Settings.SamplingIntervalMs = defaults.SamplingIntervalMs;
        Settings.CoreDisplayMode = defaults.CoreDisplayMode;
        Settings.RestoreWorkspaceLayout = defaults.RestoreWorkspaceLayout;
        Settings.LaunchOnStartup = defaults.LaunchOnStartup;
        Settings.MinimizeToTray = defaults.MinimizeToTray;
        Settings.ThemeId = defaults.ThemeId;
        Settings.AccentId = defaults.AccentId;
        Settings.UiScale = defaults.UiScale;
        Settings.ShowSparklineFill = defaults.ShowSparklineFill;
        Settings.ShowHeatmapGlow = defaults.ShowHeatmapGlow;
        Settings.TemperatureUnit = defaults.TemperatureUnit;
        Settings.NetworkUnit = defaults.NetworkUnit;
        Settings.HistoryWindowSeconds = defaults.HistoryWindowSeconds;
        Settings.WarmTempC = defaults.WarmTempC;
        Settings.HotTempC = defaults.HotTempC;
        Settings.WarmLoadPercent = defaults.WarmLoadPercent;
        Settings.HotLoadPercent = defaults.HotLoadPercent;
        Settings.HiddenTiles = new List<DashboardTileId>();
        Settings.NotificationsEnabled = defaults.NotificationsEnabled;
        Settings.NotificationCooldownSeconds = defaults.NotificationCooldownSeconds;
        Settings.NotifyOnThermalAlert = defaults.NotifyOnThermalAlert;
        Settings.ThermalAlertTempC = defaults.ThermalAlertTempC;
        Settings.NotifyOnRemoteDisconnect = defaults.NotifyOnRemoteDisconnect;
        Settings.NotifyOnAppUpdate = defaults.NotifyOnAppUpdate;
        Settings.CustomShortcuts = new Dictionary<string, string>(StringComparer.Ordinal);
        Settings.AutoCheckUpdates = defaults.AutoCheckUpdates;
        Settings.IncludePrereleases = defaults.IncludePrereleases;
        Settings.RecentCommandIds = new List<string>();

        _shortcutMap = ShortcutMap.CreateDefaults();
        _notificationEvaluator.Reset();
        _trayIconService.SetVisible(false);
        _startupService.TrySetEnabled(false, out _);
        if (AlwaysOnTop) ToggleAlwaysOnTop();
        SetSamplingInterval(AppSettings.DefaultIntervalMs);
        RaiseShortcutLabelsChanged();
        ApplyPreferencesAndSave();
        SettingsModal.SyncFromSettings(_shortcutMap);
    }

    private void RaiseShortcutLabelsChanged()
    {
        OnPropertyChanged(nameof(CommandPaletteShortcutText));
        OnPropertyChanged(nameof(SettingsShortcutText));
        OnPropertyChanged(nameof(DevicesShortcutText));
        OnPropertyChanged(nameof(ProcessesShortcutText));
        OnPropertyChanged(nameof(AlwaysOnTopShortcutText));
        OnPropertyChanged(nameof(RestartShortcutText));
        OnPropertyChanged(nameof(QuitShortcutText));
    }

    private void OnLocalSnapshotApplied(object? sender, SystemTelemetrySnapshot snapshot)
    {
        AppNotification? notif = _notificationEvaluator.EvaluateThermal(
            Settings,
            PaneWorkspaceEngine.LocalDeviceId,
            Environment.MachineName,
            LocalDashboard.PeakTemperatureC,
            DateTimeOffset.UtcNow);
        if (notif is not null)
        {
            _notificationService.Send(notif);
        }
    }

    private void OnTrayShowWindowRequested(object? sender, EventArgs e) =>
        _dispatchToUi(() => ShowWindowRequested?.Invoke(this, EventArgs.Empty));

    private void OnTrayCommandPaletteRequested(object? sender, EventArgs e) =>
        _dispatchToUi(() => { ShowWindowRequested?.Invoke(this, EventArgs.Empty); OpenCommandPalette(); });

    private void OnTraySettingsRequested(object? sender, EventArgs e) =>
        _dispatchToUi(() => { ShowWindowRequested?.Invoke(this, EventArgs.Empty); OpenSettings(SettingsTabId.General); });

    private void OnTrayToggleAlwaysOnTopRequested(object? sender, EventArgs e) =>
        _dispatchToUi(ToggleAlwaysOnTop);

    private void OnTrayRestartRequested(object? sender, EventArgs e) =>
        _dispatchToUi(() => _ = ExecuteCommandAsync(CommandIds.RestartApp));

    private void OnTrayQuitRequested(object? sender, EventArgs e) =>
        _dispatchToUi(() => _ = ExecuteCommandAsync(CommandIds.QuitApp));

    private string BuildTelemetrySnapshotText()
    {
        DashboardViewModel dash = FocusedPane.Dashboard;
        return $"Tessel v{_appVersion} — {FocusedPane.DisplayName} ({FocusedPane.OsTag})\n" +
               $"CPU: {dash.CpuName} — {dash.CpuLoadText} @ {dash.CpuClockText} ({dash.CpuTempText}, {dash.CpuPowerText})\n" +
               $"GPU: {dash.GpuName} — {dash.GpuUtilText} ({dash.GpuTempText}, VRAM {dash.GpuVramText})\n" +
               $"Memory: {dash.MemoryPercentText} ({dash.MemoryUsedTotalText})\n" +
               $"Thermals Peak: {dash.PeakTempText} • System Power: {dash.PowerTotalText}\n" +
               $"Storage: R {dash.StorageReadText} / W {dash.StorageWriteText}\n" +
               $"Network ({dash.NetworkAdapterName}): ↓ {dash.NetworkDownloadText} / ↑ {dash.NetworkUploadText}";
    }

    private string BuildDiagnosticsSummary() =>
        $"Tessel v{_appVersion}\nOS: {Environment.OSVersion}\nRuntime: .NET {Environment.Version}\nTheme: {Settings.ThemeId} / {Settings.AccentId}\nCadence: {SamplingIntervalMs}ms • History: {Settings.HistoryWindowSeconds}s\nPanes: {PaneWorkspaceEngine.CollectLeaves(_workspaceState.Root).Count}\n" +
        BuildTelemetrySnapshotText();

    private void CloseProcessModalsOnly()
    {
        bool wasDetail = IsDetailOpen;
        bool wasPicker = IsPickerOpen;
        LocalDashboard.CloseActiveModal();
        IsDetailOpen = LocalDashboard.IsDetailOpen;
        IsPickerOpen = LocalDashboard.IsPickerOpen;

        if ((wasDetail || wasPicker) && !IsDetailOpen && !IsPickerOpen && _activeProcessPane is not null)
        {
            if (_activeProcessPane.IsRemote)
            {
                _ = _activeProcessPane.NotifyProcessUnsubscribeAsync();
            }
            _activeProcessPane = null;
        }
    }

    private void UpsertSavedRemoteDevice(SavedRemoteDevice device)
    {
        int idx = Settings.SavedRemoteDevices.FindIndex(d => d.DeviceId == device.DeviceId);
        if (idx >= 0)
        {
            Settings.SavedRemoteDevices[idx] = device.Clone();
        }
        else
        {
            Settings.SavedRemoteDevices.Add(device.Clone());
        }
        Settings.SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(Settings.SavedRemoteDevices);
        _settingsStore.Save(Settings);
    }

    private void CreateAndStartRemotePane(SavedRemoteDevice device, bool startSession = true)
    {
        var remoteSettings = new AppSettings
        {
            SamplingIntervalMs = SamplingIntervalMs,
            CoreDisplayMode = Settings.CoreDisplayMode,
            TemperatureUnit = Settings.TemperatureUnit,
            NetworkUnit = Settings.NetworkUnit,
            HistoryWindowSeconds = Settings.HistoryWindowSeconds,
            WarmTempC = Settings.WarmTempC,
            HotTempC = Settings.HotTempC,
            WarmLoadPercent = Settings.WarmLoadPercent,
            HotLoadPercent = Settings.HotLoadPercent,
            HiddenTiles = new List<DashboardTileId>(Settings.HiddenTiles),
            ShowSparklineFill = Settings.ShowSparklineFill,
            ShowHeatmapGlow = Settings.ShowHeatmapGlow
        };
        var client = _clientFactory.CreateClient();
        var dummySettingsStore = new NoOpSettingsStore(remoteSettings);
        var remoteDash = new DashboardViewModel(
            new PushOnlyTelemetryProvider(),
            new NoOpProcessTelemetryProvider(),
            dummySettingsStore,
            autoStartPolling: false);

        var pane = new DevicePaneViewModel(
            device,
            remoteDash,
            client,
            _credentialStore,
            () => SamplingIntervalMs,
            _dispatchToUi,
            _appVersion);

        remoteDash.SnapshotApplied += (_, _) =>
        {
            AppNotification? notif = _notificationEvaluator.EvaluateThermal(
                Settings,
                pane.DeviceId,
                pane.DisplayName,
                remoteDash.PeakTemperatureC,
                DateTimeOffset.UtcNow);
            if (notif is not null)
            {
                _notificationService.Send(notif);
            }
        };

        pane.ConnectionStateTransitioned += (_, transition) =>
        {
            AppNotification? notif = _notificationEvaluator.EvaluateRemoteDisconnect(
                Settings,
                pane.DeviceId,
                pane.DisplayName,
                transition.Previous,
                transition.Next,
                DateTimeOffset.UtcNow);
            if (notif is not null)
            {
                _notificationService.Send(notif);
            }
        };

        _panesByDeviceId[device.DeviceId] = pane;
        if (startSession)
        {
            pane.StartRemoteSession();
        }
    }

    private void RestartRemotePaneIfOpen(SavedRemoteDevice updatedDevice)
    {
        if (_panesByDeviceId.Remove(updatedDevice.DeviceId, out var oldPane))
        {
            _ = oldPane.DisposeAsync();
            CreateAndStartRemotePane(updatedDevice);
            SyncPaneFocusFlags();
            WorkspaceLayoutChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void EnsureRemotePanesMaterialized(bool startSessions = true)
    {
        foreach (PaneNode leaf in PaneWorkspaceEngine.CollectLeaves(_workspaceState.Root))
        {
            if (leaf.DeviceId is string devId &&
                devId != PaneWorkspaceEngine.LocalDeviceId &&
                !_panesByDeviceId.ContainsKey(devId))
            {
                SavedRemoteDevice? saved = Settings.SavedRemoteDevices.FirstOrDefault(d => d.DeviceId == devId);
                if (saved is not null)
                {
                    CreateAndStartRemotePane(saved, startSession: startSessions);
                }
            }
        }
    }

    private void PruneUnknownSavedPanes()
    {
        var knownIds = Settings.SavedRemoteDevices.Select(d => d.DeviceId).ToHashSet(StringComparer.Ordinal);
        knownIds.Add(PaneWorkspaceEngine.LocalDeviceId);

        WorkspaceState current = _workspaceState;
        foreach (PaneNode leaf in PaneWorkspaceEngine.CollectLeaves(current.Root).ToArray())
        {
            if (leaf.DeviceId is not null && !knownIds.Contains(leaf.DeviceId))
            {
                current = PaneWorkspaceEngine.ClosePane(current, leaf.PaneId!);
            }
        }
        _workspaceState = current;
    }

    private void SyncPaneFocusFlags()
    {
        var leaves = PaneWorkspaceEngine.CollectLeaves(_workspaceState.Root);
        var focusedDev = leaves.FirstOrDefault(l => l.PaneId == _workspaceState.FocusedPaneId)?.DeviceId;
        var maxDev = _workspaceState.MaximizedPaneId is not null
            ? leaves.FirstOrDefault(l => l.PaneId == _workspaceState.MaximizedPaneId)?.DeviceId
            : null;

        foreach (DevicePaneViewModel pane in _panesByDeviceId.Values)
        {
            pane.IsFocused = pane.DeviceId == focusedDev;
            pane.IsMaximized = pane.DeviceId == maxDev;
        }
    }

    private void UpdateAllPaneViewports()
    {
        WorkspaceLayoutPlan plan = ComputeCurrentLayout();
        double headerDeduction = plan.ShowPaneHeaders ? PaneWorkspaceEngine.PaneHeaderHeight : 0.0;

        foreach (PaneRect rect in plan.Panes)
        {
            if (_panesByDeviceId.TryGetValue(rect.DeviceId, out var pane))
            {
                pane.Dashboard.UpdateViewportSize(rect.Width, Math.Max(1.0, rect.Height - headerDeduction));
            }
        }
    }

    private void RefreshDeviceSelectorInventory()
    {
        var openIds = PaneWorkspaceEngine.CollectLeaves(_workspaceState.Root)
            .Select(l => l.DeviceId!)
            .ToArray();
        var connectedIds = _panesByDeviceId.Values
            .Where(p => p.IsConnected)
            .Select(p => p.DeviceId)
            .ToArray();
        var versions = _panesByDeviceId.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.AgentVersion,
            StringComparer.Ordinal);
        DeviceSelector.UpdateInventory(
            Settings.SavedRemoteDevices,
            _discoveryService.DiscoveredAgents,
            openIds,
            connectedIds,
            _discoveryService.DiscoveredLanHosts,
            versions,
            _appVersion,
            _discoveryService.IsScanning,
            _discoveryService.ScanStatusText);
    }

    private void PersistWorkspaceLayout()
    {
        Settings.WorkspaceLayout = _workspaceState.DeepClone();
        _settingsStore.Save(Settings);
    }

    private void OnLocalDashboardPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DashboardViewModel.HasHardwareSensors):
            case nameof(DashboardViewModel.IsElevated):
                OnPropertyChanged(nameof(ShowEnableSensorsMenuItem));
                break;
            case nameof(DashboardViewModel.AlwaysOnTop):
                OnPropertyChanged(nameof(AlwaysOnTop));
                break;
            case nameof(DashboardViewModel.SamplingIntervalMs):
            case nameof(DashboardViewModel.IsFastCadence):
            case nameof(DashboardViewModel.IsDefaultCadence):
            case nameof(DashboardViewModel.IsSlowCadence):
                OnPropertyChanged(nameof(SamplingIntervalMs));
                OnPropertyChanged(nameof(IsFastCadence));
                OnPropertyChanged(nameof(IsDefaultCadence));
                OnPropertyChanged(nameof(IsSlowCadence));
                break;
            case nameof(DashboardViewModel.IsMiniStrip):
                // Keep window-level MiniStrip synced when single-device tests drive LocalDashboard.UpdateViewportSize directly
                if (IsSingleLocalPane)
                {
                    IsWindowMiniStrip = LocalDashboard.IsMiniStrip;
                }
                break;
            case nameof(DashboardViewModel.IsPickerOpen):
                OnPropertyChanged(nameof(IsPickerOpen));
                OnPropertyChanged(nameof(IsAnyModalOpen));
                break;
            case nameof(DashboardViewModel.IsDetailOpen):
                OnPropertyChanged(nameof(IsDetailOpen));
                OnPropertyChanged(nameof(IsAnyModalOpen));
                break;
        }
    }

    private void OnDiscoveredAgentsChanged(object? sender, EventArgs e) =>
        _dispatchToUi(RefreshDeviceSelectorInventory);

    private static void DefaultDispatchToUi(Action action)
    {
        WorkspaceRuntimeHooks.DispatchToUi(action);
    }

    private sealed class NoOpSettingsStore(AppSettings settings) : ISettingsStore
    {
        public AppSettings Load() => settings;
        public void Save(AppSettings _) { }
    }
}
