using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;

namespace Tessel.App;

/// <summary>
/// Frameless Obsidian Telemetry main window with minimalist 32px pressable TESSEL dropdown titlebar,
/// adaptive single- or multi-pane split-tree workspace, Command Palette, 6-tab Settings modal,
/// customizable global keyboard routing, Close-to-Tray lifecycle, and virtual-screen-clamped geometry persistence.
/// </summary>
public partial class MainWindow : Window
{
    private readonly WorkspaceViewModel _workspace;
    private readonly DashboardViewModel _viewModel;
    private readonly bool _ownsWorkspace;
    private Rect _lastNormalBounds;

    public MainWindow()
        : this(CreateDefaultWorkspace(), ownsWorkspace: true)
    {
    }

    public MainWindow(DashboardViewModel viewModel)
        : this(CreateSingleDeviceWrapper(viewModel), ownsWorkspace: true)
    {
    }

    public MainWindow(WorkspaceViewModel workspace)
        : this(workspace, ownsWorkspace: false)
    {
    }

    private MainWindow(WorkspaceViewModel workspace, bool ownsWorkspace)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _viewModel = workspace.LocalDashboard;
        _ownsWorkspace = ownsWorkspace;

        EnsureThemeLoaded();
        ThemeManager.Apply(_workspace.Settings.ThemeId, _workspace.Settings.AccentId, Resources);
        InitializeComponent();

        DataContext = _workspace;
        _workspace.PropertyChanged += OnWorkspacePropertyChanged;
        _workspace.ThemeApplied += OnWorkspaceThemeApplied;
        _workspace.ShowWindowRequested += OnWorkspaceShowWindowRequested;
        _workspace.ResetWindowBoundsRequested += OnWorkspaceResetWindowBoundsRequested;

        // Restore saved bounds clamped safely to current virtual desktop
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowBounds clamped = WindowBoundsClamper.Clamp(
            _workspace.Settings.WindowLeft,
            _workspace.Settings.WindowTop,
            _workspace.Settings.WindowWidth,
            _workspace.Settings.WindowHeight,
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);

        Left = clamped.Left;
        Top = clamped.Top;
        Width = clamped.Width;
        Height = clamped.Height;
        _lastNormalBounds = new Rect(clamped.Left, clamped.Top, clamped.Width, clamped.Height);

        Topmost = _workspace.AlwaysOnTop;
        _workspace.UpdateWindowViewportSize(clamped.Width, Math.Max(1.0, clamped.Height - 34.0));

        LocationChanged += OnWindowBoundsChanged;
        SizeChanged += OnWindowSizeChanged;
        Closing += OnWindowClosing;

