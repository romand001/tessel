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
    ManualEndpoint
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
        DiscoveredAgent? discoveredAgent = null)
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
}

/// <summary>
/// ViewModel for the Ctrl+N Device Selector and inline TOFU SHA-256 certificate + token pairing modal.
/// </summary>
public sealed class DeviceSelectorViewModel : ObservableObject
{
    private string _searchQuery = string.Empty;
    private DeviceSelectorItemViewModel? _selectedItem;
    private bool _isPairingMode;
    private bool _isProbingOrPairing;
    private bool _pendingInvertAxis;
    private string _pairingHost = string.Empty;
    private int _pairingPort = TesselWireConstants.DefaultPort;
    private string _pairingDisplayName = string.Empty;
    private string _pairingOsKind = string.Empty;
    private string _pairingFingerprintSha256 = string.Empty;
    private string _pairingTokenInput = string.Empty;
    private string _pairingError = string.Empty;

    private IReadOnlyList<SavedRemoteDevice> _savedDevices = Array.Empty<SavedRemoteDevice>();
    private IReadOnlyList<DiscoveredAgent> _discoveredAgents = Array.Empty<DiscoveredAgent>();
    private HashSet<string> _openDeviceIds = new(StringComparer.Ordinal);
    private HashSet<string> _connectedDeviceIds = new(StringComparer.Ordinal);

    public DeviceSelectorViewModel()
    {
        FilteredItems = new ObservableCollection<DeviceSelectorItemViewModel>();
    }

    public ObservableCollection<DeviceSelectorItemViewModel> FilteredItems { get; }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value ?? string.Empty))
            {
                RebuildList();
            }
        }
    }

    public DeviceSelectorItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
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

    public bool IsListMode => !_isPairingMode;

    public bool IsProbingOrPairing
    {
        get => _isProbingOrPairing;
        set => SetProperty(ref _isProbingOrPairing, value);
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
    /// Refreshes the selector's backing inventory of saved devices, discovered LAN agents, and open panes.
    /// </summary>
    public void UpdateInventory(
        IReadOnlyList<SavedRemoteDevice> savedDevices,
        IReadOnlyList<DiscoveredAgent> discoveredAgents,
        IEnumerable<string> openDeviceIds,
        IEnumerable<string> connectedDeviceIds)
    {
        _savedDevices = savedDevices ?? Array.Empty<SavedRemoteDevice>();
        _discoveredAgents = discoveredAgents ?? Array.Empty<DiscoveredAgent>();
        _openDeviceIds = new HashSet<string>(openDeviceIds, StringComparer.Ordinal);
        _connectedDeviceIds = new HashSet<string>(connectedDeviceIds, StringComparer.Ordinal);
        RebuildList();
    }

    public void ResetForOpen()
    {
        IsPairingMode = false;
        IsProbingOrPairing = false;
        PendingInvertAxis = false;
        PairingError = string.Empty;
        PairingTokenInput = string.Empty;
        PairingFingerprintSha256 = string.Empty;
        SearchQuery = string.Empty;
        RebuildList();
    }

    public void BeginPairingStep(string host, int port, string displayName, string osKind, string fingerprintSha256, bool invertAxis)
    {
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
            string badge = isOpen
                ? (isConnected ? "OPEN" : "RECONNECTING")
                : (onlineViaMdns ? "ONLINE" : "SAVED");

            var entry = new DeviceSelectorItemViewModel(
                DeviceSelectorEntryKind.SavedRemote,
                saved.DeviceId,
                saved.DisplayName,
                $"{saved.Host}:{saved.Port}",
                (saved.OsKind ?? "REMOTE").ToUpperInvariant(),
                badge,
                isOpen,
                requiresPairing: false,
                host: saved.Host,
                port: saved.Port,
                savedDevice: saved);

            if (MatchesQuery(entry, q))
            {
                items.Add(entry);
            }
        }

        // 3. Newly discovered unpaired LAN agents
        foreach (DiscoveredAgent agent in _discoveredAgents)
        {
            if (matchedDiscoveredIds.Contains(agent.AgentId)) continue;

            var entry = new DeviceSelectorItemViewModel(
                DeviceSelectorEntryKind.DiscoveredLan,
                $"remote:{agent.AgentId}",
                agent.DisplayName,
                $"{agent.Host}:{agent.Port}  •  mDNS",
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

        // 4. Inline manual host[:port] connect option when search text parses as an endpoint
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
                    "Pair new remote Tessel agent via TLS 1.3 TOFU + token",
                    "MANUAL",
                    "PAIR",
                    isOpen: false,
                    requiresPairing: true,
                    host: manualHost,
                    port: manualPort));
            }
        }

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

    private static bool MatchesQuery(DeviceSelectorItemViewModel item, string query)
    {
        if (string.IsNullOrEmpty(query)) return true;
        return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.OsTag.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.DeviceId.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}
