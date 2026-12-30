using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;
using Tessel.Linux.App.Services;
using Tessel.Linux.Telemetry;

namespace Tessel.Linux.App;

/// <summary>
/// Avalonia Linux desktop entry point wiring live unprivileged or <c>--mock-snapshot</c> telemetry services,
/// XDG settings, Secret Service / encrypted credentials, LAN mDNS discovery, and the Obsidian multi-pane workspace.
/// </summary>
public partial class App : Application
{
    private ITelemetryProvider? _telemetryProvider;
    private IProcessTelemetryProvider? _processProvider;
    private DashboardViewModel? _viewModel;
    private WorkspaceViewModel? _workspace;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Resolves the running desktop application's semantic version from assembly metadata.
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
    /// without polling live Linux <c>/proc</c> or <c>/sys</c> sensors.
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

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settingsStore = new LinuxSettingsStore();

            if (TryCreateMockProviders(desktop.Args, out ITelemetryProvider? mockTelemetry, out IProcessTelemetryProvider? mockProcess))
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
                    appVersion: ResolveAppVersion(),
                    settingsFilePath: settingsStore.FilePath);

                _ = _viewModel.SampleOnceAsync();
            }
            else
            {
                var linuxTelemetry = new LinuxTelemetryProvider();
                _telemetryProvider = linuxTelemetry;
                _processProvider = new LinuxProcessTelemetryProvider(linuxTelemetry.SharedNvml);
                _viewModel = new DashboardViewModel(
                    _telemetryProvider,
                    _processProvider,
                    settingsStore,
                    autoStartPolling: true);

                _workspace = new WorkspaceViewModel(
                    _viewModel,
                    _processProvider,
                    settingsStore,
                    new LinuxCredentialStore(),
                    new UdpMdnsDiscoveryService(),
                    new DefaultRemoteAgentClientFactory(),
                    ownsLocalDashboard: false,
                    startDiscovery: true,
                    restoreSavedLayout: true,
                    appVersion: ResolveAppVersion(),
                    notificationService: new LinuxNotificationService(),
                    startupService: new LinuxStartupRegistrationService(),
                    trayIconService: new LinuxTrayIconService(),
                    updateService: new GitHubReleaseUpdateService(),
                    lifecycleService: new LinuxAppLifecycleService(),
                    settingsFilePath: settingsStore.FilePath,
                    checkUpdatesOnStart: true);
            }

            desktop.MainWindow = new MainWindow(_workspace);
            desktop.Exit += (_, _) => DisposeServices();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void DisposeServices()
    {
        _workspace?.Dispose();
        _viewModel?.Dispose();
        _processProvider?.Dispose();
        _telemetryProvider?.Dispose();
    }
}
