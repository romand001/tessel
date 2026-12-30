using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;

namespace Tessel.App;

/// <summary>
/// Frameless Obsidian Telemetry main window with minimalist 32px pressable TESSEL dropdown titlebar,
/// adaptive single- or multi-pane split-tree workspace, lazy MiniStrip/menu/modal instantiation,
/// customizable global keyboard routing, single-instance instant wake, Close-to-Tray lifecycle,
/// and virtual-screen-clamped geometry persistence.
/// </summary>
public partial class MainWindow : Window
{
    private readonly WorkspaceViewModel _workspace;
    private readonly DashboardViewModel _viewModel;
    private readonly bool _ownsWorkspace;
    private Rect _lastNormalBounds;

    // Lazily materialized dashboard surfaces (MiniStripView deferred outside MiniStrip width)
    private BentoGridView? _bentoGridView;
    private MiniStripView? _miniStripView;

    // Lazily materialized TESSEL dropdown menu content
    private bool _menuPopupMaterialized;

    // Lazily materialized modal overlays (zero modal XAML instantiated at startup)
    private DeviceSelectorModal? _deviceSelectorOverlay;
    private ProcessPickerModal? _processPickerOverlay;
    private ProcessDetailModal? _processDetailOverlay;
    private CommandPaletteModal? _commandPaletteOverlay;
    private SettingsModal? _settingsOverlay;
    private CancellationTokenSource? _prewarmCts;
    private bool _prewarmScheduled;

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
        // Skip redundant startup resource writes when compiled ObsidianTheme.xaml already matches default ObsidianDark+Cyan
        if (!ThemeManager.IsCompiledDefault(_workspace.Settings.ThemeId, _workspace.Settings.AccentId) ||
            Application.Current is null)
        {
            ThemeManager.Apply(_workspace.Settings.ThemeId, _workspace.Settings.AccentId, Resources);
        }

        InitializeComponent();

        DataContext = _workspace;
        _workspace.PropertyChanged += OnWorkspacePropertyChanged;
        _workspace.ThemeApplied += OnWorkspaceThemeApplied;
        _workspace.ShowWindowRequested += OnWorkspaceShowWindowRequested;
        _workspace.ResetWindowBoundsRequested += OnWorkspaceResetWindowBoundsRequested;
        _viewModel.PropertyChanged += OnLocalDashboardPropertyChanged;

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
        SyncSingleLocalPaneView();

        LocationChanged += OnWindowBoundsChanged;
        SizeChanged += OnWindowSizeChanged;
        Closing += OnWindowClosing;

