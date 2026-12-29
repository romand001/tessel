using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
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

    public RemoteConnectionState ConnectionState
    {
        get => _connectionState;
        private set
        {
            if (SetProperty(ref _connectionState, value))
            {
                OnPropertyChanged(nameof(IsDimmed));
                OnPropertyChanged(nameof(IsConnected));
                OnPropertyChanged(nameof(NeedsRepair));
                UpdateStatusBadgeText();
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
    private readonly string _appVersion;
    private readonly bool _ownsLocalDashboard;
    private readonly Action<Action> _dispatchToUi;
    private readonly Dictionary<string, DevicePaneViewModel> _panesByDeviceId = new(StringComparer.Ordinal);

    private WorkspaceState _workspaceState;
    private double _windowWidth = 1240.0;
    private double _workspaceSurfaceWidth = 1240.0;
    private double _workspaceSurfaceHeight = 720.0;
    private bool _isWindowMiniStrip;
    private bool _isDeviceSelectorOpen;
    private bool _isPickerOpen;
    private bool _isDetailOpen;
    private DevicePaneViewModel? _activeProcessPane;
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
        string? appVersion = null)
    {
        LocalDashboard = localDashboard ?? throw new ArgumentNullException(nameof(localDashboard));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        _discoveryService = discoveryService ?? throw new ArgumentNullException(nameof(discoveryService));
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        _deployerService = deployerService ?? new SshRemoteAgentDeployerService();
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? RemoteAgentDeployer.DefaultAppVersion : appVersion.Trim();
        _ownsLocalDashboard = ownsLocalDashboard;
        _dispatchToUi = dispatchToUi ?? DefaultDispatchToUi;

        Settings = localDashboard.Settings;
        Settings.SavedRemoteDevices = AppSettings.NormalizeSavedRemoteDevices(Settings.SavedRemoteDevices);

        DeviceSelector = new DeviceSelectorViewModel();
        ProcessPicker = localDashboard.ProcessPicker;
        ProcessDetail = localDashboard.ProcessDetail;

        var localPane = new DevicePaneViewModel(
            PaneWorkspaceEngine.LocalDeviceId,
            Environment.MachineName,
            "WINDOWS",
            localDashboard,
            localProcessProvider,
            ownsDashboard: false,
            _dispatchToUi);
        _panesByDeviceId[PaneWorkspaceEngine.LocalDeviceId] = localPane;

        _workspaceState = restoreSavedLayout && Settings.WorkspaceLayout is not null
            ? PaneWorkspaceEngine.Normalize(Settings.WorkspaceLayout)
            : WorkspaceState.CreateDefaultLocal();

        // Ensure every restored remote leaf still exists in SavedRemoteDevices; prune orphaned IDs cleanly
        PruneUnknownSavedPanes();

        LocalDashboard.PropertyChanged += OnLocalDashboardPropertyChanged;
        _discoveryService.DiscoveredAgentsChanged += OnDiscoveredAgentsChanged;

        SetSamplingIntervalCommand = new RelayCommand(param =>
        {
            if (param is int ms) SetSamplingInterval(ms);
            else if (param is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) SetSamplingInterval(parsed);
        });
        ToggleAlwaysOnTopCommand = new RelayCommand(() => LocalDashboard.ToggleAlwaysOnTop());
        OpenProcessPickerCommand = new AsyncRelayCommand(() => OpenProcessPickerAsync());
        OpenDeviceSelectorCommand = new RelayCommand(OpenDeviceSelector);

        EnsureRemotePanesMaterialized();
        SyncPaneFocusFlags();
        UpdateWindowViewportSize(Settings.WindowWidth, Math.Max(1.0, Settings.WindowHeight - 34.0));
        RefreshDeviceSelectorInventory();

        if (startDiscovery)
        {
            _discoveryService.Start();
        }
    }

    public DashboardViewModel LocalDashboard { get; }
    public AppSettings Settings { get; }
    public DeviceSelectorViewModel DeviceSelector { get; }
    public ProcessPickerViewModel ProcessPicker { get; }
    public ProcessDetailViewModel ProcessDetail { get; }

    public ICommand SetSamplingIntervalCommand { get; }
    public ICommand ToggleAlwaysOnTopCommand { get; }
    public ICommand OpenProcessPickerCommand { get; }
    public ICommand OpenDeviceSelectorCommand { get; }

    public event EventHandler? WorkspaceLayoutChanged;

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

    public bool IsAnyModalOpen => _isDeviceSelectorOpen || IsPickerOpen || IsDetailOpen;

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

    public void ToggleAlwaysOnTop() => LocalDashboard.ToggleAlwaysOnTop();

    public void SaveWindowBounds(double left, double top, double width, double height)
    {
        Settings.WorkspaceLayout = _workspaceState.DeepClone();
        LocalDashboard.SaveWindowBounds(left, top, width, height);
    }

    // ---- Modal Routing (Ctrl+N, Ctrl+P, Enter, Esc, Ctrl+W) ----

    public void OpenDeviceSelector()
    {
        if (_disposed) return;
        CloseProcessModalsOnly();
        RefreshDeviceSelectorInventory();
        DeviceSelector.ResetForOpen();
        IsDeviceSelectorOpen = true;
    }

    public async Task OpenProcessPickerAsync(CancellationToken ct = default)
    {
        if (_disposed) return;
        IsDeviceSelectorOpen = false;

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
        if (IsDeviceSelectorOpen)
        {
            if (DeviceSelector.IsPairingMode)
            {
                DeviceSelector.CancelPairingStep();
                return;
            }
            if (DeviceSelector.IsDeployMode)
            {
                DeviceSelector.CancelDeployStep();
                return;
            }
            IsDeviceSelectorOpen = false;
            return;
        }

        CloseProcessModalsOnly();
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
                targetVersion: _appVersion);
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
    /// Executes the inline SSH install/update workflow and automatically pairs or reconnects the target device.
    /// </summary>
    public async Task<bool> ConfirmSshDeployAsync(CancellationToken ct = default)
    {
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

        var progress = new Progress<string>(msg => _dispatchToUi(() => DeviceSelector.DeployStatusMessage = msg));
        var req = new RemoteDeployRequest(
            Host: host,
            Username: DeviceSelector.DeployUsername.Trim(),
            SshPort: sshPort,
            AgentPort: agentPort,
            TargetVersion: DeviceSelector.DeployTargetVersion,
            LocalArchivePath: string.IsNullOrWhiteSpace(DeviceSelector.DeployLocalArchivePath)
                ? null
                : DeviceSelector.DeployLocalArchivePath.Trim());

        RemoteDeployResult result = await _deployerService.DeployViaSshAsync(req, progress, ct);
        DeviceSelector.IsDeploying = false;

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

        LocalDashboard.PropertyChanged -= OnLocalDashboardPropertyChanged;
        _discoveryService.DiscoveredAgentsChanged -= OnDiscoveredAgentsChanged;
        _discoveryService.Dispose();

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

    private void CreateAndStartRemotePane(SavedRemoteDevice device)
    {
        var remoteSettings = new AppSettings
        {
            SamplingIntervalMs = SamplingIntervalMs,
            CoreDisplayMode = LocalDashboard.CoreDisplayMode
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
        _panesByDeviceId[device.DeviceId] = pane;
        pane.StartRemoteSession();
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

    private void EnsureRemotePanesMaterialized()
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
                    CreateAndStartRemotePane(saved);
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
            _appVersion);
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
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    private sealed class NoOpSettingsStore(AppSettings settings) : ISettingsStore
    {
        public AppSettings Load() => settings;
        public void Save(AppSettings _) { }
    }
}