        DeviceSelectorOverlay.ItemActivated += OnDeviceSelectorItemActivated;
        DeviceSelectorOverlay.ConfirmPairingRequested += OnDeviceSelectorConfirmPairing;
        DeviceSelectorOverlay.ConfirmDeployRequested += OnDeviceSelectorConfirmDeploy;
        DeviceSelectorOverlay.CancelDeployRequested += OnDeviceSelectorCancelDeploy;
        DeviceSelectorOverlay.ForgetDeviceRequested += OnDeviceSelectorForgetDevice;
        DeviceSelectorOverlay.RepairDeviceRequested += OnDeviceSelectorRepairDevice;
        DeviceSelectorOverlay.UpdateDeviceRequested += OnDeviceSelectorUpdateDevice;
        DeviceSelectorOverlay.ScanLanRequested += OnDeviceSelectorScanLan;
        DeviceSelectorOverlay.CloseRequested += OnModalCloseRequested;
        ProcessPickerOverlay.ProcessSelected += OnPickerProcessSelected;
        ProcessPickerOverlay.CloseRequested += OnModalCloseRequested;
        ProcessDetailOverlay.CloseRequested += OnModalCloseRequested;
        CommandPaletteOverlay.CommandActivated += OnCommandPaletteActivated;
        CommandPaletteOverlay.CloseRequested += OnModalCloseRequested;
        SettingsOverlay.CloseRequested += OnModalCloseRequested;
    }

    public DashboardViewModel ViewModel => _viewModel;
    public WorkspaceViewModel Workspace => _workspace;

    private void EnsureThemeLoaded()
    {
        if (TryFindResource("CanvasBrush") is null)
        {
            Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/Tessel;component/Themes/ObsidianTheme.xaml", UriKind.Absolute)
            });
        }
    }

    private static WorkspaceViewModel CreateDefaultWorkspace()
    {
        var telemetry = new CompositeTelemetryProvider();
        var processes = new ProcessTelemetryProvider();
        var settings = new SettingsStore();
        var dashboard = new DashboardViewModel(telemetry, processes, settings, autoStartPolling: true);
        var trayAndNotif = new WindowsTrayAndNotificationService();
        return new WorkspaceViewModel(
            dashboard,
            processes,
            settings,
            new DpapiCredentialStore(),
            new UdpMdnsDiscoveryService(),
            new DefaultRemoteAgentClientFactory(),
            ownsLocalDashboard: true,
            startDiscovery: true,
            restoreSavedLayout: true,
            appVersion: App.ResolveAppVersion(),
            notificationService: trayAndNotif,
            startupService: new WindowsStartupRegistrationService(),
            trayIconService: trayAndNotif,
            updateService: new GitHubReleaseUpdateService(),
            lifecycleService: new WindowsAppLifecycleService(),
            settingsFilePath: settings.FilePath,
            checkUpdatesOnStart: true);
    }

    private static WorkspaceViewModel CreateSingleDeviceWrapper(DashboardViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        return new WorkspaceViewModel(
            viewModel,
            viewModel.ProcessProvider,
            new DelegateSettingsStore(viewModel.Settings),
            new InMemoryCredentialStore(),
            new NullDeviceDiscoveryService(),
            new DefaultRemoteAgentClientFactory(),
            ownsLocalDashboard: false,
            startDiscovery: false,
            restoreSavedLayout: false);
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceViewModel.AlwaysOnTop))
        {
            Topmost = _workspace.AlwaysOnTop;
        }
    }

    private void OnWorkspaceThemeApplied(object? sender, ResolvedThemePalette palette)
    {
        ThemeManager.ApplyToDictionary(Resources, palette);
    }

    private void OnWorkspaceShowWindowRequested(object? sender, EventArgs e)
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Focus();
    }

    private void OnWorkspaceResetWindowBoundsRequested(object? sender, EventArgs e)
    {
        WindowState = WindowState.Normal;
        WindowBounds centered = WindowBoundsClamper.Clamp(
            null,
            null,
            1240.0,
            780.0,
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);
        Left = centered.Left;
        Top = centered.Top;
        Width = centered.Width;
        Height = centered.Height;
        _lastNormalBounds = new Rect(centered.Left, centered.Top, centered.Width, centered.Height);
        _workspace.SaveWindowBounds(centered.Left, centered.Top, centered.Width, centered.Height);
    }

    private void OnWindowBoundsChanged(object? sender, EventArgs e)
    {
        CaptureNormalBounds();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        CaptureNormalBounds();
        _workspace.UpdateWindowViewportSize(e.NewSize.Width, Math.Max(1.0, e.NewSize.Height - 34.0));
    }

    private void CaptureNormalBounds()
    {
        if (WindowState == WindowState.Normal &&
            double.IsFinite(Left) && double.IsFinite(Top) &&
            ActualWidth >= MinWidth && ActualHeight >= MinHeight)
        {
            _lastNormalBounds = new Rect(Left, Top, ActualWidth, ActualHeight);
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        Rect boundsToSave = _lastNormalBounds;

        if (WindowState == WindowState.Normal &&
            double.IsFinite(Left) && double.IsFinite(Top) &&
            Width >= MinWidth && Height >= MinHeight)
        {
            boundsToSave = new Rect(Left, Top, Width, Height);
        }
        else if (WindowState == WindowState.Maximized &&
                 RestoreBounds != Rect.Empty &&
                 double.IsFinite(RestoreBounds.Left) &&
                 double.IsFinite(RestoreBounds.Top) &&
                 RestoreBounds.Width >= MinWidth &&
                 RestoreBounds.Height >= MinHeight)
        {
            boundsToSave = RestoreBounds;
        }

        _workspace.SaveWindowBounds(boundsToSave.Left, boundsToSave.Top, boundsToSave.Width, boundsToSave.Height);

        // When Minimize-to-Tray is enabled, clicking Close hides Tessel to the tray unless an explicit Quit was requested
        if (_workspace.Settings.MinimizeToTray && !_workspace.IsExplicitQuitRequested)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        _workspace.ThemeApplied -= OnWorkspaceThemeApplied;
        _workspace.ShowWindowRequested -= OnWorkspaceShowWindowRequested;
        _workspace.ResetWindowBoundsRequested -= OnWorkspaceResetWindowBoundsRequested;

        if (_ownsWorkspace)
        {
            _workspace.Dispose();
        }
    }

    private async void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        // While Settings -> Shortcuts is actively recording a keybinding, delegate directly so non-focusable buttons still capture keys
        if (_workspace.IsSettingsOpen && _workspace.SettingsModal.IsRecordingShortcut)
        {
            SettingsOverlay.HandleRecordingKeyDown(e);
            return;
        }

        // Check global high-priority commands that work even when another modal is open
        if (SettingsModal.TryBuildChordFromWpfKey(modifiers, actualKey, out ShortcutChord chord))
        {
            string? matchedId = _workspace.ShortcutMap.MatchCommand(chord);
            if (matchedId is CommandIds.OpenCommandPalette or CommandIds.OpenSettings or CommandIds.ToggleAlwaysOnTop or CommandIds.OpenDeviceSelector or CommandIds.OpenProcessPicker)
            {
                e.Handled = true;
                TesselMenuPopup.IsOpen = false;
                await _workspace.ExecuteCommandAsync(matchedId);
                FocusActiveModalInput();
                return;
            }
        }

        // Modal dismissal takes strict priority over pane shortcuts
        if (_workspace.IsAnyModalOpen)
        {
            bool isCloseChord = actualKey == Key.Escape ||
                                (SettingsModal.TryBuildChordFromWpfKey(modifiers, actualKey, out ShortcutChord closeChord) &&
                                 _workspace.ShortcutMap.MatchCommand(closeChord) == CommandIds.ClosePane);

            if (isCloseChord)
            {
                e.Handled = true;
                _workspace.CloseActiveModal();
                FocusActiveModalInput();
            }
            return;
        }

        // No modal open: dispatch any bound customizable shortcut
        if (SettingsModal.TryBuildChordFromWpfKey(modifiers, actualKey, out ShortcutChord workspaceChord))
        {
            string? commandId = _workspace.ShortcutMap.MatchCommand(workspaceChord);
            if (commandId is not null)
            {
                e.Handled = true;
                await _workspace.ExecuteCommandAsync(commandId);
                FocusActiveModalInput();
            }
        }
    }

    private void FocusActiveModalInput()
    {
        if (_workspace.IsCommandPaletteOpen)
        {
            CommandPaletteOverlay.FocusSearchInput();
        }
        else if (_workspace.IsDeviceSelectorOpen)
        {
            DeviceSelectorOverlay.FocusInput();
        }
        else if (_workspace.IsPickerOpen)
        {
            ProcessPickerOverlay.FocusSearchInput();
        }
        else if (!_workspace.IsAnyModalOpen)
        {
            Focus();
        }
    }

    // ---- Top-Left TESSEL Dropdown Menu Handlers ----

    private void OnTesselMenuButtonClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = !TesselMenuPopup.IsOpen;
    }

    private void OnMenuCommandPaletteClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.OpenCommandPalette();
        CommandPaletteOverlay.FocusSearchInput();
    }

    private void OnMenuSettingsClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.OpenSettings(SettingsTabId.General);
    }

    private void OnMenuDevicesClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.OpenDeviceSelector();
        DeviceSelectorOverlay.FocusInput();
    }

    private async void OnMenuProcessesClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.OpenProcessPickerAsync();
        ProcessPickerOverlay.FocusSearchInput();
    }

    private void OnMenuAlwaysOnTopClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.ToggleAlwaysOnTop();
    }

    private void OnMenuCadenceClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } &&
            int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms))
        {
            _workspace.SetSamplingInterval(ms);
        }
        TesselMenuPopup.IsOpen = false;
    }

    private async void OnMenuCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.ExecuteCommandAsync(CommandIds.CheckForUpdates);
    }

    private async void OnMenuRestartClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.ExecuteCommandAsync(CommandIds.RestartApp);
    }

    private async void OnMenuQuitClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.ExecuteCommandAsync(CommandIds.QuitApp);
    }

    private async void OnCommandPaletteActivated(object? sender, string commandId)
    {
        _workspace.CloseActiveModal();
        await _workspace.ExecuteCommandAsync(commandId, recordMru: true);
        FocusActiveModalInput();
    }

    private async void OnDeviceSelectorItemActivated(object? sender, (DeviceSelectorItemViewModel Item, bool InvertAxis) args)
    {
        await _workspace.ActivateDeviceSelectorItemAsync(args.Item, args.InvertAxis);
        FocusActiveModalInput();
    }

    private async void OnDeviceSelectorConfirmPairing(object? sender, EventArgs e)
    {
        bool ok = await _workspace.ConfirmInlinePairingAsync();
        if (ok) Focus();
        else DeviceSelectorOverlay.FocusInput();
    }

    private async void OnDeviceSelectorConfirmDeploy(object? sender, EventArgs e)
    {
        bool ok = await _workspace.ConfirmSshDeployAsync();
        if (ok && !_workspace.IsDeviceSelectorOpen) Focus();
        else DeviceSelectorOverlay.FocusInput();
    }

    private void OnDeviceSelectorCancelDeploy(object? sender, EventArgs e)
    {
        _workspace.CancelSshDeploy();
    }

    private void OnDeviceSelectorForgetDevice(object? sender, string deviceId)
    {
        _workspace.ForgetSavedRemoteDevice(deviceId);
        DeviceSelectorOverlay.FocusInput();
    }

    private async void OnDeviceSelectorRepairDevice(object? sender, string deviceId)
    {
        await _workspace.BeginRepairSavedDeviceAsync(deviceId);
        DeviceSelectorOverlay.FocusInput();
    }

    private void OnDeviceSelectorUpdateDevice(object? sender, string deviceId)
    {
        _workspace.OpenSshUpdateForDevice(deviceId);
        DeviceSelectorOverlay.FocusInput();
    }

    private async void OnDeviceSelectorScanLan(object? sender, EventArgs e)
    {
        await _workspace.ScanLanAsync();
        DeviceSelectorOverlay.FocusInput();
    }

    private async void OnPickerProcessSelected(object? sender, int pid)
    {
        await _workspace.OpenProcessDetailAsync(pid);
    }

    private void OnModalCloseRequested(object? sender, EventArgs e)
    {
        _workspace.CloseActiveModal();
        FocusActiveModalInput();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private sealed class DelegateSettingsStore(AppSettings settings) : ISettingsStore
    {
        public AppSettings Load() => settings;
        public void Save(AppSettings _) { }
    }
}
