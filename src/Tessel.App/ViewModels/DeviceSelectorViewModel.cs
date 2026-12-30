using System.Collections.ObjectModel;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// Kind of selectable entry in the Ctrl+N Device Selector palette.
/// </summary>
public enum DeviceSelectorEntryKind
{
    Local,
    SavedRemote,
    DiscoveredLan,
    DiscoveredLanSsh,
    ManualEndpoint,
    ManualSshInstall
}

/// <summary>
/// Display row item in the Ctrl+N searchable Device Selector modal.
/// </summary>
public sealed class DeviceSelectorItemViewModel
{
    public DeviceSelectorItemViewModel(
        DeviceSelectorEntryKind kind,
        string deviceId,
        string displayName,
        string subtitle,
        string osTag,
        string statusBadge,
        bool isOpen,
        bool requiresPairing,
        string? host = null,
        int port = TesselWireConstants.DefaultPort,
        SavedRemoteDevice? savedDevice = null,
        DiscoveredAgent? discoveredAgent = null,
        DiscoveredLanHost? discoveredLanHost = null,
        int sshPort = 22,
        bool hasUpdateAvailable = false,
        string? agentVersion = null,
        bool isPendingForget = false,
        string? sshUsername = null,
        IReadOnlyList<string>? aliases = null)
    {
        Kind = kind;
        DeviceId = deviceId;
        DisplayName = displayName;
        Subtitle = subtitle;
        OsTag = osTag;
        StatusBadge = statusBadge;
        IsOpen = isOpen;
        RequiresPairing = requiresPairing;
        Host = host ?? string.Empty;
        Port = port;
        SavedDevice = savedDevice;
        DiscoveredAgent = discoveredAgent;
        DiscoveredLanHost = discoveredLanHost;
        SshPort = sshPort;
        HasUpdateAvailable = hasUpdateAvailable;
        AgentVersion = agentVersion;
        IsPendingForget = isPendingForget;
        SshUsername = sshUsername ?? discoveredLanHost?.SshUsername;
        Aliases = aliases ?? discoveredLanHost?.Aliases ?? Array.Empty<string>();
    }

    public DeviceSelectorEntryKind Kind { get; }
    public string DeviceId { get; }
    public string DisplayName { get; }
    public string Subtitle { get; }
    public string OsTag { get; }
    public string StatusBadge { get; }
    public bool IsOpen { get; }
    public bool RequiresPairing { get; }
    public string Host { get; }
    public int Port { get; }
    public SavedRemoteDevice? SavedDevice { get; }
    public DiscoveredAgent? DiscoveredAgent { get; }
    public DiscoveredLanHost? DiscoveredLanHost { get; }
    public int SshPort { get; }
    public bool HasUpdateAvailable { get; }
    public string? AgentVersion { get; }
    public bool IsPendingForget { get; }
    public string? SshUsername { get; }
    public IReadOnlyList<string> Aliases { get; }
    public string ForgetButtonText => IsPendingForget ? "Sure?" : "✕";

    public bool IsSavedRemote => Kind == DeviceSelectorEntryKind.SavedRemote;
    public bool IsSshInstallEntry => Kind is DeviceSelectorEntryKind.DiscoveredLanSsh or DeviceSelectorEntryKind.ManualSshInstall;
}

/// <summary>
/// ViewModel for the Ctrl+N Device Selector and inline TOFU SHA-256 certificate + token pairing modal.
/// </summary>
public sealed class DeviceSelectorViewModel : ObservableObject
{
    private string _searchQuery = string.Empty;
    private DeviceSelectorItemViewModel? _selectedItem;
    private bool _isPairingMode;
    private bool _isDeployMode;
    private bool _isProbingOrPairing;
    private bool _isDeploying;
    private bool _isScanningLan;
    private string _scanStatusText = string.Empty;
    private bool _pendingInvertAxis;
    private string _pairingHost = string.Empty;
    private int _pairingPort = TesselWireConstants.DefaultPort;
    private string _pairingDisplayName = string.Empty;
    private string _pairingOsKind = string.Empty;
    private string _pairingFingerprintSha256 = string.Empty;
    private string _pairingTokenInput = string.Empty;
    private string _pairingError = string.Empty;

