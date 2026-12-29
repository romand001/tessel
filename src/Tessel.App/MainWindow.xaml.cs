using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App;

/// <summary>
/// Frameless Obsidian Telemetry main window with custom 32px titlebar, adaptive single- or multi-pane
/// split-tree workspace, global keyboard routing, and virtual-screen-clamped geometry persistence.
/// </summary>
public partial class MainWindow : Window
{
    private readonly WorkspaceViewModel _workspace;
    private readonly DashboardViewModel _viewModel;
    private readonly bool _ownsWorkspace;
    private Rect _lastNormalBounds;
    private double _titlebarActionsRequiredWidth;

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
        InitializeComponent();

        DataContext = _workspace;
        _workspace.PropertyChanged += OnWorkspacePropertyChanged;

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
        UpdateTitlebarActionsVisibility();

        Loaded += OnWindowLoaded;
        LocationChanged += OnWindowBoundsChanged;
        SizeChanged += OnWindowSizeChanged;
        Closing += OnWindowClosing;

        DeviceSelectorOverlay.ItemActivated += OnDeviceSelectorItemActivated;
        DeviceSelectorOverlay.ConfirmPairingRequested += OnDeviceSelectorConfirmPairing;
        DeviceSelectorOverlay.ConfirmDeployRequested += OnDeviceSelectorConfirmDeploy;
        DeviceSelectorOverlay.ForgetDeviceRequested += OnDeviceSelectorForgetDevice;
        DeviceSelectorOverlay.RepairDeviceRequested += OnDeviceSelectorRepairDevice;
        DeviceSelectorOverlay.UpdateDeviceRequested += OnDeviceSelectorUpdateDevice;
        DeviceSelectorOverlay.CloseRequested += OnModalCloseRequested;
        ProcessPickerOverlay.ProcessSelected += OnPickerProcessSelected;
        ProcessPickerOverlay.CloseRequested += OnModalCloseRequested;
        ProcessDetailOverlay.CloseRequested += OnModalCloseRequested;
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
            appVersion: App.ResolveAppVersion());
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
        else if (e.PropertyName == nameof(WorkspaceViewModel.IsWindowMiniStrip))
        {
            UpdateTitlebarActionsVisibility();
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        UpdateTitlebarActionsVisibility();
    }

    private void OnTitlebarLayoutSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateTitlebarActionsVisibility();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        // Re-measure button widths after a DPI change since glyph metrics can shift slightly
        _titlebarActionsRequiredWidth = 0;
        UpdateTitlebarActionsVisibility();
    }

    /// <summary>
    /// Dynamically hides the Devices and Processes titlebar shortcut buttons whenever the
    /// remaining space between left controls and right caption buttons cannot fit both.
    /// </summary>
    private void UpdateTitlebarActionsVisibility()
    {
        if (_workspace.IsWindowMiniStrip)
        {
            SetTitlebarActionsVisibility(Visibility.Collapsed);
            return;
        }

        // Wait until the titlebar grid finishes arranging so ActualWidth reflects current left/right column sizes
        if (!TitlebarGrid.IsArrangeValid)
        {
            return;
        }

        double availableWidth = TitlebarActionsHost.ActualWidth;
        if (!double.IsFinite(availableWidth) || availableWidth <= 0)
        {
            SetTitlebarActionsVisibility(Visibility.Collapsed);
            return;
        }

        double requiredWidth = MeasureTitlebarActionsRequiredWidth();
        if (requiredWidth <= 0)
        {
            return;
        }

        bool showActions = LayoutModeResolver.ShouldShowTitlebarActions(
            _workspace.IsWindowMiniStrip,
            availableWidth,
            requiredWidth);
        SetTitlebarActionsVisibility(showActions ? Visibility.Visible : Visibility.Collapsed);
    }

    /// <summary>
    /// Returns the unconstrained combined width of the Devices and Processes titlebar buttons.
    /// </summary>
    private double MeasureTitlebarActionsRequiredWidth()
    {
        // Sum the child buttons directly because horizontal StackPanel measures children with infinite width
        if (DevicesTitlebarButton.Visibility == Visibility.Visible &&
            ProcessesTitlebarButton.Visibility == Visibility.Visible)
        {
            double visibleWidth = DevicesTitlebarButton.DesiredSize.Width + ProcessesTitlebarButton.DesiredSize.Width;
            if (double.IsFinite(visibleWidth) && visibleWidth > 0)
            {
                _titlebarActionsRequiredWidth = visibleWidth;
                return _titlebarActionsRequiredWidth;
            }
        }

        if (_titlebarActionsRequiredWidth > 0)
        {
            return _titlebarActionsRequiredWidth;
        }

        // Measure unconstrained widths once if the window initially opened in a collapsed state
        SetTitlebarActionsVisibility(Visibility.Visible);
        var unconstrained = new Size(double.PositiveInfinity, double.PositiveInfinity);
        DevicesTitlebarButton.Measure(unconstrained);
        ProcessesTitlebarButton.Measure(unconstrained);

        double measured = DevicesTitlebarButton.DesiredSize.Width + ProcessesTitlebarButton.DesiredSize.Width;
        if (double.IsFinite(measured) && measured > 0)
        {
            _titlebarActionsRequiredWidth = measured;
        }

        return _titlebarActionsRequiredWidth;
    }

    private void SetTitlebarActionsVisibility(Visibility visibility)
    {
        if (DevicesTitlebarButton.Visibility != visibility)
        {
            DevicesTitlebarButton.Visibility = visibility;
        }

        if (ProcessesTitlebarButton.Visibility != visibility)
        {
            ProcessesTitlebarButton.Visibility = visibility;
        }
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
        _workspace.PropertyChanged -= OnWorkspacePropertyChanged;

        if (_ownsWorkspace)
        {
            _workspace.Dispose();
        }
    }

    private async void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        // Ctrl+T: Always-on-Top (preserved unchanged)
        if (modifiers == ModifierKeys.Control && actualKey == Key.T)
        {
            e.Handled = true;
            _workspace.ToggleAlwaysOnTop();
            return;
        }

        // Ctrl+N: Device Selector / launch new pane
        if (modifiers == ModifierKeys.Control && actualKey == Key.N)
        {
            e.Handled = true;
            _workspace.OpenDeviceSelector();
            DeviceSelectorOverlay.FocusInput();
            return;
        }

        // Ctrl+P: Process Picker scoped to currently focused pane
        if (modifiers == ModifierKeys.Control && actualKey == Key.P)
        {
            e.Handled = true;
            await _workspace.OpenProcessPickerAsync();
            ProcessPickerOverlay.FocusSearchInput();
            return;
        }

        // Modal dismissal takes strict priority over pane close
        if (_workspace.IsAnyModalOpen)
        {
            if (actualKey == Key.Escape || (modifiers == ModifierKeys.Control && actualKey == Key.W))
            {
                e.Handled = true;
                _workspace.CloseActiveModal();
                if (!_workspace.IsAnyModalOpen) Focus();
                else if (_workspace.IsDeviceSelectorOpen) DeviceSelectorOverlay.FocusInput();
            }
            return;
        }

        // Multi-pane shortcuts (only when no modal is open)
        if (modifiers == ModifierKeys.Control && actualKey == Key.W)
        {
            e.Handled = true;
            _workspace.CloseFocusedPane();
            return;
        }

        if (modifiers == ModifierKeys.Control && actualKey == Key.E)
        {
            e.Handled = true;
            _workspace.ToggleMaximizeFocusedPane();
            return;
        }

        // Alt+Shift+Arrows (structural move) MUST be checked before Alt+Arrows (focus)
        if (modifiers.HasFlag(ModifierKeys.Alt) && modifiers.HasFlag(ModifierKeys.Shift))
        {
            PaneDirection? moveDir = MapArrowToDirection(actualKey);
            if (moveDir is PaneDirection dir)
            {
                e.Handled = true;
                _workspace.MoveFocusedPane(dir);
                return;
            }
        }

        if (modifiers == ModifierKeys.Alt)
        {
            PaneDirection? focusDir = MapArrowToDirection(actualKey);
            if (focusDir is PaneDirection dir)
            {
                e.Handled = true;
                _workspace.FocusDirection(dir);
                return;
            }

            if (actualKey is Key.OemPlus or Key.Add)
            {
                e.Handled = true;
                _workspace.ResizeFocusedPane(PaneWorkspaceEngine.DefaultResizeStep);
                return;
            }

            if (actualKey is Key.OemMinus or Key.Subtract)
            {
                e.Handled = true;
                _workspace.ResizeFocusedPane(-PaneWorkspaceEngine.DefaultResizeStep);
                return;
            }
        }
    }

    private static PaneDirection? MapArrowToDirection(Key key) => key switch
    {
        Key.Left => PaneDirection.Left,
        Key.Right => PaneDirection.Right,
        Key.Up => PaneDirection.Up,
        Key.Down => PaneDirection.Down,
        _ => null
    };

    private async void OnDeviceSelectorItemActivated(object? sender, (DeviceSelectorItemViewModel Item, bool InvertAxis) args)
    {
        await _workspace.ActivateDeviceSelectorItemAsync(args.Item, args.InvertAxis);
        if (_workspace.IsDeviceSelectorOpen)
        {
            DeviceSelectorOverlay.FocusInput();
        }
        else
        {
            Focus();
        }
    }

    private async void OnDeviceSelectorConfirmPairing(object? sender, EventArgs e)
    {
        bool ok = await _workspace.ConfirmInlinePairingAsync();
        if (ok)
        {
            Focus();
        }
        else
        {
            DeviceSelectorOverlay.FocusInput();
        }
    }

    private async void OnDeviceSelectorConfirmDeploy(object? sender, EventArgs e)
    {
        bool ok = await _workspace.ConfirmSshDeployAsync();
        if (ok && !_workspace.IsDeviceSelectorOpen)
        {
            Focus();
        }
        else
        {
            DeviceSelectorOverlay.FocusInput();
        }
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

    private async void OnPickerProcessSelected(object? sender, int pid)
    {
        await _workspace.OpenProcessDetailAsync(pid);
    }

    private void OnModalCloseRequested(object? sender, EventArgs e)
    {
        _workspace.CloseActiveModal();
        if (!_workspace.IsAnyModalOpen)
        {
            Focus();
        }
        else if (_workspace.IsDeviceSelectorOpen)
        {
            DeviceSelectorOverlay.FocusInput();
        }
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
