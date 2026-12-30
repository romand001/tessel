using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;
using Tessel.Linux.App.Converters;
using Tessel.Linux.App.Services;
using Tessel.Linux.App.Views;
using Tessel.Linux.Telemetry;

namespace Tessel.Linux.App;

/// <summary>
/// Frameless Obsidian Telemetry main window for Linux (X11 &amp; Wayland) with minimalist 32px pressable TESSEL
/// dropdown titlebar, adaptive single- or multi-pane split-tree workspace, Command Palette, 6-tab Settings modal,
/// customizable global keyboard routing, Close-to-Tray lifecycle, and display-clamped geometry persistence.
/// </summary>
public partial class MainWindow : Window
{
    private readonly WorkspaceViewModel _workspace;
    private readonly DashboardViewModel _viewModel;
    private readonly bool _ownsWorkspace;
    private Rect _lastNormalBounds;

    // Lazily materialized dashboard surfaces & modal overlays to minimize startup construction and binding cost
    private BentoGridView? _bentoGridView;
    private MiniStripView? _miniStripView;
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

        Icon = LinuxTrayIconService.LoadWindowIcon();
        AvaloniaThemeManager.Apply(_workspace.Settings.ThemeId, _workspace.Settings.AccentId, Resources);
        InitializeComponent();

        DataContext = _workspace;
        _workspace.PropertyChanged += OnWorkspacePropertyChanged;
        _viewModel.PropertyChanged += OnLocalDashboardPropertyChanged;
        _workspace.ThemeApplied += OnWorkspaceThemeApplied;
        _workspace.ShowWindowRequested += OnWorkspaceShowWindowRequested;
        _workspace.ResetWindowBoundsRequested += OnWorkspaceResetWindowBoundsRequested;

        // Restore saved bounds clamped safely to visible display geometry
        (double vLeft, double vTop, double vWidth, double vHeight) = GetVirtualScreenBounds();
        WindowBounds clamped = WindowBoundsClamper.Clamp(
            _workspace.Settings.WindowLeft,
            _workspace.Settings.WindowTop,
            _workspace.Settings.WindowWidth,
            _workspace.Settings.WindowHeight,
            vLeft,
            vTop,
            vWidth,
            vHeight);

        Width = clamped.Width;
        Height = clamped.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TrySetPosition((int)Math.Round(clamped.Left), (int)Math.Round(clamped.Top));
        _lastNormalBounds = new Rect(clamped.Left, clamped.Top, clamped.Width, clamped.Height);

        TrySetTopmost(_workspace.AlwaysOnTop);
        _workspace.UpdateWindowViewportSize(clamped.Width, Math.Max(1.0, clamped.Height - 34.0));

        // Materialize only the active single-pane surface (BentoGridView or MiniStripView) for instant first paint
        EnsureActiveSingleLocalView();
        SyncOpenModals();

