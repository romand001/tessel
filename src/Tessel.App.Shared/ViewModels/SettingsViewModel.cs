using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Tessel.App.Services;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// Row ViewModel representing a single customizable shortcut in Settings → Shortcuts.
/// </summary>
public sealed class ShortcutRowViewModel : ObservableObject
{
    private string _chordDisplay;
    private bool _isCustom;
    private bool _isRecording;

    public ShortcutRowViewModel(CommandDefinition definition, ShortcutChord chord, bool isCustom)
    {
        CommandId = definition.Id;
        Title = definition.Title;
        Category = definition.Category;
        _chordDisplay = chord.IsEmpty ? "Unbound" : chord.FormatForWindows();
        _isCustom = isCustom;
    }

    public string CommandId { get; }
    public string Title { get; }
    public string Category { get; }

    public string ChordDisplay
    {
        get => _chordDisplay;
        set => SetProperty(ref _chordDisplay, value);
    }

    public bool IsCustom
    {
        get => _isCustom;
        set => SetProperty(ref _isCustom, value);
    }

    public bool IsRecording
    {
        get => _isRecording;
        set => SetProperty(ref _isRecording, value);
    }
}

/// <summary>
/// ViewModel backing the 6-tab left-rail Settings modal with instant live-apply and auto-save.
/// </summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _onPreferencesChanged;
    private readonly Action<int> _onCadenceChanged;
    private readonly Action<bool> _onAlwaysOnTopChanged;
    private readonly Action<bool> _onMinimizeToTrayChanged;
    private readonly Action _onResetAllSettings;
    private readonly Action<ShortcutMap> _onShortcutsChanged;
    private readonly IStartupRegistrationService _startupService;
    private readonly INotificationService _notificationService;
    private readonly IAppUpdateService _updateService;
    private readonly IAppLifecycleService _lifecycleService;
    private readonly ISensorServiceManager _sensorServiceManager;
    private readonly Func<string> _diagnosticsBuilder;
    private readonly string _settingsFilePath;

    private SettingsTabId _activeTab = SettingsTabId.General;
    private ShortcutMap _shortcutMap;
    private string _shortcutSearchText = string.Empty;
    private string? _recordingCommandId;
    private string _shortcutConflictWarning = string.Empty;
    private string _startupStatusMessage = string.Empty;
    private string _tileGuardMessage = string.Empty;

    // Windows Sensor Service status
    private SensorServiceState _sensorServiceState = SensorServiceState.NotSupported;
    private bool _isManagingSensorService;
    private string _sensorServiceFeedback = string.Empty;

    // Updates & About state
    private bool _isCheckingUpdates;
    private bool _isDownloadingUpdate;
    private double _downloadProgressFraction;
    private string _updateStatusText = "Click Check for Updates to query GitHub Releases.";
    private ReleaseUpdateInfo? _availableUpdate;

    public SettingsViewModel(
        AppSettings settings,
        ShortcutMap initialShortcutMap,
        string appVersion,
        string settingsFilePath,
        IStartupRegistrationService startupService,
        INotificationService notificationService,
        IAppUpdateService updateService,
        IAppLifecycleService lifecycleService,
        Func<string> diagnosticsBuilder,
        Action onPreferencesChanged,
        Action<int> onCadenceChanged,
        Action<bool> onAlwaysOnTopChanged,
        Action<bool> onMinimizeToTrayChanged,
        Action<ShortcutMap> onShortcutsChanged,
        Action onResetAllSettings,
        ISensorServiceManager? sensorServiceManager = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _shortcutMap = initialShortcutMap ?? ShortcutMap.CreateDefaults();
        AppVersion = string.IsNullOrWhiteSpace(appVersion) ? RemoteAgentDeployer.DefaultAppVersion : appVersion;
        _settingsFilePath = settingsFilePath ?? string.Empty;
        _startupService = startupService ?? throw new ArgumentNullException(nameof(startupService));
        _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _lifecycleService = lifecycleService ?? throw new ArgumentNullException(nameof(lifecycleService));
        _sensorServiceManager = sensorServiceManager ?? new NullSensorServiceManager();
        _diagnosticsBuilder = diagnosticsBuilder ?? (() => $"Tessel v{AppVersion}");
        _onPreferencesChanged = onPreferencesChanged ?? throw new ArgumentNullException(nameof(onPreferencesChanged));
        _onCadenceChanged = onCadenceChanged ?? throw new ArgumentNullException(nameof(onCadenceChanged));
        _onAlwaysOnTopChanged = onAlwaysOnTopChanged ?? throw new ArgumentNullException(nameof(onAlwaysOnTopChanged));
        _onMinimizeToTrayChanged = onMinimizeToTrayChanged ?? throw new ArgumentNullException(nameof(onMinimizeToTrayChanged));
        _onShortcutsChanged = onShortcutsChanged ?? throw new ArgumentNullException(nameof(onShortcutsChanged));
        _onResetAllSettings = onResetAllSettings ?? throw new ArgumentNullException(nameof(onResetAllSettings));

        _sensorServiceManager.StatusChanged += (_, _) => RefreshSensorServiceStatus();

        SelectTabCommand = new RelayCommand(param =>
        {
            if (param is SettingsTabId tab) SelectTab(tab);
            else if (param is string s && Enum.TryParse(s, ignoreCase: true, out SettingsTabId parsed)) SelectTab(parsed);
        });
        SetCadenceCommand = new RelayCommand(param =>
        {
            if (param is string s && int.TryParse(s, out int ms)) SamplingIntervalMs = ms;
            else if (param is int m) SamplingIntervalMs = m;
        });
        SetThemeCommand = new RelayCommand(param =>
        {
            if (param is ThemePresetId t) ThemeId = t;
            else if (param is string s && Enum.TryParse(s, ignoreCase: true, out ThemePresetId parsed)) ThemeId = parsed;
        });
        SetAccentCommand = new RelayCommand(param =>
        {
            if (param is AccentPresetId a) AccentId = a;
            else if (param is string s && Enum.TryParse(s, ignoreCase: true, out AccentPresetId parsed)) AccentId = parsed;
        });
        SetUiScaleCommand = new RelayCommand(param =>
        {
            if (param is UiScalePreset u) UiScale = u;
            else if (param is string s && Enum.TryParse(s, ignoreCase: true, out UiScalePreset parsed)) UiScale = parsed;
        });
        SetTempUnitCommand = new RelayCommand(param =>
        {
            if (param is string s && Enum.TryParse(s, ignoreCase: true, out TemperatureUnit parsed)) TemperatureUnit = parsed;
        });
        SetNetworkUnitCommand = new RelayCommand(param =>
        {
            if (param is string s && Enum.TryParse(s, ignoreCase: true, out NetworkUnit parsed)) NetworkUnit = parsed;
        });
        SetHistoryWindowCommand = new RelayCommand(param =>
        {
            if (param is string s && int.TryParse(s, out int sec)) HistoryWindowSeconds = sec;
            else if (param is int secInt) HistoryWindowSeconds = secInt;
        });
        SetCoreDisplayModeCommand = new RelayCommand(param =>
        {
            if (param is string s && Enum.TryParse(s, ignoreCase: true, out CoreDisplayMode parsed)) CoreDisplayMode = parsed;
        });
        SendTestNotificationCommand = new RelayCommand(SendTestNotification);
        BeginRecordShortcutCommand = new RelayCommand(param => { if (param is string id) BeginRecording(id); });
        UnbindShortcutCommand = new RelayCommand(param => { if (param is string id) UnbindCommand(id); });
        ResetShortcutCommand = new RelayCommand(param => { if (param is string id) ResetShortcut(id); });
        ResetAllShortcutsCommand = new RelayCommand(ResetAllShortcuts);
        ResetAllSettingsCommand = new RelayCommand(() =>
        {
            _onResetAllSettings();
            SyncFromSettings(_shortcutMap);
        });
        CheckForUpdatesCommand = new AsyncRelayCommand(() => CheckForUpdatesAsync());
        DownloadInstallUpdateCommand = new AsyncRelayCommand(() => DownloadAndInstallUpdateAsync());
        OpenReleasePageCommand = new RelayCommand(OpenReleasePage);
        RestartAppCommand = new RelayCommand(() => _lifecycleService.RestartApplication());
        OpenSettingsFolderCommand = new RelayCommand(() => _lifecycleService.OpenFolderInFileManager(_settingsFilePath));
        CopyDiagnosticsCommand = new RelayCommand(() => _lifecycleService.CopyTextToClipboard(_diagnosticsBuilder()));
        InstallOrStartSensorServiceCommand = new AsyncRelayCommand(() => InstallOrStartSensorServiceAsync());
        RestartElevatedCommand = new RelayCommand(() => _sensorServiceManager.RestartElevated());
    }

    public string AppVersion { get; }
    public string PlatformSummary => OperatingSystem.IsLinux()
        ? $"Linux ({RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()}) • .NET {Environment.Version}"
        : OperatingSystem.IsMacOS()
            ? $"macOS ({Environment.OSVersion.Version}) • .NET {Environment.Version}"
            : $"Windows ({Environment.OSVersion.Version}) • .NET {Environment.Version}";

    public ObservableCollection<ShortcutRowViewModel> ShortcutRows { get; } = new();

    public ICommand SelectTabCommand { get; }
    public ICommand SetCadenceCommand { get; }
    public ICommand SetThemeCommand { get; }
    public ICommand SetAccentCommand { get; }
    public ICommand SetUiScaleCommand { get; }
    public ICommand SetTempUnitCommand { get; }
    public ICommand SetNetworkUnitCommand { get; }
    public ICommand SetHistoryWindowCommand { get; }
    public ICommand SetCoreDisplayModeCommand { get; }
    public ICommand SendTestNotificationCommand { get; }
    public ICommand BeginRecordShortcutCommand { get; }
    public ICommand UnbindShortcutCommand { get; }
    public ICommand ResetShortcutCommand { get; }
    public ICommand ResetAllShortcutsCommand { get; }
    public ICommand ResetAllSettingsCommand { get; }
    public ICommand CheckForUpdatesCommand { get; }
    public ICommand DownloadInstallUpdateCommand { get; }
    public ICommand OpenReleasePageCommand { get; }
    public ICommand RestartAppCommand { get; }
    public ICommand OpenSettingsFolderCommand { get; }
    public ICommand CopyDiagnosticsCommand { get; }
    public ICommand InstallOrStartSensorServiceCommand { get; }
    public ICommand RestartElevatedCommand { get; }

    // ---- Windows Local Hardware Sensor Service ----
    public bool ShowSensorServiceSection => _sensorServiceManager.IsSupported;

    public SensorServiceState SensorServiceState
    {
        get => _sensorServiceState;
        private set
        {
            if (SetProperty(ref _sensorServiceState, value))
            {
                OnPropertyChanged(nameof(SensorServiceStatusText));
                OnPropertyChanged(nameof(CanInstallOrStartSensorService));
                OnPropertyChanged(nameof(InstallOrStartSensorServiceLabel));
                OnPropertyChanged(nameof(CanRestartElevated));
            }
        }
    }

    public bool IsManagingSensorService
    {
        get => _isManagingSensorService;
        private set
        {
            if (SetProperty(ref _isManagingSensorService, value))
            {
                OnPropertyChanged(nameof(CanInstallOrStartSensorService));
            }
        }
    }

    public string SensorServiceFeedback
    {
        get => _sensorServiceFeedback;
        private set
        {
            if (SetProperty(ref _sensorServiceFeedback, value))
            {
                OnPropertyChanged(nameof(HasSensorServiceFeedback));
            }
        }
    }

    public bool HasSensorServiceFeedback => !string.IsNullOrWhiteSpace(_sensorServiceFeedback);

    public string SensorServiceStatusText => _sensorServiceState switch
    {
        SensorServiceState.Running => "Running (Zero-UAC PawnIO)",
        SensorServiceState.ElevatedInProcess => "Elevated In-Process",
        SensorServiceState.Stopped => "Stopped",
        SensorServiceState.NotInstalled => "Not Installed",
        _ => "Unavailable"
    };

    public bool CanInstallOrStartSensorService =>
        _sensorServiceManager.IsSupported &&
        !_isManagingSensorService &&
        _sensorServiceState is SensorServiceState.NotInstalled or SensorServiceState.Stopped;

    public string InstallOrStartSensorServiceLabel =>
        _sensorServiceState == SensorServiceState.Stopped
            ? "Start Sensor Service"
            : "Install Sensor Service";

    public bool CanRestartElevated =>
        _sensorServiceManager.IsSupported &&
        _sensorServiceState is SensorServiceState.NotInstalled or SensorServiceState.Stopped;

    public void RefreshSensorServiceStatus()
    {
        if (!_sensorServiceManager.IsSupported)
        {
            SensorServiceState = SensorServiceState.NotSupported;
            return;
        }

        SensorServiceState = _sensorServiceManager.QueryState();
    }

    public async Task InstallOrStartSensorServiceAsync(CancellationToken ct = default)
    {
        if (!_sensorServiceManager.IsSupported || _isManagingSensorService) return;
        IsManagingSensorService = true;
        SensorServiceFeedback = "Configuring Tessel Sensor Service…";
        try
        {
            (bool ok, string msg) = await _sensorServiceManager.InstallOrStartAsync(ct);
            SensorServiceFeedback = msg;
            RefreshSensorServiceStatus();
        }
        finally
        {
            IsManagingSensorService = false;
        }
    }

    // ---- Tab Selection ----
    public SettingsTabId ActiveTab
    {
        get => _activeTab;
        set
        {
            if (SetProperty(ref _activeTab, value))
            {
                CancelRecording();
                if (value == SettingsTabId.Shortcuts && ShortcutRows.Count == 0)
                {
                    RebuildShortcutRows();
                }
                RaiseTabFlags();
            }
        }
    }

    public bool IsGeneralTab => _activeTab == SettingsTabId.General;
    public bool IsAppearanceTab => _activeTab == SettingsTabId.Appearance;
    public bool IsTelemetryTab => _activeTab == SettingsTabId.Telemetry;
    public bool IsNotificationsTab => _activeTab == SettingsTabId.Notifications;
    public bool IsShortcutsTab => _activeTab == SettingsTabId.Shortcuts;
    public bool IsUpdatesAboutTab => _activeTab == SettingsTabId.UpdatesAbout;

    public void SelectTab(SettingsTabId tab) => ActiveTab = tab;

    // ---- General ----
    public int SamplingIntervalMs
    {
        get => _settings.SamplingIntervalMs;
        set
        {
            int norm = AppSettings.NormalizeSamplingIntervalMs(value);
            if (_settings.SamplingIntervalMs != norm)
            {
                _settings.SamplingIntervalMs = norm;
                _onCadenceChanged(norm);
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsFastCadence));
                OnPropertyChanged(nameof(IsDefaultCadence));
                OnPropertyChanged(nameof(IsSlowCadence));
            }
        }
    }

    public bool IsFastCadence => _settings.SamplingIntervalMs == AppSettings.FastIntervalMs;
    public bool IsDefaultCadence => _settings.SamplingIntervalMs == AppSettings.DefaultIntervalMs;
    public bool IsSlowCadence => _settings.SamplingIntervalMs == AppSettings.SlowIntervalMs;

    public bool AlwaysOnTop
    {
        get => _settings.AlwaysOnTop;
        set
        {
            if (_settings.AlwaysOnTop != value)
            {
                _settings.AlwaysOnTop = value;
                _onAlwaysOnTopChanged(value);
                OnPropertyChanged();
            }
        }
    }

    public bool RestoreWorkspaceLayout
    {
        get => _settings.RestoreWorkspaceLayout;
        set
        {
            if (_settings.RestoreWorkspaceLayout != value)
            {
                _settings.RestoreWorkspaceLayout = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public bool LaunchOnStartup
    {
        get => _settings.LaunchOnStartup;
        set
        {
            if (_settings.LaunchOnStartup == value) return;
            if (_startupService.TrySetEnabled(value, out string? err))
            {
                _settings.LaunchOnStartup = value;
                StartupStatusMessage = OperatingSystem.IsLinux()
                    ? (value ? "XDG autostart entry enabled." : "XDG autostart entry removed.")
                    : OperatingSystem.IsMacOS()
                        ? (value ? "LaunchAgent startup enabled." : "LaunchAgent startup removed.")
                        : (value ? "Windows logon startup enabled." : "Windows logon startup removed.");
                _onPreferencesChanged();
            }
            else
            {
                StartupStatusMessage = err ?? "Failed to update startup registration.";
            }
            OnPropertyChanged();
        }
    }

    public string StartupStatusMessage
    {
        get => _startupStatusMessage;
        private set
        {
            if (SetProperty(ref _startupStatusMessage, value))
            {
                OnPropertyChanged(nameof(HasStartupStatusMessage));
            }
        }
    }

    public bool HasStartupStatusMessage => !string.IsNullOrWhiteSpace(_startupStatusMessage);

    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set
        {
            if (_settings.MinimizeToTray != value)
            {
                _settings.MinimizeToTray = value;
                _onMinimizeToTrayChanged(value);
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    // ---- Appearance ----
    public ThemePresetId ThemeId
    {
        get => _settings.ThemeId;
        set
        {
            if (_settings.ThemeId != value)
            {
                _settings.ThemeId = value;
                _onPreferencesChanged();
                RaiseAppearanceFlags();
            }
        }
    }

    public bool IsObsidianDark => _settings.ThemeId == ThemePresetId.ObsidianDark;
    public bool IsMidnightSlate => _settings.ThemeId == ThemePresetId.MidnightSlate;
    public bool IsDaylightLight => _settings.ThemeId == ThemePresetId.DaylightLight;
    public bool IsHighContrast => _settings.ThemeId == ThemePresetId.HighContrast;

    public AccentPresetId AccentId
    {
        get => _settings.AccentId;
        set
        {
            if (_settings.AccentId != value)
            {
                _settings.AccentId = value;
                _onPreferencesChanged();
                RaiseAppearanceFlags();
            }
        }
    }

    public bool IsAccentCyan => _settings.AccentId == AccentPresetId.Cyan;
    public bool IsAccentIndigo => _settings.AccentId == AccentPresetId.Indigo;
    public bool IsAccentEmerald => _settings.AccentId == AccentPresetId.Emerald;
    public bool IsAccentAmber => _settings.AccentId == AccentPresetId.Amber;
    public bool IsAccentRose => _settings.AccentId == AccentPresetId.Rose;

    public UiScalePreset UiScale
    {
        get => _settings.UiScale;
        set
        {
            if (_settings.UiScale != value)
            {
                _settings.UiScale = value;
                _onPreferencesChanged();
                RaiseAppearanceFlags();
            }
        }
    }

    public bool IsScaleCompact => _settings.UiScale == UiScalePreset.Compact;
    public bool IsScaleStandard => _settings.UiScale == UiScalePreset.Standard;
    public bool IsScaleComfortable => _settings.UiScale == UiScalePreset.Comfortable;

    public bool ShowSparklineFill
    {
        get => _settings.ShowSparklineFill;
        set
        {
            if (_settings.ShowSparklineFill != value)
            {
                _settings.ShowSparklineFill = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public bool ShowHeatmapGlow
    {
        get => _settings.ShowHeatmapGlow;
        set
        {
            if (_settings.ShowHeatmapGlow != value)
            {
                _settings.ShowHeatmapGlow = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    // ---- Telemetry & Units ----
    public TemperatureUnit TemperatureUnit
    {
        get => _settings.TemperatureUnit;
        set
        {
            if (_settings.TemperatureUnit != value)
            {
                _settings.TemperatureUnit = value;
                _onPreferencesChanged();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsCelsius));
                OnPropertyChanged(nameof(IsFahrenheit));
            }
        }
    }

    public bool IsCelsius => _settings.TemperatureUnit == TemperatureUnit.Celsius;
    public bool IsFahrenheit => _settings.TemperatureUnit == TemperatureUnit.Fahrenheit;

    public NetworkUnit NetworkUnit
    {
        get => _settings.NetworkUnit;
        set
        {
            if (_settings.NetworkUnit != value)
            {
                _settings.NetworkUnit = value;
                _onPreferencesChanged();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsNetworkBits));
                OnPropertyChanged(nameof(IsNetworkBytes));
            }
        }
    }

    public bool IsNetworkBits => _settings.NetworkUnit == NetworkUnit.BitsPerSecond;
    public bool IsNetworkBytes => _settings.NetworkUnit == NetworkUnit.BytesPerSecond;

    public int HistoryWindowSeconds
    {
        get => _settings.HistoryWindowSeconds;
        set
        {
            int norm = AppSettings.NormalizeHistoryWindowSeconds(value);
            if (_settings.HistoryWindowSeconds != norm)
            {
                _settings.HistoryWindowSeconds = norm;
                _onPreferencesChanged();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsHistory30s));
                OnPropertyChanged(nameof(IsHistory60s));
                OnPropertyChanged(nameof(IsHistory120s));
                OnPropertyChanged(nameof(IsHistory300s));
            }
        }
    }

    public bool IsHistory30s => _settings.HistoryWindowSeconds == 30;
    public bool IsHistory60s => _settings.HistoryWindowSeconds == 60;
    public bool IsHistory120s => _settings.HistoryWindowSeconds == 120;
    public bool IsHistory300s => _settings.HistoryWindowSeconds == 300;

    public CoreDisplayMode CoreDisplayMode
    {
        get => _settings.CoreDisplayMode;
        set
        {
            if (_settings.CoreDisplayMode != value)
            {
                _settings.CoreDisplayMode = value;
                _onPreferencesChanged();
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsPhysicalCores));
                OnPropertyChanged(nameof(IsLogicalThreads));
            }
        }
    }

    public bool IsPhysicalCores => _settings.CoreDisplayMode == CoreDisplayMode.Physical;
    public bool IsLogicalThreads => _settings.CoreDisplayMode == CoreDisplayMode.Logical;

    public double WarmTempC
    {
        get => _settings.WarmTempC;
        set => UpdateTempThresholds(value, _settings.HotTempC);
    }

    public double HotTempC
    {
        get => _settings.HotTempC;
        set => UpdateTempThresholds(_settings.WarmTempC, value);
    }

    public double WarmLoadPercent
    {
        get => _settings.WarmLoadPercent;
        set => UpdateLoadThresholds(value, _settings.HotLoadPercent);
    }

    public double HotLoadPercent
    {
        get => _settings.HotLoadPercent;
        set => UpdateLoadThresholds(_settings.WarmLoadPercent, value);
    }

    public bool ShowCpuTile
    {
        get => !IsTileHidden(DashboardTileId.Cpu);
        set => SetTileVisible(DashboardTileId.Cpu, value);
    }

    public bool ShowGpuTile
    {
        get => !IsTileHidden(DashboardTileId.Gpu);
        set => SetTileVisible(DashboardTileId.Gpu, value);
    }

    public bool ShowMemoryTile
    {
        get => !IsTileHidden(DashboardTileId.Memory);
        set => SetTileVisible(DashboardTileId.Memory, value);
    }

    public bool ShowThermalsPowerTile
    {
        get => !IsTileHidden(DashboardTileId.ThermalsPower);
        set => SetTileVisible(DashboardTileId.ThermalsPower, value);
    }

    public bool ShowStorageTile
    {
        get => !IsTileHidden(DashboardTileId.Storage);
        set => SetTileVisible(DashboardTileId.Storage, value);
    }

    public bool ShowNetworkTile
    {
        get => !IsTileHidden(DashboardTileId.Network);
        set => SetTileVisible(DashboardTileId.Network, value);
    }

    public bool ShowNpuTile
    {
        get => !IsTileHidden(DashboardTileId.Npu);
        set => SetTileVisible(DashboardTileId.Npu, value);
    }

    public string TileGuardMessage
    {
        get => _tileGuardMessage;
        private set
        {
            if (SetProperty(ref _tileGuardMessage, value))
            {
                OnPropertyChanged(nameof(HasTileGuardMessage));
            }
        }
    }

    public bool HasTileGuardMessage => !string.IsNullOrWhiteSpace(_tileGuardMessage);

    // ---- Notifications ----
    public bool NotificationsEnabled
    {
        get => _settings.NotificationsEnabled;
        set
        {
            if (_settings.NotificationsEnabled != value)
            {
                _settings.NotificationsEnabled = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public int NotificationCooldownSeconds
    {
        get => _settings.NotificationCooldownSeconds;
        set
        {
            int norm = AppSettings.NormalizeNotificationCooldownSeconds(value);
            if (_settings.NotificationCooldownSeconds != norm)
            {
                _settings.NotificationCooldownSeconds = norm;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public bool NotifyOnThermalAlert
    {
        get => _settings.NotifyOnThermalAlert;
        set
        {
            if (_settings.NotifyOnThermalAlert != value)
            {
                _settings.NotifyOnThermalAlert = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public double ThermalAlertTempC
    {
        get => _settings.ThermalAlertTempC;
        set
        {
            double norm = AppSettings.NormalizeThermalAlertTempC(value);
            if (Math.Abs(_settings.ThermalAlertTempC - norm) > 0.01)
            {
                _settings.ThermalAlertTempC = norm;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public bool NotifyOnRemoteDisconnect
    {
        get => _settings.NotifyOnRemoteDisconnect;
        set
        {
            if (_settings.NotifyOnRemoteDisconnect != value)
            {
                _settings.NotifyOnRemoteDisconnect = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public bool NotifyOnAppUpdate
    {
        get => _settings.NotifyOnAppUpdate;
        set
        {
            if (_settings.NotifyOnAppUpdate != value)
            {
                _settings.NotifyOnAppUpdate = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public void SendTestNotification()
    {
        _notificationService.Send(new AppNotification(
            NotificationCategory.Test,
            "Tessel Notifications Active",
            "OS-native notifications are working on this machine.",
            "test"));
    }

    // ---- Shortcuts ----
    public string ShortcutSearchText
    {
        get => _shortcutSearchText;
        set
        {
            if (SetProperty(ref _shortcutSearchText, value ?? string.Empty))
            {
                RebuildShortcutRows();
            }
        }
    }

    public bool IsRecordingShortcut => !string.IsNullOrEmpty(_recordingCommandId);
    public string? RecordingCommandId => _recordingCommandId;

    public string ShortcutConflictWarning
    {
        get => _shortcutConflictWarning;
        private set
        {
            if (SetProperty(ref _shortcutConflictWarning, value))
            {
                OnPropertyChanged(nameof(HasShortcutConflictWarning));
            }
        }
    }

    public bool HasShortcutConflictWarning => !string.IsNullOrWhiteSpace(_shortcutConflictWarning);

    public void BeginRecording(string commandId)
    {
        if (!CommandPaletteEngine.IsKnownCommand(commandId)) return;
        _recordingCommandId = commandId;
        ShortcutConflictWarning = string.Empty;
        UpdateRecordingFlags();
        OnPropertyChanged(nameof(IsRecordingShortcut));
        OnPropertyChanged(nameof(RecordingCommandId));
    }

    public void CancelRecording()
    {
        if (_recordingCommandId is null) return;
        _recordingCommandId = null;
        UpdateRecordingFlags();
        OnPropertyChanged(nameof(IsRecordingShortcut));
        OnPropertyChanged(nameof(RecordingCommandId));
    }

    public bool TryApplyRecordedChord(ShortcutChord chord)
    {
        if (string.IsNullOrEmpty(_recordingCommandId)) return false;

        string targetId = _recordingCommandId;
        string? conflictId = _shortcutMap.FindConflict(targetId, chord);
        if (conflictId is not null)
        {
            string conflictTitle = CommandPaletteEngine.TryGetCommand(conflictId, out CommandDefinition? def) && def is not null
                ? def.Title
                : conflictId;
            ShortcutConflictWarning = $"Shortcut {chord.FormatForWindows()} is already assigned to \"{conflictTitle}\".";
            return false;
        }

        _shortcutMap = _shortcutMap.WithBinding(targetId, chord);
        _settings.CustomShortcuts = _shortcutMap.ExportOverrides();
        _recordingCommandId = null;
        ShortcutConflictWarning = string.Empty;
        _onShortcutsChanged(_shortcutMap);
        _onPreferencesChanged();
        RebuildShortcutRows();
        OnPropertyChanged(nameof(IsRecordingShortcut));
        OnPropertyChanged(nameof(RecordingCommandId));
        return true;
    }

    public void UnbindCommand(string commandId)
    {
        if (!CommandPaletteEngine.IsKnownCommand(commandId)) return;
        _shortcutMap = _shortcutMap.WithBinding(commandId, ShortcutChord.Empty);
        _settings.CustomShortcuts = _shortcutMap.ExportOverrides();
        if (string.Equals(_recordingCommandId, commandId, StringComparison.Ordinal))
        {
            _recordingCommandId = null;
            OnPropertyChanged(nameof(IsRecordingShortcut));
            OnPropertyChanged(nameof(RecordingCommandId));
        }

        ShortcutConflictWarning = string.Empty;
        _onShortcutsChanged(_shortcutMap);
        _onPreferencesChanged();
        RebuildShortcutRows();
    }

    public void ResetShortcut(string commandId)
    {
        if (!CommandPaletteEngine.TryGetCommand(commandId, out CommandDefinition? def) || def is null) return;
        ShortcutChord.TryParse(def.DefaultShortcut, out ShortcutChord defChord);
        string? conflictId = _shortcutMap.FindConflict(commandId, defChord);
        if (conflictId is not null)
        {
            ShortcutConflictWarning = $"Cannot reset: default {defChord.FormatForWindows()} is bound to another command.";
            return;
        }

        _shortcutMap = _shortcutMap.ResetCommand(commandId);
        _settings.CustomShortcuts = _shortcutMap.ExportOverrides();
        ShortcutConflictWarning = string.Empty;
        _onShortcutsChanged(_shortcutMap);
        _onPreferencesChanged();
        RebuildShortcutRows();
    }

    public void ResetAllShortcuts()
    {
        _shortcutMap = ShortcutMap.CreateDefaults();
        _settings.CustomShortcuts = new Dictionary<string, string>(StringComparer.Ordinal);
        _recordingCommandId = null;
        ShortcutConflictWarning = string.Empty;
        _onShortcutsChanged(_shortcutMap);
        _onPreferencesChanged();
        RebuildShortcutRows();
        OnPropertyChanged(nameof(IsRecordingShortcut));
        OnPropertyChanged(nameof(RecordingCommandId));
    }

    // ---- Updates & About ----
    public bool AutoCheckUpdates
    {
        get => _settings.AutoCheckUpdates;
        set
        {
            if (_settings.AutoCheckUpdates != value)
            {
                _settings.AutoCheckUpdates = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public bool IncludePrereleases
    {
        get => _settings.IncludePrereleases;
        set
        {
            if (_settings.IncludePrereleases != value)
            {
                _settings.IncludePrereleases = value;
                _onPreferencesChanged();
                OnPropertyChanged();
            }
        }
    }

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        private set => SetProperty(ref _isCheckingUpdates, value);
    }

    public bool IsDownloadingUpdate
    {
        get => _isDownloadingUpdate;
        private set => SetProperty(ref _isDownloadingUpdate, value);
    }

    public double DownloadProgressFraction
    {
        get => _downloadProgressFraction;
        private set => SetProperty(ref _downloadProgressFraction, value);
    }

    public string UpdateStatusText
    {
        get => _updateStatusText;
        private set => SetProperty(ref _updateStatusText, value);
    }

    public ReleaseUpdateInfo? AvailableUpdate
    {
        get => _availableUpdate;
        private set
        {
            if (SetProperty(ref _availableUpdate, value))
            {
                OnPropertyChanged(nameof(CanDownloadUpdate));
                OnPropertyChanged(nameof(HasReleaseNotes));
                OnPropertyChanged(nameof(ReleaseNotesPreview));
            }
        }
    }

    public bool CanDownloadUpdate => _availableUpdate is { IsUpdateAvailable: true, AssetDownloadUrl: not null, ChecksumsDownloadUrl: not null } && !_isDownloadingUpdate;
    public bool HasReleaseNotes => _availableUpdate is not null && !string.IsNullOrWhiteSpace(_availableUpdate.ReleaseNotes);
    public string ReleaseNotesPreview => _availableUpdate?.ReleaseNotes ?? string.Empty;

    public async Task<ReleaseUpdateInfo?> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        if (IsCheckingUpdates) return _availableUpdate;
        IsCheckingUpdates = true;
        UpdateStatusText = "Checking GitHub Releases…";
        try
        {
            ReleaseUpdateInfo info = await _updateService.CheckForUpdatesAsync(AppVersion, IncludePrereleases, ct);
            AvailableUpdate = info;
            UpdateStatusText = info.IsUpdateAvailable
                ? $"Update available: {info.TagName} (current v{info.CurrentVersion})."
                : $"You are up to date (v{info.CurrentVersion}).";
            return info;
        }
        catch (Exception ex)
        {
            UpdateStatusText = $"Update check failed: {ex.Message}";
            return null;
        }
        finally
        {
            IsCheckingUpdates = false;
            OnPropertyChanged(nameof(CanDownloadUpdate));
        }
    }

    public async Task<UpdateInstallResult?> DownloadAndInstallUpdateAsync(CancellationToken ct = default)
    {
        if (_availableUpdate is null || !_availableUpdate.IsUpdateAvailable || IsDownloadingUpdate)
        {
            return null;
        }

        IsDownloadingUpdate = true;
        DownloadProgressFraction = 0.0;
        OnPropertyChanged(nameof(CanDownloadUpdate));

        var progress = new Progress<UpdateDownloadProgress>(p =>
        {
            UpdateStatusText = p.Stage;
            DownloadProgressFraction = p.Fraction;
        });

        try
        {
            UpdateInstallResult result = await _updateService.DownloadVerifyAndLaunchAsync(_availableUpdate, progress, ct);
            UpdateStatusText = result.Message;
            return result;
        }
        finally
        {
            IsDownloadingUpdate = false;
            OnPropertyChanged(nameof(CanDownloadUpdate));
        }
    }

    public void OpenReleasePage()
    {
        string url = _availableUpdate?.ReleasePageUrl ?? $"https://github.com/{ReleaseUpdateEvaluator.DefaultRepository}/releases";
        _lifecycleService.OpenUrlInBrowser(url);
    }

    /// <summary>
    /// Refreshes all bound Settings properties when preferences change externally (e.g., via Command Palette or Reset).
    /// </summary>
    public void SyncFromSettings(ShortcutMap currentShortcuts)
    {
        _shortcutMap = currentShortcuts ?? ShortcutMap.CreateDefaults();
        RaiseTabFlags();
        RaiseAppearanceFlags();
        OnPropertyChanged(nameof(SamplingIntervalMs));
        OnPropertyChanged(nameof(IsFastCadence));
        OnPropertyChanged(nameof(IsDefaultCadence));
        OnPropertyChanged(nameof(IsSlowCadence));
        OnPropertyChanged(nameof(AlwaysOnTop));
        OnPropertyChanged(nameof(RestoreWorkspaceLayout));
        OnPropertyChanged(nameof(LaunchOnStartup));
        OnPropertyChanged(nameof(MinimizeToTray));
        OnPropertyChanged(nameof(ShowSparklineFill));
        OnPropertyChanged(nameof(ShowHeatmapGlow));
        OnPropertyChanged(nameof(TemperatureUnit));
        OnPropertyChanged(nameof(IsCelsius));
        OnPropertyChanged(nameof(IsFahrenheit));
        OnPropertyChanged(nameof(NetworkUnit));
        OnPropertyChanged(nameof(IsNetworkBits));
        OnPropertyChanged(nameof(IsNetworkBytes));
        OnPropertyChanged(nameof(HistoryWindowSeconds));
        OnPropertyChanged(nameof(IsHistory30s));
        OnPropertyChanged(nameof(IsHistory60s));
        OnPropertyChanged(nameof(IsHistory120s));
        OnPropertyChanged(nameof(IsHistory300s));
        OnPropertyChanged(nameof(CoreDisplayMode));
        OnPropertyChanged(nameof(IsPhysicalCores));
        OnPropertyChanged(nameof(IsLogicalThreads));
        OnPropertyChanged(nameof(WarmTempC));
        OnPropertyChanged(nameof(HotTempC));
        OnPropertyChanged(nameof(WarmLoadPercent));
        OnPropertyChanged(nameof(HotLoadPercent));
        RaiseTileVisibilityFlags();
        OnPropertyChanged(nameof(NotificationsEnabled));
        OnPropertyChanged(nameof(NotificationCooldownSeconds));
        OnPropertyChanged(nameof(NotifyOnThermalAlert));
        OnPropertyChanged(nameof(ThermalAlertTempC));
        OnPropertyChanged(nameof(NotifyOnRemoteDisconnect));
        OnPropertyChanged(nameof(NotifyOnAppUpdate));
        OnPropertyChanged(nameof(AutoCheckUpdates));
        OnPropertyChanged(nameof(IncludePrereleases));
        RefreshSensorServiceStatus();
        RebuildShortcutRows();
    }

    private void UpdateTempThresholds(double warm, double hot)
    {
        (double w, double h) = AppSettings.NormalizeThresholdPair(
            warm, hot, 30.0, 115.0, ThermalThresholdClassifier.WarmTempC, ThermalThresholdClassifier.HotTempC);
        _settings.WarmTempC = w;
        _settings.HotTempC = h;
        _onPreferencesChanged();
        OnPropertyChanged(nameof(WarmTempC));
        OnPropertyChanged(nameof(HotTempC));
    }

    private void UpdateLoadThresholds(double warm, double hot)
    {
        (double w, double h) = AppSettings.NormalizeThresholdPair(
            warm, hot, 10.0, 100.0, ThermalThresholdClassifier.WarmLoadPercent, ThermalThresholdClassifier.HotLoadPercent);
        _settings.WarmLoadPercent = w;
        _settings.HotLoadPercent = h;
        _onPreferencesChanged();
        OnPropertyChanged(nameof(WarmLoadPercent));
        OnPropertyChanged(nameof(HotLoadPercent));
    }

    private bool IsTileHidden(DashboardTileId tile) => _settings.HiddenTiles.Contains(tile);

    private void SetTileVisible(DashboardTileId tile, bool visible)
    {
        var nextHidden = new HashSet<DashboardTileId>(_settings.HiddenTiles);
        if (visible)
        {
            nextHidden.Remove(tile);
            TileGuardMessage = string.Empty;
        }
        else
        {
            nextHidden.Add(tile);
            // Enforce at least 1 core non-NPU tile remains visible
            int remainingCore = AppSettings.CoreNonNpuTiles.Count(t => !nextHidden.Contains(t));
            if (remainingCore == 0)
            {
                TileGuardMessage = "At least one core dashboard tile must remain visible.";
                RaiseTileVisibilityFlags();
                return;
            }
            TileGuardMessage = string.Empty;
        }

        _settings.HiddenTiles = AppSettings.NormalizeHiddenTiles(nextHidden);
        _onPreferencesChanged();
        RaiseTileVisibilityFlags();
    }

    private void RebuildShortcutRows()
    {
        string filter = _shortcutSearchText.Trim().ToLowerInvariant();
        ShortcutRows.Clear();

        foreach (CommandDefinition cmd in CommandPaletteEngine.Catalog)
        {
            if (!cmd.AllowShortcut) continue;

            if (filter.Length > 0 &&
                !cmd.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !cmd.Category.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !cmd.Keywords.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ShortcutChord active = _shortcutMap.GetChord(cmd.Id);
            ShortcutChord.TryParse(cmd.DefaultShortcut, out ShortcutChord def);
            var row = new ShortcutRowViewModel(cmd, active, active != def)
            {
                IsRecording = string.Equals(_recordingCommandId, cmd.Id, StringComparison.Ordinal)
            };
            ShortcutRows.Add(row);
        }
    }

    private void UpdateRecordingFlags()
    {
        foreach (ShortcutRowViewModel row in ShortcutRows)
        {
            row.IsRecording = string.Equals(_recordingCommandId, row.CommandId, StringComparison.Ordinal);
        }
    }

    private void RaiseTabFlags()
    {
        OnPropertyChanged(nameof(IsGeneralTab));
        OnPropertyChanged(nameof(IsAppearanceTab));
        OnPropertyChanged(nameof(IsTelemetryTab));
        OnPropertyChanged(nameof(IsNotificationsTab));
        OnPropertyChanged(nameof(IsShortcutsTab));
        OnPropertyChanged(nameof(IsUpdatesAboutTab));
    }

    private void RaiseAppearanceFlags()
    {
        OnPropertyChanged(nameof(ThemeId));
        OnPropertyChanged(nameof(IsObsidianDark));
        OnPropertyChanged(nameof(IsMidnightSlate));
        OnPropertyChanged(nameof(IsDaylightLight));
        OnPropertyChanged(nameof(IsHighContrast));
        OnPropertyChanged(nameof(AccentId));
        OnPropertyChanged(nameof(IsAccentCyan));
        OnPropertyChanged(nameof(IsAccentIndigo));
        OnPropertyChanged(nameof(IsAccentEmerald));
        OnPropertyChanged(nameof(IsAccentAmber));
        OnPropertyChanged(nameof(IsAccentRose));
        OnPropertyChanged(nameof(UiScale));
        OnPropertyChanged(nameof(IsScaleCompact));
        OnPropertyChanged(nameof(IsScaleStandard));
        OnPropertyChanged(nameof(IsScaleComfortable));
    }

    private void RaiseTileVisibilityFlags()
    {
        OnPropertyChanged(nameof(ShowCpuTile));
        OnPropertyChanged(nameof(ShowGpuTile));
        OnPropertyChanged(nameof(ShowMemoryTile));
        OnPropertyChanged(nameof(ShowThermalsPowerTile));
        OnPropertyChanged(nameof(ShowStorageTile));
        OnPropertyChanged(nameof(ShowNetworkTile));
        OnPropertyChanged(nameof(ShowNpuTile));
    }
}