    private string _deployHost = string.Empty;
    private string _deployUsername = Environment.UserName;
    private string _deploySshPortText = "22";
    private string _deployAgentPortText = "7483";
    private string _deployLocalArchivePath = string.Empty;
    private string _deployStatusMessage = string.Empty;
    private string _deployError = string.Empty;
    private bool _deployIsUpdate;
    private string _deployTargetVersion = RemoteAgentDeployer.DefaultAppVersion;
    private string _deployOsHint = "linux";
    private string? _deployTargetDeviceId;

    private IReadOnlyList<SavedRemoteDevice> _savedDevices = Array.Empty<SavedRemoteDevice>();
    private IReadOnlyList<DiscoveredAgent> _discoveredAgents = Array.Empty<DiscoveredAgent>();
    private IReadOnlyList<DiscoveredLanHost> _discoveredLanHosts = Array.Empty<DiscoveredLanHost>();
    private HashSet<string> _openDeviceIds = new(StringComparer.Ordinal);
    private HashSet<string> _connectedDeviceIds = new(StringComparer.Ordinal);
    private Dictionary<string, string?> _agentVersionsByDeviceId = new(StringComparer.Ordinal);
    private string _appVersion = RemoteAgentDeployer.DefaultAppVersion;
    private string? _pendingForgetDeviceId;
    private bool _isRebuilding;

    public DeviceSelectorViewModel()
    {
        FilteredItems = new ObservableCollection<DeviceSelectorItemViewModel>();
    }

    public ObservableCollection<DeviceSelectorItemViewModel> FilteredItems { get; }