        PositionChanged += OnWindowPositionChanged;
        SizeChanged += OnWindowSizeChanged;
        Closing += OnWindowClosing;
        AddHandler(KeyDownEvent, OnWindowTunnelKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnWindowTunnelPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnWindowTunnelPointerPressed, RoutingStrategies.Tunnel);
    }

    public DashboardViewModel ViewModel => _viewModel;
    public WorkspaceViewModel Workspace => _workspace;

    // Lazy overlay accessors preserve test compatibility while keeping startup modal instantiation at zero
    internal DeviceSelectorModal DeviceSelectorOverlay => EnsureDeviceSelectorOverlay();
    internal ProcessPickerModal ProcessPickerOverlay => EnsureProcessPickerOverlay();
    internal ProcessDetailModal ProcessDetailOverlay => EnsureProcessDetailOverlay();
    internal CommandPaletteModal CommandPaletteOverlay => EnsureCommandPaletteOverlay();
    internal SettingsModal SettingsOverlay => EnsureSettingsOverlay();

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

    internal bool HasMaterializedMiniStrip => _miniStripView is not null;

    /// <summary>
    /// Pre-materializes all 5 hidden modal overlays one at a time on idle UI frames after the app is
    /// fully operational, eliminating first-open modal lag without adding any cost to startup.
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
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!ct.IsCancellationRequested)
                        {
                            step();
                        }
                    }, DispatcherPriority.ContextIdle);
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

    private static WorkspaceViewModel CreateDefaultWorkspace()
    {
        var telemetry = new LinuxTelemetryProvider();
        var processes = new LinuxProcessTelemetryProvider(telemetry.GetOrLoadNvml);
        var settings = new LinuxSettingsStore();
        var dashboard = new DashboardViewModel(telemetry, processes, settings, autoStartPolling: true);
        return new WorkspaceViewModel(
            dashboard,
            processes,
            settings,
            new LinuxCredentialStore(),
            new UdpMdnsDiscoveryService(),
            new DefaultRemoteAgentClientFactory(),
            ownsLocalDashboard: true,
            startDiscovery: true,
            restoreSavedLayout: true,
            appVersion: App.ResolveAppVersion(),
            notificationService: new LinuxNotificationService(),
            startupService: new LinuxStartupRegistrationService(),
            trayIconService: new LinuxTrayIconService(),
            updateService: new GitHubReleaseUpdateService(),
            lifecycleService: new LinuxAppLifecycleService(),
            settingsFilePath: settings.FilePath,
            checkUpdatesOnStart: true,
            applyThemeOnConstruct: false);
    }

    private void EnsureActiveSingleLocalView()
    {
        if (!_workspace.IsSingleLocalPane)
        {
            return;
        }

        if (_viewModel.IsMiniStrip)
        {
            if (_miniStripView is null)
            {
                _miniStripView = new MiniStripView();
                _miniStripView.Bind(IsVisibleProperty, new Binding(nameof(DashboardViewModel.IsMiniStrip)));
                SingleLocalPaneHost.Children.Add(_miniStripView);
            }
        }
        else if (_bentoGridView is null)
        {
            _bentoGridView = new BentoGridView();
            _bentoGridView.Bind(IsVisibleProperty, new Binding(nameof(DashboardViewModel.IsMiniStrip))
            {
                Converter = InvertBoolConverter.Instance
            });
            SingleLocalPaneHost.Children.Add(_bentoGridView);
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
        modal.Bind(IsVisibleProperty, new Binding(nameof(WorkspaceViewModel.IsDeviceSelectorOpen)) { Source = _workspace });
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
        modal.Bind(IsVisibleProperty, new Binding(nameof(WorkspaceViewModel.IsPickerOpen)) { Source = _workspace });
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
        modal.Bind(IsVisibleProperty, new Binding(nameof(WorkspaceViewModel.IsDetailOpen)) { Source = _workspace });
        modal.CloseRequested += OnModalCloseRequested;

        _processDetailOverlay = modal;
        ModalOverlayHost.Children.Add(modal);
        return modal;
    }

    private CommandPaletteModal EnsureCommandPaletteOverlay()
    {
        if (_commandPaletteOverlay is not null) return _commandPaletteOverlay;

        var modal = new CommandPaletteModal { DataContext = _workspace.CommandPalette };
        modal.Bind(IsVisibleProperty, new Binding(nameof(WorkspaceViewModel.IsCommandPaletteOpen)) { Source = _workspace });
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
        modal.Bind(IsVisibleProperty, new Binding(nameof(WorkspaceViewModel.IsSettingsOpen)) { Source = _workspace });
        modal.CloseRequested += OnModalCloseRequested;

        _settingsOverlay = modal;
        ModalOverlayHost.Children.Add(modal);
        return modal;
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

    private (double Left, double Top, double Width, double Height) GetVirtualScreenBounds()
    {
        try
        {
            IReadOnlyList<Screen>? screens = Screens?.All;
            if (screens is { Count: > 0 })
            {
                double minX = double.PositiveInfinity;
                double minY = double.PositiveInfinity;
                double maxX = double.NegativeInfinity;
                double maxY = double.NegativeInfinity;

                foreach (Screen screen in screens)
                {
                    double scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
                    double sx = screen.Bounds.X / scale;
                    double sy = screen.Bounds.Y / scale;
                    double sw = screen.Bounds.Width / scale;
                    double sh = screen.Bounds.Height / scale;
                    minX = Math.Min(minX, sx);
                    minY = Math.Min(minY, sy);
                    maxX = Math.Max(maxX, sx + sw);
                    maxY = Math.Max(maxY, sy + sh);
                }

                double width = maxX - minX;
                double height = maxY - minY;
                if (double.IsFinite(width) && width >= WindowBoundsClamper.MinWidth &&
                    double.IsFinite(height) && height >= WindowBoundsClamper.MinHeight)
                {
                    return (minX, minY, width, height);
                }
            }
        }
        catch
        {
            // Fall back cleanly in headless mode or strict Wayland compositors
        }

        return (0.0, 0.0, 1920.0, 1080.0);
    }

    private void TrySetPosition(int x, int y)
    {
        try
        {
            Position = new PixelPoint(x, y);
        }
        catch
        {
            // Wayland compositors may disallow programmatic window placement
        }
    }

    private void TrySetTopmost(bool topmost)
    {
        try
        {
            Topmost = topmost;
        }
        catch
        {
            // Wayland compositors may ignore global topmost requests
        }
    }

    private void OnLocalDashboardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.IsMiniStrip))
        {
            EnsureActiveSingleLocalView();
        }
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceViewModel.AlwaysOnTop):
                TrySetTopmost(_workspace.AlwaysOnTop);
                break;
            case nameof(WorkspaceViewModel.IsSingleLocalPane):
                EnsureActiveSingleLocalView();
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
        AvaloniaThemeManager.ApplyToDictionary(Resources, palette);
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
        (double vLeft, double vTop, double vWidth, double vHeight) = GetVirtualScreenBounds();
        WindowBounds centered = WindowBoundsClamper.Clamp(null, null, 1240.0, 780.0, vLeft, vTop, vWidth, vHeight);

        Width = centered.Width;
        Height = centered.Height;
        TrySetPosition((int)Math.Round(centered.Left), (int)Math.Round(centered.Top));
        _lastNormalBounds = new Rect(centered.Left, centered.Top, centered.Width, centered.Height);
        _workspace.SaveWindowBounds(centered.Left, centered.Top, centered.Width, centered.Height);
    }

    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e) => CaptureNormalBounds();

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        CaptureNormalBounds();
        _workspace.UpdateWindowViewportSize(e.NewSize.Width, Math.Max(1.0, e.NewSize.Height - 34.0));
    }

    private void CaptureNormalBounds()
    {
        if (WindowState == WindowState.Normal && Bounds.Width >= MinWidth && Bounds.Height >= MinHeight)
        {
            _lastNormalBounds = new Rect(Position.X, Position.Y, Bounds.Width, Bounds.Height);
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        Rect boundsToSave = _lastNormalBounds;
        if (WindowState == WindowState.Normal && Width >= MinWidth && Height >= MinHeight)
        {
            boundsToSave = new Rect(Position.X, Position.Y, Width, Height);
        }

        _workspace.SaveWindowBounds(boundsToSave.X, boundsToSave.Y, boundsToSave.Width, boundsToSave.Height);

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

        _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        _viewModel.PropertyChanged -= OnLocalDashboardPropertyChanged;
        _workspace.ThemeApplied -= OnWorkspaceThemeApplied;
        _workspace.ShowWindowRequested -= OnWorkspaceShowWindowRequested;
        _workspace.ResetWindowBoundsRequested -= OnWorkspaceResetWindowBoundsRequested;

        if (_ownsWorkspace)
        {
            _workspace.Dispose();
        }
    }

    private async void OnWindowTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        // While Settings -> Shortcuts is actively recording a keybinding, delegate directly
        if (_workspace.IsSettingsOpen && _workspace.SettingsModal.IsRecordingShortcut)
        {
            SettingsOverlay.HandleRecordingKeyDown(e);
            return;
        }

        // Global high-priority commands that work even when another modal is open
        if (SettingsModal.TryBuildChordFromAvaloniaKey(e.KeyModifiers, e.Key, out ShortcutChord chord))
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
            bool isCloseChord = e.Key == Key.Escape ||
                                (SettingsModal.TryBuildChordFromAvaloniaKey(e.KeyModifiers, e.Key, out ShortcutChord closeChord) &&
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
        if (SettingsModal.TryBuildChordFromAvaloniaKey(e.KeyModifiers, e.Key, out ShortcutChord workspaceChord))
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

    // ---- Frameless Client-Side Edge/Corner Resize Support (X11 & Wayland) ----

    internal const double ResizeBorderThickness = 6.0;

    /// <summary>
    /// Resolves which window resize edge or corner <paramref name="position"/> lies on within
    /// <paramref name="borderThickness"/> pixels of <paramref name="bounds"/>, or <see langword="null"/> if interior.
    /// </summary>
    internal static WindowEdge? HitTestResizeEdge(Point position, Size bounds, double borderThickness = ResizeBorderThickness)
    {
        if (bounds.Width <= borderThickness * 2.0 || bounds.Height <= borderThickness * 2.0)
        {
            return null;
        }

        bool left = position.X <= borderThickness;
        bool right = position.X >= bounds.Width - borderThickness;
        bool top = position.Y <= borderThickness;
        bool bottom = position.Y >= bounds.Height - borderThickness;

        if (top && left) return WindowEdge.NorthWest;
        if (top && right) return WindowEdge.NorthEast;
        if (bottom && left) return WindowEdge.SouthWest;
        if (bottom && right) return WindowEdge.SouthEast;
        if (left) return WindowEdge.West;
        if (right) return WindowEdge.East;
        if (top) return WindowEdge.North;
        if (bottom) return WindowEdge.South;
        return null;
    }

    private static StandardCursorType? GetResizeCursorType(WindowEdge? edge) => edge switch
    {
        WindowEdge.NorthWest => StandardCursorType.TopLeftCorner,
        WindowEdge.NorthEast => StandardCursorType.TopRightCorner,
        WindowEdge.SouthWest => StandardCursorType.BottomLeftCorner,
        WindowEdge.SouthEast => StandardCursorType.BottomRightCorner,
        WindowEdge.West => StandardCursorType.LeftSide,
        WindowEdge.East => StandardCursorType.RightSide,
        WindowEdge.North => StandardCursorType.TopSide,
        WindowEdge.South => StandardCursorType.BottomSide,
        _ => null
    };

    private bool IsPointerOverButton(object? source)
    {
        Visual? src = source as Visual;
        while (src is not null && src != this)
        {
            if (src is Button) return true;
            src = src.GetVisualParent();
        }
        return false;
    }

    private void OnWindowTunnelPointerMoved(object? sender, PointerEventArgs e)
    {
        if (WindowState != WindowState.Normal || !CanResize || IsPointerOverButton(e.Source))
        {
            Cursor = Cursor.Default;
            return;
        }

        WindowEdge? edge = HitTestResizeEdge(e.GetPosition(this), Bounds.Size);
        StandardCursorType? cursorType = GetResizeCursorType(edge);
        Cursor = cursorType.HasValue ? new Cursor(cursorType.Value) : Cursor.Default;
    }

    private void OnWindowTunnelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (WindowState != WindowState.Normal || !CanResize ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            IsPointerOverButton(e.Source))
        {
            return;
        }

        WindowEdge? edge = HitTestResizeEdge(e.GetPosition(this), Bounds.Size);
        if (edge.HasValue)
        {
            e.Handled = true;
            try { BeginResizeDrag(edge.Value, e); } catch { }
        }
    }

    // ---- Titlebar Drag & Double-Click Maximize ----

    private void OnTitlebarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        // Ignore clicks on buttons inside the titlebar
        Visual? src = e.Source as Visual;
        while (src is not null && src != TitlebarBorder)
        {
            if (src is Button) return;
            src = src.GetVisualParent();
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximizeRestore();
        }
        else
        {
            try { BeginMoveDrag(e); } catch { }
        }
    }

    // ---- Top-Left TESSEL Dropdown Menu Handlers ----

    private void OnTesselMenuButtonClick(object? sender, RoutedEventArgs e) =>
        TesselMenuPopup.IsOpen = !TesselMenuPopup.IsOpen;

    private void OnMenuCommandPaletteClick(object? sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.OpenCommandPalette();
        CommandPaletteOverlay.FocusSearchInput();
    }

    private void OnMenuSettingsClick(object? sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.OpenSettings(SettingsTabId.General);
    }

    private void OnMenuDevicesClick(object? sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.OpenDeviceSelector();
        DeviceSelectorOverlay.FocusInput();
    }

    private async void OnMenuProcessesClick(object? sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.OpenProcessPickerAsync();
        ProcessPickerOverlay.FocusSearchInput();
    }

    private void OnMenuAlwaysOnTopClick(object? sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        _workspace.ToggleAlwaysOnTop();
    }

    private void OnMenuCadenceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } &&
            int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms))
        {
            _workspace.SetSamplingInterval(ms);
        }
        TesselMenuPopup.IsOpen = false;
    }

    private async void OnMenuCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.ExecuteCommandAsync(CommandIds.CheckForUpdates);
    }

    private async void OnMenuRestartClick(object? sender, RoutedEventArgs e)
    {
        TesselMenuPopup.IsOpen = false;
        await _workspace.ExecuteCommandAsync(CommandIds.RestartApp);
    }

    private async void OnMenuQuitClick(object? sender, RoutedEventArgs e)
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

    private async void OnPickerProcessSelected(object? sender, int pid) =>
        await _workspace.OpenProcessDetailAsync(pid);

    private void OnModalCloseRequested(object? sender, EventArgs e)
    {
        _workspace.CloseActiveModal();
        FocusActiveModalInput();
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) =>
        ToggleMaximizeRestore();

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private sealed class DelegateSettingsStore(AppSettings settings) : ISettingsStore
    {
        public AppSettings Load() => settings;
        public void Save(AppSettings _) { }
    }
}