        SyncOpenModals();
    }

    public DashboardViewModel ViewModel => _viewModel;
    public WorkspaceViewModel Workspace => _workspace;

    // Lazy overlay accessors preserve test compatibility while keeping startup modal instantiation at zero
    internal DeviceSelectorModal DeviceSelectorOverlay => EnsureDeviceSelectorOverlay();
    internal ProcessPickerModal ProcessPickerOverlay => EnsureProcessPickerOverlay();
    internal ProcessDetailModal ProcessDetailOverlay => EnsureProcessDetailOverlay();
    internal CommandPaletteModal CommandPaletteOverlay => EnsureCommandPaletteOverlay();
    internal SettingsModal SettingsOverlay => EnsureSettingsOverlay();

    internal bool HasMaterializedMiniStrip => _miniStripView is not null;
    internal bool HasMaterializedMenuPopup => _menuPopupMaterialized;

    internal bool HasAnyMaterializedModal =>
        _deviceSelectorOverlay is not null ||
        _processPickerOverlay is not null ||
        _processDetailOverlay is not null ||
        _commandPaletteOverlay is not null ||
        _settingsOverlay is not null;

    internal bool AreAllModalsMaterialized =>
        _deviceSelectorOverlay is not null &&
        _processPickerOverlay is not null &&
        _processDetailOverlay is not null &&
        _commandPaletteOverlay is not null &&
        _settingsOverlay is not null;

    /// <summary>
    /// Restores, unhides (even from System Tray), and brings the window to foreground for instant single-instance wake.
    /// </summary>
    internal void RestoreAndActivate()
    {
        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        Topmost = true;
        Topmost = _workspace.AlwaysOnTop;
        Focus();
    }

    /// <summary>
    /// Pre-materializes all 5 hidden modal overlays one at a time on idle WPF dispatcher frames once the app
    /// is fully operational, eliminating first-open modal lag with zero startup impact.
    /// </summary>
    internal void ScheduleIdleModalPrewarm(int initialDelayMs = 1500, int stepDelayMs = 80)
    {
        if (_prewarmScheduled) return;
        _prewarmScheduled = true;

        var cts = new CancellationTokenSource();
        _prewarmCts = cts;
        CancellationToken ct = cts.Token;

        Action[] steps =
        [
            () => _ = EnsureCommandPaletteOverlay(),
            () => _ = EnsureSettingsOverlay(),
            () => _ = EnsureDeviceSelectorOverlay(),
            () => _ = EnsureProcessPickerOverlay(),
            () => _ = EnsureProcessDetailOverlay()
        ];

        _ = Task.Run(async () =>
        {
            try
            {
                if (initialDelayMs > 0)
                {
                    await Task.Delay(initialDelayMs, ct).ConfigureAwait(false);
                }

                foreach (Action step in steps)
                {
                    if (ct.IsCancellationRequested) return;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!ct.IsCancellationRequested)
                        {
                            step();
                        }
                    }, DispatcherPriority.ApplicationIdle, ct);
                    if (stepDelayMs > 0)
                    {
                        await Task.Delay(stepDelayMs, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Window closed before idle pre-warm completed
            }
            catch (ObjectDisposedException)
            {
                // Ignore teardown race
            }
        }, CancellationToken.None);
    }

    private void SyncSingleLocalPaneView()
    {
        bool mini = _viewModel.IsMiniStrip;
        if (mini)
        {
            if (_miniStripView is null)
            {
                _miniStripView = new MiniStripView();
                SingleLocalPaneHost.Children.Add(_miniStripView);
            }
            _miniStripView.Visibility = Visibility.Visible;
            if (_bentoGridView is not null)
            {
                _bentoGridView.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            if (_bentoGridView is null)
            {
                _bentoGridView = new BentoGridView();
                SingleLocalPaneHost.Children.Add(_bentoGridView);
            }
            _bentoGridView.Visibility = Visibility.Visible;
            if (_miniStripView is not null)
            {
                _miniStripView.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void EnsureMenuPopupMaterialized()
    {
        if (_menuPopupMaterialized) return;
        _menuPopupMaterialized = true;

        if (Resources["TesselMenuPopupTemplate"] is DataTemplate template &&
            template.LoadContent() is FrameworkElement content)
        {
            content.DataContext = _workspace;
            TesselMenuPopup.Child = content;
        }
    }

    private void SyncOpenModals()
    {
        if (_workspace.IsDeviceSelectorOpen) _ = EnsureDeviceSelectorOverlay();
        if (_workspace.IsPickerOpen) _ = EnsureProcessPickerOverlay();
        if (_workspace.IsDetailOpen) _ = EnsureProcessDetailOverlay();
        if (_workspace.IsCommandPaletteOpen) _ = EnsureCommandPaletteOverlay();
        if (_workspace.IsSettingsOpen) _ = EnsureSettingsOverlay();
    }

    private DeviceSelectorModal EnsureDeviceSelectorOverlay()
    {
        if (_deviceSelectorOverlay is not null) return _deviceSelectorOverlay;

        var modal = new DeviceSelectorModal { DataContext = _workspace.DeviceSelector };
        modal.SetBinding(VisibilityProperty, new Binding(nameof(WorkspaceViewModel.IsDeviceSelectorOpen))
        {
            Source = _workspace,
            Converter = BoolToVisibilityConverter.Instance
        });
        modal.ItemActivated += OnDeviceSelectorItemActivated;
        modal.ConfirmPairingRequested += OnDeviceSelectorConfirmPairing;
        modal.ConfirmDeployRequested += OnDeviceSelectorConfirmDeploy;
        modal.CancelDeployRequested += OnDeviceSelectorCancelDeploy;
        modal.ForgetDeviceRequested += OnDeviceSelectorForgetDevice;
        modal.RepairDeviceRequested += OnDeviceSelectorRepairDevice;
        modal.UpdateDeviceRequested += OnDeviceSelectorUpdateDevice;
        modal.ScanLanRequested += OnDeviceSelectorScanLan;
        modal.CloseRequested += OnModalCloseRequested;

        _deviceSelectorOverlay = modal;
        ModalOverlayHost.Children.Add(modal);
        return modal;
    }

    private ProcessPickerModal EnsureProcessPickerOverlay()
    {
        if (_processPickerOverlay is not null) return _processPickerOverlay;

        var modal = new ProcessPickerModal { DataContext = _workspace.ProcessPicker };
        modal.SetBinding(VisibilityProperty, new Binding(nameof(WorkspaceViewModel.IsPickerOpen))
        {
            Source = _workspace,
            Converter = BoolToVisibilityConverter.Instance
        });
        modal.ProcessSelected += OnPickerProcessSelected;
        modal.CloseRequested += OnModalCloseRequested;

        _processPickerOverlay = modal;
        ModalOverlayHost.Children.Add(modal);
        return modal;
    }

    private ProcessDetailModal EnsureProcessDetailOverlay()
    {
        if (_processDetailOverlay is not null) return _processDetailOverlay;

        var modal = new ProcessDetailModal { DataContext = _workspace.ProcessDetail };
        modal.SetBinding(VisibilityProperty, new Binding(nameof(WorkspaceViewModel.IsDetailOpen))
        {
            Source = _workspace,
            Converter = BoolToVisibilityConverter.Instance
        });
        modal.CloseRequested += OnModalCloseRequested;

        _processDetailOverlay = modal;
        ModalOverlayHost.Children.Add(modal);
        return modal;
    }

    private CommandPaletteModal EnsureCommandPaletteOverlay()
    {
        if (_commandPaletteOverlay is not null) return _commandPaletteOverlay;

        var modal = new CommandPaletteModal { DataContext = _workspace.CommandPalette };
        modal.SetBinding(VisibilityProperty, new Binding(nameof(WorkspaceViewModel.IsCommandPaletteOpen))
        {
            Source = _workspace,
            Converter = BoolToVisibilityConverter.Instance
        });
        modal.CommandActivated += OnCommandPaletteActivated;
        modal.CloseRequested += OnModalCloseRequested;

        _commandPaletteOverlay = modal;
        ModalOverlayHost.Children.Add(modal);
        return modal;
    }

    private SettingsModal EnsureSettingsOverlay()
    {
        if (_settingsOverlay is not null) return _settingsOverlay;

        var modal = new SettingsModal { DataContext = _workspace.SettingsModal };
        modal.SetBinding(VisibilityProperty, new Binding(nameof(WorkspaceViewModel.IsSettingsOpen))
        {
            Source = _workspace,
            Converter = BoolToVisibilityConverter.Instance
        });
        modal.CloseRequested += OnModalCloseRequested;

        _settingsOverlay = modal;
        ModalOverlayHost.Children.Add(modal);
        return modal;
    }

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
        var telemetry = new CompositeTelemetryProvider(progressiveHardwareInit: true, useLocalSensorPipe: true);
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
            checkUpdatesOnStart: true,
            applyThemeOnConstruct: false,
            sensorServiceManager: new WindowsSensorServiceManager(onServiceActivated: telemetry.TriggerSensorServiceReconnect));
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

    private void OnLocalDashboardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DashboardViewModel.IsMiniStrip) or nameof(DashboardViewModel.LayoutMode))
        {
            SyncSingleLocalPaneView();
        }
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceViewModel.AlwaysOnTop):
                Topmost = _workspace.AlwaysOnTop;
                break;
            case nameof(WorkspaceViewModel.IsDeviceSelectorOpen):
                if (_workspace.IsDeviceSelectorOpen) _ = EnsureDeviceSelectorOverlay();
                break;
            case nameof(WorkspaceViewModel.IsPickerOpen):
                if (_workspace.IsPickerOpen) _ = EnsureProcessPickerOverlay();
                break;
            case nameof(WorkspaceViewModel.IsDetailOpen):
                if (_workspace.IsDetailOpen) _ = EnsureProcessDetailOverlay();
                break;
            case nameof(WorkspaceViewModel.IsCommandPaletteOpen):
                if (_workspace.IsCommandPaletteOpen) _ = EnsureCommandPaletteOverlay();
                break;
            case nameof(WorkspaceViewModel.IsSettingsOpen):
                if (_workspace.IsSettingsOpen) _ = EnsureSettingsOverlay();
                break;
        }
    }

    private void OnWorkspaceThemeApplied(object? sender, ResolvedThemePalette palette)
    {
        // When Application.Current exists, WorkspaceRuntimeHooks already swapped the single detached
        // palette dictionary on App.Resources; only fall back to Window.Resources in headless STA tests.
        if (Application.Current is null)
        {
            ThemeManager.SwapPaletteDictionary(Resources, palette);
        }
    }

    private void OnWorkspaceShowWindowRequested(object? sender, EventArgs e)
    {
        RestoreAndActivate();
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

        _prewarmCts?.Cancel();
        _prewarmCts?.Dispose();
        _prewarmCts = null;

        _viewModel.PropertyChanged -= OnLocalDashboardPropertyChanged;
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

        if (_workspace.IsSettingsOpen && _workspace.SettingsModal.IsRecordingShortcut)
        {
            SettingsOverlay.HandleRecordingKeyDown(e);
            return;
        }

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
        EnsureMenuPopupMaterialized();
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

    private async void OnMenuEnableSensorsClick(object sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.EnableHardwareSensorsAsync();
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
