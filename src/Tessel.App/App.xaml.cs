using System.Reflection;
using System.Windows;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App;

/// <summary>
/// Application entry point wiring live or <c>--mock-snapshot</c> telemetry services, settings store,
/// credential store, LAN mDNS discovery, and the Obsidian multi-pane workspace window.
/// </summary>
public partial class App : Application
{
    private ITelemetryProvider? _telemetryProvider;
    private IProcessTelemetryProvider? _processProvider;
    private DashboardViewModel? _viewModel;
    private WorkspaceViewModel? _workspace;

    /// <summary>
    /// Resolves the running desktop application's semantic version from assembly metadata
    /// so outdated remote agents accurately trigger update prompts on future releases.
    /// </summary>
    internal static string ResolveAppVersion()
    {
        Assembly asm = typeof(App).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            string clean = (plusIdx >= 0 ? infoVer[..plusIdx] : infoVer).Trim();
            if (!string.IsNullOrEmpty(clean))
            {
                return clean;
            }
        }

        Version? ver = asm.GetName().Version;
        if (ver is not null && (ver.Major > 0 || ver.Minor > 0 || ver.Build > 0))
        {
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
        }

        return RemoteAgentDeployer.DefaultAppVersion;
    }

    /// <summary>
    /// Attempts to resolve <c>--mock-snapshot &lt;name-or-path&gt;</c> into static providers
    /// without initializing live Windows or PawnIO telemetry drivers.
    /// </summary>
    internal static bool TryCreateMockProviders(
        IReadOnlyList<string>? args,
        out ITelemetryProvider? telemetryProvider,
        out IProcessTelemetryProvider? processProvider,
        string? searchStartDirectory = null)
    {
        telemetryProvider = null;
        processProvider = null;

        if (!MockSnapshotLoader.TryParseMockSnapshotArgument(args, out string? nameOrPath))
        {
            return false;
        }

        if (!MockSnapshotLoader.TryLoad(nameOrPath, out MockSnapshotFixture? fixture, searchStartDirectory) ||
            fixture is null)
        {
            return false;
        }

        telemetryProvider = new StaticMockTelemetryProvider(fixture.Snapshot);
        processProvider = new StaticMockProcessTelemetryProvider(fixture.Processes);
        return true;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var settingsStore = new SettingsStore();

        // Use deterministic mock providers when launched with a valid --mock-snapshot fixture
        if (TryCreateMockProviders(e.Args, out ITelemetryProvider? mockTelemetry, out IProcessTelemetryProvider? mockProcess))
        {
            _telemetryProvider = mockTelemetry;
            _processProvider = mockProcess;
            _viewModel = new DashboardViewModel(
                _telemetryProvider!,
                _processProvider!,
                settingsStore,
                autoStartPolling: false);

            _workspace = new WorkspaceViewModel(
                _viewModel,
                _processProvider!,
                settingsStore,
                new InMemoryCredentialStore(),
                new NullDeviceDiscoveryService(),
                new DefaultRemoteAgentClientFactory(),
                ownsLocalDashboard: false,
                startDiscovery: false,
                restoreSavedLayout: false,
                appVersion: ResolveAppVersion());

            // Seed the initial snapshot asynchronously without blocking the UI thread
            _ = _viewModel.SampleOnceAsync();
        }
        else
        {
            _telemetryProvider = new CompositeTelemetryProvider();
            _processProvider = new ProcessTelemetryProvider();
            _viewModel = new DashboardViewModel(
                _telemetryProvider,
                _processProvider,
                settingsStore,
                autoStartPolling: true);

            var trayAndNotif = new WindowsTrayAndNotificationService();
            _workspace = new WorkspaceViewModel(
                _viewModel,
                _processProvider,
                settingsStore,
                new DpapiCredentialStore(),
                new UdpMdnsDiscoveryService(),
                new DefaultRemoteAgentClientFactory(),
                ownsLocalDashboard: false,
                startDiscovery: true,
                restoreSavedLayout: true,
                appVersion: ResolveAppVersion(),
                notificationService: trayAndNotif,
                startupService: new WindowsStartupRegistrationService(),
                trayIconService: trayAndNotif,
                updateService: new GitHubReleaseUpdateService(),
                lifecycleService: new WindowsAppLifecycleService(),
                settingsFilePath: settingsStore.FilePath,
                checkUpdatesOnStart: true);
        }

        var mainWindow = new MainWindow(_workspace);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _workspace?.Dispose();
        _viewModel?.Dispose();
        _processProvider?.Dispose();
        _telemetryProvider?.Dispose();

        base.OnExit(e);
    }
}
