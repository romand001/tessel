using System.Windows;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App;

/// <summary>
/// Application entry point wiring telemetry services, settings store, and the Obsidian dashboard window.
/// </summary>
public partial class App : Application
{
    private ITelemetryProvider? _telemetryProvider;
    private IProcessTelemetryProvider? _processProvider;
    private DashboardViewModel? _viewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _telemetryProvider = new CompositeTelemetryProvider();
        _processProvider = new ProcessTelemetryProvider();
        var settingsStore = new SettingsStore();

        _viewModel = new DashboardViewModel(
            _telemetryProvider,
            _processProvider,
            settingsStore,
            autoStartPolling: true);

        var mainWindow = new MainWindow(_viewModel);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        _processProvider?.Dispose();
        _telemetryProvider?.Dispose();

        base.OnExit(e);
    }
}