    public string? PendingForgetDeviceId => _pendingForgetDeviceId;

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value ?? string.Empty))
            {
                _pendingForgetDeviceId = null;
                OnPropertyChanged(nameof(PendingForgetDeviceId));
                RebuildList();
            }
        }
    }

    public DeviceSelectorItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value) &&
                !_isRebuilding &&
                _pendingForgetDeviceId is not null &&
                !string.Equals(_pendingForgetDeviceId, value?.DeviceId, StringComparison.Ordinal))
            {
                _pendingForgetDeviceId = null;
                OnPropertyChanged(nameof(PendingForgetDeviceId));
                RebuildList();
            }
        }
    }

    public bool IsPairingMode
    {
        get => _isPairingMode;
        private set
        {
            if (SetProperty(ref _isPairingMode, value))
            {
                OnPropertyChanged(nameof(IsListMode));
            }
        }
    }

    public bool IsDeployMode
    {
        get => _isDeployMode;
        private set
        {
            if (SetProperty(ref _isDeployMode, value))
            {
                OnPropertyChanged(nameof(IsListMode));
            }
        }
    }

    public bool IsListMode => !_isPairingMode && !_isDeployMode;

    public bool IsProbingOrPairing
    {
        get => _isProbingOrPairing;
        set => SetProperty(ref _isProbingOrPairing, value);
    }

    public bool IsDeploying
    {
        get => _isDeploying;
        set => SetProperty(ref _isDeploying, value);
    }

    public bool IsScanningLan
    {
        get => _isScanningLan;
        private set
        {
            if (SetProperty(ref _isScanningLan, value))
            {
                OnPropertyChanged(nameof(ScanLanButtonText));
            }
        }
    }

    public string ScanStatusText
    {
        get => _scanStatusText;
        private set
        {
            if (SetProperty(ref _scanStatusText, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasScanStatus));
            }
        }
    }

    public bool HasScanStatus => !string.IsNullOrWhiteSpace(_scanStatusText);
    public string ScanLanButtonText => _isScanningLan ? "Scanning..." : "Scan LAN";

    public string DeployHost
    {
        get => _deployHost;
        set => SetProperty(ref _deployHost, value ?? string.Empty);
    }

    public string DeployUsername
    {
        get => _deployUsername;
        set => SetProperty(ref _deployUsername, value ?? string.Empty);
    }

    public string DeploySshPortText
    {
        get => _deploySshPortText;
        set => SetProperty(ref _deploySshPortText, value ?? "22");
    }

    public string DeployAgentPortText
    {
        get => _deployAgentPortText;
        set
        {
            if (SetProperty(ref _deployAgentPortText, value ?? "7483"))
            {
                OnPropertyChanged(nameof(DeployCopyableOneLiner));
            }
        }
    }

    public string DeployLocalArchivePath
    {
        get => _deployLocalArchivePath;
        set => SetProperty(ref _deployLocalArchivePath, value ?? string.Empty);
    }

    public string DeployStatusMessage
    {
        get => _deployStatusMessage;
        set
        {
            if (SetProperty(ref _deployStatusMessage, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasDeployStatus));
            }
        }
    }

    public bool HasDeployStatus => !string.IsNullOrWhiteSpace(_deployStatusMessage);

    public string DeployError
    {
        get => _deployError;
        set
        {
            if (SetProperty(ref _deployError, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasDeployError));
            }
        }
    }

    public bool HasDeployError => !string.IsNullOrWhiteSpace(_deployError);

    public bool DeployIsUpdate
    {
        get => _deployIsUpdate;
        private set
        {
            if (SetProperty(ref _deployIsUpdate, value))
            {
                OnPropertyChanged(nameof(DeployTitleText));
                OnPropertyChanged(nameof(DeployConfirmButtonText));
            }
        }
    }

    public string DeployTargetVersion
    {
        get => _deployTargetVersion;
        private set
        {
            if (SetProperty(ref _deployTargetVersion, value))
            {
                OnPropertyChanged(nameof(DeployCopyableOneLiner));
            }
        }
    }

    public string? DeployTargetDeviceId => _deployTargetDeviceId;
    public string DeployTitleText => _deployIsUpdate
        ? $"UPDATE TESSEL AGENT (v{_deployTargetVersion}) VIA SSH"
        : $"INSTALL TESSEL AGENT (v{_deployTargetVersion}) VIA SSH";
    public string DeployConfirmButtonText => _deployIsUpdate
        ? "Update via SSH (Enter)"
        : "Install & Auto-Pair via SSH (Enter)";

    public string DeployCopyableOneLiner
    {
        get
        {
            int port = int.TryParse(_deployAgentPortText, out int p) && p is >= 1 and <= 65535
                ? p
                : TesselWireConstants.DefaultPort;
            return RemoteAgentDeployer.BuildCopyableOneLiner(_deployOsHint, _deployTargetVersion, port);
        }
    }

    public bool PendingInvertAxis
    {
        get => _pendingInvertAxis;
        set => SetProperty(ref _pendingInvertAxis, value);
    }

    public string PairingHost
    {
        get => _pairingHost;
        private set
        {
            if (SetProperty(ref _pairingHost, value))
            {
                OnPropertyChanged(nameof(PairingEndpointText));
            }
        }
    }

    public int PairingPort
    {
        get => _pairingPort;
        private set
        {
            if (SetProperty(ref _pairingPort, value))
            {
                OnPropertyChanged(nameof(PairingEndpointText));
            }
        }
    }

    public string PairingEndpointText => $"{_pairingHost}:{_pairingPort}";

    public string PairingDisplayName
    {
        get => _pairingDisplayName;
        private set => SetProperty(ref _pairingDisplayName, value);
    }

    public string PairingOsKind
    {
        get => _pairingOsKind;
        private set => SetProperty(ref _pairingOsKind, value);
    }

    public string PairingFingerprintSha256
    {
        get => _pairingFingerprintSha256;
        private set => SetProperty(ref _pairingFingerprintSha256, value);
    }

    public string PairingTokenInput
    {
        get => _pairingTokenInput;
        set => SetProperty(ref _pairingTokenInput, value ?? string.Empty);
    }

    public string PairingError
    {
        get => _pairingError;
        set
        {
            if (SetProperty(ref _pairingError, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasPairingError));
            }
        }
    }

    public bool HasPairingError => !string.IsNullOrWhiteSpace(_pairingError);

    /// <summary>
    /// Refreshes the selector's backing inventory of saved devices, discovered LAN agents, merged SSH hosts, and open panes.
    /// </summary>
    public void UpdateInventory(
        IReadOnlyList<SavedRemoteDevice> savedDevices,
        IReadOnlyList<DiscoveredAgent> discoveredAgents,
        IEnumerable<string> openDeviceIds,
        IEnumerable<string> connectedDeviceIds,
        IReadOnlyList<DiscoveredLanHost>? discoveredLanHosts = null,
        IReadOnlyDictionary<string, string?>? agentVersionsByDeviceId = null,
        string appVersion = RemoteAgentDeployer.DefaultAppVersion,
        bool isScanning = false,
        string? scanStatusText = null)
    {
        _savedDevices = savedDevices ?? Array.Empty<SavedRemoteDevice>();
        _discoveredAgents = discoveredAgents ?? Array.Empty<DiscoveredAgent>();
        _discoveredLanHosts = discoveredLanHosts ?? Array.Empty<DiscoveredLanHost>();
        _openDeviceIds = new HashSet<string>(openDeviceIds, StringComparer.Ordinal);
        _connectedDeviceIds = new HashSet<string>(connectedDeviceIds, StringComparer.Ordinal);
        _agentVersionsByDeviceId = agentVersionsByDeviceId is not null
            ? new Dictionary<string, string?>(agentVersionsByDeviceId, StringComparer.Ordinal)
            : new Dictionary<string, string?>(StringComparer.Ordinal);
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? RemoteAgentDeployer.DefaultAppVersion : appVersion;
        IsScanningLan = isScanning;
        ScanStatusText = scanStatusText ?? string.Empty;
        if (_pendingForgetDeviceId is not null &&
            !_savedDevices.Any(d => string.Equals(d.DeviceId, _pendingForgetDeviceId, StringComparison.Ordinal)))
        {
            _pendingForgetDeviceId = null;
            OnPropertyChanged(nameof(PendingForgetDeviceId));
        }
        RebuildList();
    }

    /// <summary>
    /// Implements two-step inline Forget confirmation: first call arms the row ("Sure?") and returns false;
    /// second consecutive call for the same deviceId disarms and returns true to proceed with deletion.
    /// </summary>
    public bool RequestOrConfirmForget(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        if (string.Equals(_pendingForgetDeviceId, deviceId, StringComparison.Ordinal))
        {
            _pendingForgetDeviceId = null;
            OnPropertyChanged(nameof(PendingForgetDeviceId));
            RebuildList();
            return true;
        }

        _pendingForgetDeviceId = deviceId;
        OnPropertyChanged(nameof(PendingForgetDeviceId));
        RebuildList();
        return false;
    }

    public void ClearPendingForget()
    {
        if (_pendingForgetDeviceId is not null)
        {
            _pendingForgetDeviceId = null;
            OnPropertyChanged(nameof(PendingForgetDeviceId));
            RebuildList();
        }
    }

    public void ResetForOpen()
    {
        IsPairingMode = false;
        IsDeployMode = false;
        IsProbingOrPairing = false;
        IsDeploying = false;
        PendingInvertAxis = false;
        PairingError = string.Empty;
        PairingTokenInput = string.Empty;
        PairingFingerprintSha256 = string.Empty;
        DeployError = string.Empty;
        DeployStatusMessage = string.Empty;
        _pendingForgetDeviceId = null;
        OnPropertyChanged(nameof(PendingForgetDeviceId));
        SearchQuery = string.Empty;
        RebuildList();
    }

    public void BeginPairingStep(string host, int port, string displayName, string osKind, string fingerprintSha256, bool invertAxis)
    {
        _pendingForgetDeviceId = null;
        OnPropertyChanged(nameof(PendingForgetDeviceId));
        IsDeployMode = false;
        PairingHost = host;
        PairingPort = port;
        PairingDisplayName = string.IsNullOrWhiteSpace(displayName) ? host : displayName;
        PairingOsKind = osKind;
        PairingFingerprintSha256 = fingerprintSha256;
        PairingTokenInput = string.Empty;
        PairingError = string.Empty;
        PendingInvertAxis = invertAxis;
        IsProbingOrPairing = false;
        IsPairingMode = true;
    }

    public void CancelPairingStep()
    {
        IsPairingMode = false;
        IsProbingOrPairing = false;
        PairingError = string.Empty;
        PairingTokenInput = string.Empty;
    }

    public void BeginDeployStep(
        string host,
        int sshPort = 22,
        int agentPort = TesselWireConstants.DefaultPort,
        bool isUpdate = false,
        string? targetDeviceId = null,
        string? osHint = null,
        string? targetVersion = null,
        string? sshUsername = null)
    {
        _pendingForgetDeviceId = null;
        OnPropertyChanged(nameof(PendingForgetDeviceId));
        IsPairingMode = false;
        DeployHost = host ?? string.Empty;
        DeployUsername = !string.IsNullOrWhiteSpace(sshUsername)
            ? sshUsername.Trim()
            : Environment.UserName;
        DeploySshPortText = (sshPort is >= 1 and <= 65535 ? sshPort : 22).ToString();
        DeployAgentPortText = (agentPort is >= 1 and <= 65535 ? agentPort : TesselWireConstants.DefaultPort).ToString();
        DeployLocalArchivePath = string.Empty;
        DeployStatusMessage = string.Empty;
        DeployError = string.Empty;
        _deployTargetDeviceId = targetDeviceId;
        _deployOsHint = string.IsNullOrWhiteSpace(osHint) ? "linux" : osHint;
        DeployTargetVersion = string.IsNullOrWhiteSpace(targetVersion) ? _appVersion : targetVersion;
        DeployIsUpdate = isUpdate;
        IsDeploying = false;
        IsDeployMode = true;
        OnPropertyChanged(nameof(DeployTitleText));
        OnPropertyChanged(nameof(DeployConfirmButtonText));
        OnPropertyChanged(nameof(DeployCopyableOneLiner));
    }

    public void CancelDeployStep()
    {
        IsDeployMode = false;
        IsDeploying = false;
        DeployError = string.Empty;
        DeployStatusMessage = string.Empty;
    }

    public void MoveSelectionUp()
    {
        if (FilteredItems.Count == 0)
        {
            SelectedItem = null;
            return;
        }
        int idx = SelectedItem is not null ? FilteredItems.IndexOf(SelectedItem) : -1;
        SelectedItem = FilteredItems[idx <= 0 ? 0 : idx - 1];
    }

    public void MoveSelectionDown()
    {
        if (FilteredItems.Count == 0)
        {
            SelectedItem = null;
            return;
        }
        int idx = SelectedItem is not null ? FilteredItems.IndexOf(SelectedItem) : -1;
        SelectedItem = FilteredItems[idx < 0 ? 0 : Math.Min(FilteredItems.Count - 1, idx + 1)];
    }

    private void RebuildList()
    {
        string q = _searchQuery.Trim();
        var items = new List<DeviceSelectorItemViewModel>();

        // 1. This Device (Local)
        bool localOpen = _openDeviceIds.Contains(PaneWorkspaceEngine.LocalDeviceId);
        var localEntry = new DeviceSelectorItemViewModel(
            DeviceSelectorEntryKind.Local,
            PaneWorkspaceEngine.LocalDeviceId,
            "This Device (Local)",
            Environment.MachineName,
            "LOCAL",
            localOpen ? "OPEN" : "LOCAL",
            localOpen,
            requiresPairing: false);

        if (MatchesQuery(localEntry, q))
        {
            items.Add(localEntry);
        }

        // Map discovered agents by ID and host:port to deduplicate against saved devices
        var discoveredByAgentId = new Dictionary<string, DiscoveredAgent>(StringComparer.Ordinal);
        var discoveredByEndpoint = new Dictionary<string, DiscoveredAgent>(StringComparer.OrdinalIgnoreCase);
        foreach (DiscoveredAgent d in _discoveredAgents)
        {
            discoveredByAgentId[d.AgentId] = d;
            discoveredByEndpoint[$"{d.Host}:{d.Port}"] = d;
        }

        var matchedDiscoveredIds = new HashSet<string>(StringComparer.Ordinal);

        // 2. Saved paired devices
        foreach (SavedRemoteDevice saved in _savedDevices)
        {
            string rawAgentId = saved.DeviceId.StartsWith("remote:", StringComparison.Ordinal)
                ? saved.DeviceId["remote:".Length..]
                : saved.DeviceId;

            bool onlineViaMdns = discoveredByAgentId.TryGetValue(rawAgentId, out DiscoveredAgent? mdnsMatch) ||
                                 discoveredByEndpoint.TryGetValue($"{saved.Host}:{saved.Port}", out mdnsMatch);
            if (mdnsMatch is not null)
            {
                matchedDiscoveredIds.Add(mdnsMatch.AgentId);
            }

            bool isOpen = _openDeviceIds.Contains(saved.DeviceId);
            bool isConnected = _connectedDeviceIds.Contains(saved.DeviceId);
            _agentVersionsByDeviceId.TryGetValue(saved.DeviceId, out string? agentVer);
            bool updateAvail = AgentVersionComparer.IsUpdateAvailable(agentVer, _appVersion);
            string badge = updateAvail
                ? "UPDATE"
                : isOpen
                    ? (isConnected ? "OPEN" : "RECONNECTING")
                    : (onlineViaMdns ? "ONLINE" : "SAVED");

            string sub = string.IsNullOrWhiteSpace(agentVer)
                ? $"{saved.Host}:{saved.Port}"
                : $"{saved.Host}:{saved.Port}  •  v{agentVer}";

            var entry = new DeviceSelectorItemViewModel(
                DeviceSelectorEntryKind.SavedRemote,
                saved.DeviceId,
                saved.DisplayName,
                sub,
                (saved.OsKind ?? "REMOTE").ToUpperInvariant(),
                badge,
                isOpen,
                requiresPairing: false,
                host: saved.Host,
                port: saved.Port,
                savedDevice: saved,
                hasUpdateAvailable: updateAvail,
                agentVersion: agentVer,
                isPendingForget: string.Equals(_pendingForgetDeviceId, saved.DeviceId, StringComparison.Ordinal));

            if (MatchesQuery(entry, q))
            {
                items.Add(entry);
            }
        }

        // 3. Newly discovered unpaired LAN agents (_tessel._tcp or port-probed TLS agents)
        var knownHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddKnownHostKey(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string clean = raw.Trim().TrimEnd('.');
            if (clean.Length == 0) return;
            knownHosts.Add(clean);
            if (clean.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && clean.Length > 6)
            {
                knownHosts.Add(clean[..^6]);
            }
        }

        foreach (SavedRemoteDevice s in _savedDevices)
        {
            AddKnownHostKey(s.Host);
            AddKnownHostKey(s.DisplayName);
        }

        foreach (DiscoveredAgent agent in _discoveredAgents)
        {
            AddKnownHostKey(agent.Host);
            AddKnownHostKey(agent.DisplayName);
            if (matchedDiscoveredIds.Contains(agent.AgentId)) continue;

            string agentSource = agent.AgentId.StartsWith("probed-", StringComparison.OrdinalIgnoreCase) ? "LAN" : "mDNS";
            var entry = new DeviceSelectorItemViewModel(
                DeviceSelectorEntryKind.DiscoveredLan,
                $"remote:{agent.AgentId}",
                agent.DisplayName,
                $"{agent.Host}:{agent.Port}  •  {agentSource}",
                agent.OsKind.ToUpperInvariant(),
                "NEW",
                isOpen: false,
                requiresPairing: true,
                host: agent.Host,
                port: agent.Port,
                discoveredAgent: agent);

            if (MatchesQuery(entry, q))
            {
                items.Add(entry);
            }
        }

        // 4. Merged SSH-installable hosts (~/.ssh/config, broadened mDNS, and on-demand LAN probes)
        foreach (DiscoveredLanHost lanHost in _discoveredLanHosts)
        {
            if (MatchesAnyKnownHost(lanHost, knownHosts))
            {
                continue;
            }

            string sourceLabel = string.IsNullOrWhiteSpace(lanHost.Source) ? "LAN" : lanHost.Source;
            string endpointPart = !string.IsNullOrWhiteSpace(lanHost.SshUsername)
                ? $"{lanHost.SshUsername}@{lanHost.Host}:{lanHost.SshPort}"
                : $"{lanHost.Host}:{lanHost.SshPort}";
            string subtitle = $"{endpointPart}  •  {sourceLabel}";

            var entry = new DeviceSelectorItemViewModel(
                DeviceSelectorEntryKind.DiscoveredLanSsh,
                $"ssh:{lanHost.Host}:{lanHost.SshPort}",
                lanHost.Hostname,
                subtitle,
                lanHost.OsHint.ToUpperInvariant(),
                "INSTALL",
                isOpen: false,
                requiresPairing: false,
                host: lanHost.Host,
                port: TesselWireConstants.DefaultPort,
                discoveredLanHost: lanHost,
                sshPort: lanHost.SshPort,
                sshUsername: lanHost.SshUsername,
                aliases: lanHost.Aliases);

            if (MatchesQuery(entry, q))
            {
                items.Add(entry);
            }
        }

        // 5. Inline manual host[:port] connect AND SSH install options (plus bare aliases & user@host[:port])
        if (RemoteEndpointHelpers.TryParseEndpoint(q, out string manualHost, out int manualPort))
        {
            bool exactSaved = _savedDevices.Any(s =>
                string.Equals(s.Host, manualHost, StringComparison.OrdinalIgnoreCase) && s.Port == manualPort);
            if (!exactSaved)
            {
                items.Add(new DeviceSelectorItemViewModel(
                    DeviceSelectorEntryKind.ManualEndpoint,
                    $"manual:{manualHost}:{manualPort}",
                    $"Connect to {manualHost}:{manualPort}...",
                    "Pair existing remote Tessel agent via TLS TOFU + token",
                    "MANUAL",
                    "PAIR",
                    isOpen: false,
                    requiresPairing: true,
                    host: manualHost,
                    port: manualPort));

                bool hasExactSshEntry = items.Any(i =>
                    i.Kind == DeviceSelectorEntryKind.DiscoveredLanSsh &&
                    string.Equals(i.Host, manualHost, StringComparison.OrdinalIgnoreCase));
                if (!hasExactSshEntry)
                {
                    items.Add(new DeviceSelectorItemViewModel(
                        DeviceSelectorEntryKind.ManualSshInstall,
                        $"ssh-manual:{manualHost}",
                        $"Install Tessel Agent on {manualHost} via SSH...",
                        "Deploy verified tessel-agent release over SSH & auto-pair",
                        "SSH",
                        "INSTALL",
                        isOpen: false,
                        requiresPairing: false,
                        host: manualHost,
                        port: manualPort,
                        sshPort: 22));
                }
            }
        }
        else if (NetworkDiscoveryHelpers.TryParseManualSshTarget(q, out ManualSshTarget sshTarget))
        {
            bool hasExplicitUserOrPort = !string.IsNullOrWhiteSpace(sshTarget.Username) || sshTarget.SshPort != 22;
            bool exactExistingMatch = !hasExplicitUserOrPort && items.Any(i =>
                i.Kind is DeviceSelectorEntryKind.SavedRemote or DeviceSelectorEntryKind.DiscoveredLanSsh &&
                (string.Equals(i.Host, sshTarget.Host, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(i.DisplayName, sshTarget.Host, StringComparison.OrdinalIgnoreCase) ||
                 i.Aliases.Any(a => string.Equals(a, sshTarget.Host, StringComparison.OrdinalIgnoreCase))));

            if (!exactExistingMatch)
            {
                string targetLabel = !string.IsNullOrWhiteSpace(sshTarget.Username)
                    ? $"{sshTarget.Username}@{sshTarget.Host}"
                    : sshTarget.Host;
                if (sshTarget.SshPort != 22)
                {
                    targetLabel = $"{targetLabel}:{sshTarget.SshPort}";
                }

                items.Add(new DeviceSelectorItemViewModel(
                    DeviceSelectorEntryKind.ManualSshInstall,
                    $"ssh-manual:{targetLabel}",
                    $"Install Tessel Agent on {targetLabel} via SSH...",
                    "Deploy verified tessel-agent release over SSH & auto-pair",
                    "SSH",
                    "INSTALL",
                    isOpen: false,
                    requiresPairing: false,
                    host: sshTarget.Host,
                    port: TesselWireConstants.DefaultPort,
                    sshPort: sshTarget.SshPort,
                    sshUsername: sshTarget.Username));
            }
        }

        _isRebuilding = true;
        try
        {
            string? prevSelectedId = SelectedItem?.DeviceId;
            FilteredItems.Clear();
            DeviceSelectorItemViewModel? preserved = null;
            foreach (DeviceSelectorItemViewModel item in items)
            {
                FilteredItems.Add(item);
                if (prevSelectedId is not null && item.DeviceId == prevSelectedId)
                {
                    preserved = item;
                }
            }

            SelectedItem = preserved ?? (FilteredItems.Count > 0 ? FilteredItems[0] : null);
        }
        finally
        {
            _isRebuilding = false;
        }
    }

    private static bool MatchesAnyKnownHost(DiscoveredLanHost lanHost, HashSet<string> knownHosts)
    {
        if (IsKnown(lanHost.Host, knownHosts) || IsKnown(lanHost.Hostname, knownHosts))
        {
            return true;
        }

        if (lanHost.Aliases is not null)
        {
            foreach (string alias in lanHost.Aliases)
            {
                if (IsKnown(alias, knownHosts))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsKnown(string? raw, HashSet<string> knownHosts)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string clean = raw.Trim().TrimEnd('.');
        if (knownHosts.Contains(clean)) return true;
        return clean.EndsWith(".local", StringComparison.OrdinalIgnoreCase) &&
               clean.Length > 6 &&
               knownHosts.Contains(clean[..^6]);
    }

    private static bool MatchesQuery(DeviceSelectorItemViewModel item, string query)
    {
        if (string.IsNullOrEmpty(query)) return true;
        return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.OsTag.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.DeviceId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.Aliases.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase));
    }
}
