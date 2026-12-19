using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App;

/// <summary>
/// Frameless Obsidian Telemetry main window with custom 32px titlebar, adaptive layout switching,
/// global keyboard routing, and virtual-screen-clamped geometry persistence.
/// </summary>
public partial class MainWindow : Window
{
    private readonly DashboardViewModel _viewModel;
    private readonly bool _ownsViewModel;
    private Rect _lastNormalBounds;

    public MainWindow()
        : this(CreateDefaultViewModel(), ownsViewModel: true)
    {
    }

    public MainWindow(DashboardViewModel viewModel)
        : this(viewModel, ownsViewModel: false)
    {
    }

    private MainWindow(DashboardViewModel viewModel, bool ownsViewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _ownsViewModel = ownsViewModel;

        EnsureThemeLoaded();
        InitializeComponent();

        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        // Restore saved bounds clamped safely to current virtual desktop
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowBounds clamped = WindowBoundsClamper.Clamp(
            _viewModel.Settings.WindowLeft,
            _viewModel.Settings.WindowTop,
            _viewModel.Settings.WindowWidth,
            _viewModel.Settings.WindowHeight,
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);

        Left = clamped.Left;
        Top = clamped.Top;
        Width = clamped.Width;
        Height = clamped.Height;
        _lastNormalBounds = new Rect(clamped.Left, clamped.Top, clamped.Width, clamped.Height);

        Topmost = _viewModel.AlwaysOnTop;
        _viewModel.UpdateViewportSize(clamped.Width, Math.Max(1.0, clamped.Height - 34.0));

        LocationChanged += OnWindowBoundsChanged;
        SizeChanged += OnWindowSizeChanged;
        Closing += OnWindowClosing;

        ProcessPickerOverlay.ProcessSelected += OnPickerProcessSelected;
        ProcessPickerOverlay.CloseRequested += OnModalCloseRequested;
        ProcessDetailOverlay.CloseRequested += OnModalCloseRequested;
    }

    public DashboardViewModel ViewModel => _viewModel;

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

    private static DashboardViewModel CreateDefaultViewModel()
    {
        return new DashboardViewModel(
            new CompositeTelemetryProvider(),
            new ProcessTelemetryProvider(),
            new SettingsStore(),
            autoStartPolling: true);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.AlwaysOnTop))
        {
            Topmost = _viewModel.AlwaysOnTop;
        }
    }

    private void OnWindowBoundsChanged(object? sender, EventArgs e)
    {
        CaptureNormalBounds();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        CaptureNormalBounds();
        _viewModel.UpdateViewportSize(e.NewSize.Width, Math.Max(1.0, e.NewSize.Height - 34.0));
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

        _viewModel.SaveWindowBounds(boundsToSave.Left, boundsToSave.Top, boundsToSave.Width, boundsToSave.Height);
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

        if (_ownsViewModel)
        {
            _viewModel.Dispose();
        }
    }

    private async void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;
        ModifierKeys modifiers = Keyboard.Modifiers;

        if (modifiers.HasFlag(ModifierKeys.Control) && actualKey == Key.P)
        {
            e.Handled = true;
            await _viewModel.OpenProcessPickerAsync();
            ProcessPickerOverlay.FocusSearchInput();
            return;
        }

        if (modifiers.HasFlag(ModifierKeys.Control) && actualKey == Key.T)
        {
            e.Handled = true;
            _viewModel.ToggleAlwaysOnTop();
            return;
        }

        if (_viewModel.IsAnyModalOpen &&
            (actualKey == Key.Escape || (modifiers.HasFlag(ModifierKeys.Control) && actualKey == Key.W)))
        {
            e.Handled = true;
            _viewModel.CloseActiveModal();
            Focus();
        }
    }

    private async void OnPickerProcessSelected(object? sender, int pid)
    {
        await _viewModel.OpenProcessDetailAsync(pid);
    }

    private void OnModalCloseRequested(object? sender, EventArgs e)
    {
        _viewModel.CloseActiveModal();
        Focus();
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
}
