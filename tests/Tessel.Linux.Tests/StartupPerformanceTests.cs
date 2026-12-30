using System.Diagnostics;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessel.App.ViewModels;
using Tessel.Core;
using Tessel.Linux.App;
using Tessel.Linux.App.Services;
using Tessel.Linux.App.Views;
using Tessel.Linux.Telemetry;

namespace Tessel.Linux.Tests;

/// <summary>
/// Structural and non-blocking startup regression tests verifying lazy modal/tray instantiation,
/// idle post-launch modal pre-warming, non-blocking Linux telemetry provider construction/async sampling,
/// window-first startup under slow telemetry, and Composite ReadyToRun packaging flags.
/// </summary>
public sealed class StartupPerformanceTests
{
    [AvaloniaFact]
    public async Task MainWindow_DefersModalsAndMiniStripAtLaunchAndPrewarmsOnIdle()
    {
        var settingsStore = new InMemorySettingsStore(new AppSettings { WindowWidth = 1240, WindowHeight = 780 });
        using var dash = new DashboardViewModel(
            new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot()),
            new FakeProcessTelemetryProvider(),
            settingsStore,
            autoStartPolling: false);

        using var ws = new WorkspaceViewModel(
            dash,
            dash.ProcessProvider,
            settingsStore,
            new InMemoryCredentialStore(),
            new NullDeviceDiscoveryService(),
            new FakeRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: false,
            applyThemeOnConstruct: false,
            deferRemoteConnect: true);

        var window = new MainWindow(ws);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            // Zero modals and zero hidden MiniStrip views instantiated at startup
            Assert.False(window.HasAnyMaterializedModal);
            Assert.False(window.AreAllModalsMaterialized);
            Assert.False(window.HasMaterializedMiniStrip);
            Assert.Empty(window.GetVisualDescendants().OfType<SettingsModal>());
            Assert.Empty(window.GetVisualDescendants().OfType<DeviceSelectorModal>());
            Assert.Empty(window.GetVisualDescendants().OfType<ProcessPickerModal>());
            Assert.Empty(window.GetVisualDescendants().OfType<ProcessDetailModal>());
            Assert.Empty(window.GetVisualDescendants().OfType<CommandPaletteModal>());
            Assert.Empty(window.GetVisualDescendants().OfType<MiniStripView>());

            // Trigger idle pre-warm once operational -> all 5 modals materialize cleanly while staying hidden
            window.ScheduleIdleModalPrewarm(initialDelayMs: 0, stepDelayMs: 0);
            var deadline = Stopwatch.StartNew();
            while (!window.AreAllModalsMaterialized && deadline.ElapsedMilliseconds < 2000)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(10);
            }

            Dispatcher.UIThread.RunJobs();
            Assert.True(window.AreAllModalsMaterialized);
            Assert.False(ws.IsAnyModalOpen);
            Assert.False(window.SettingsOverlay.IsVisible);
            Assert.False(window.CommandPaletteOverlay.IsVisible);
            Assert.False(window.DeviceSelectorOverlay.IsVisible);
            Assert.False(window.ProcessPickerOverlay.IsVisible);
            Assert.False(window.ProcessDetailOverlay.IsVisible);

            // Resizing to MiniStrip width lazily materializes MiniStripView
            window.Width = 240;
            window.Height = 320;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(window.HasMaterializedMiniStrip);
            Assert.Single(window.GetVisualDescendants().OfType<MiniStripView>());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void LinuxTrayIconService_DoesNotMaterializeTrayWhenMinimizeToTrayDisabled()
    {
        using var tray = new LinuxTrayIconService();
        Assert.False(tray.IsMaterialized);

        tray.SetVisible(false);
        tray.UpdateAlwaysOnTopState(true);
        Dispatcher.UIThread.RunJobs();

        Assert.False(tray.IsMaterialized);
        Assert.False(tray.IsVisible);
    }

    [Fact]
    public async Task LinuxTelemetryProvider_ConstructorDefersNvmlAndSampleAsyncRunsOffCallerThread()
    {
        var sw = Stopwatch.StartNew();
        using var provider = new LinuxTelemetryProvider();
        sw.Stop();

        // Construction must stay fast (< 50 ms) and never eagerly load NVML or scan /proc
        Assert.Null(provider.SharedNvml);
        Assert.True(sw.Elapsed.TotalMilliseconds < 50.0, $"Constructor took {sw.Elapsed.TotalMilliseconds:F2} ms.");

        // SampleAsync executes asynchronously off the caller thread
        SystemTelemetrySnapshot snap = await provider.SampleAsync();
        Assert.NotNull(snap);
        Assert.True(snap.Cpu.LogicalThreadCount >= 1);
    }

    [AvaloniaFact]
    public async Task SlowTelemetryProvider_CannotBlockFirstWindowFrame()
    {
        var slowTelemetry = new DelayedTelemetryProvider(TimeSpan.FromMilliseconds(1200));
        var settingsStore = new InMemorySettingsStore(new AppSettings { WindowWidth = 1240, WindowHeight = 780 });

        var sw = Stopwatch.StartNew();
        using var dash = new DashboardViewModel(
            slowTelemetry,
            new FakeProcessTelemetryProvider(),
            settingsStore,
            autoStartPolling: false);

        using var ws = new WorkspaceViewModel(
            dash,
            dash.ProcessProvider,
            settingsStore,
            new InMemoryCredentialStore(),
            new NullDeviceDiscoveryService(),
            new FakeRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: false,
            applyThemeOnConstruct: false,
            deferRemoteConnect: true);

        var window = new MainWindow(ws);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
            sw.Stop();

            // Window must open and paint its first frame well before the 1200ms telemetry provider even starts
            Assert.True(sw.Elapsed.TotalMilliseconds < 500.0, $"First frame took {sw.Elapsed.TotalMilliseconds:F2} ms.");
            Assert.Equal(0, slowTelemetry.SampleCalls);

            // Deferred services start polling without blocking the UI thread
            var deferSw = Stopwatch.StartNew();
            ws.StartDeferredServices(startLocalPolling: true, startDiscovery: false, checkUpdates: false);
            deferSw.Stop();
            Assert.True(deferSw.Elapsed.TotalMilliseconds < 50.0, $"StartDeferredServices blocked for {deferSw.Elapsed.TotalMilliseconds:F2} ms.");

            // Wait briefly for the slow sample task to begin
            await Task.Delay(50);
            Assert.True(slowTelemetry.SampleCalls >= 1);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void ReleasePackagingScripts_ConfigureReadyToRunAndStripDebugBloat()
    {
        string repoRoot = LocateRepoRoot();
        string linuxPkg = File.ReadAllText(Path.Combine(repoRoot, "scripts", "package-linux.sh"));
        string winPkg = File.ReadAllText(Path.Combine(repoRoot, "scripts", "package.ps1"));

        // Linux self-contained bundles keep Composite R2R
        Assert.Contains("PublishReadyToRun=true", linuxPkg, StringComparison.Ordinal);
        Assert.Contains("PublishReadyToRunComposite=true", linuxPkg, StringComparison.Ordinal);

        // Windows bundles use Per-Assembly R2R (no monolithic composite image) and strip debugger bloat
        Assert.Contains("PublishReadyToRun=true", winPkg, StringComparison.Ordinal);
        Assert.DoesNotContain("PublishReadyToRunComposite=true", winPkg, StringComparison.Ordinal);
        Assert.Contains("DebuggerSupport=false", winPkg, StringComparison.Ordinal);
        Assert.Contains("DebugType=none", winPkg, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void SettingsModal_MaterializesTabsLazilyAndCachesVisitedTabs()
    {
        var settingsStore = new InMemorySettingsStore(new AppSettings());
        using var dash = new DashboardViewModel(
            new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot()),
            new FakeProcessTelemetryProvider(),
            settingsStore,
            autoStartPolling: false);

        using var ws = new WorkspaceViewModel(
            dash,
            dash.ProcessProvider,
            settingsStore,
            new InMemoryCredentialStore(),
            new NullDeviceDiscoveryService(),
            new FakeRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: false,
            applyThemeOnConstruct: false,
            deferRemoteConnect: true);

        var window = new MainWindow(ws);
        window.Show();
        try
        {
            ws.OpenSettings(SettingsTabId.General);
            Dispatcher.UIThread.RunJobs();

            // Initially only the active General tab is materialized
            Assert.Equal(1, window.SettingsOverlay.MaterializedTabCount);
            Assert.True(window.SettingsOverlay.IsTabMaterialized(SettingsTabId.General));
            Assert.False(window.SettingsOverlay.IsTabMaterialized(SettingsTabId.Appearance));

            // Visiting additional tabs materializes each tab once on demand
            ws.SettingsModal.SelectTab(SettingsTabId.Appearance);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, window.SettingsOverlay.MaterializedTabCount);
            Assert.True(window.SettingsOverlay.IsTabMaterialized(SettingsTabId.Appearance));

            // Revisiting General reuses the cached view without rematerializing
            ws.SettingsModal.SelectTab(SettingsTabId.General);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, window.SettingsOverlay.MaterializedTabCount);

            foreach (SettingsTabId tab in Enum.GetValues<SettingsTabId>())
            {
                ws.SettingsModal.SelectTab(tab);
                Dispatcher.UIThread.RunJobs();
                Assert.True(window.SettingsOverlay.IsTabMaterialized(tab));
            }

            Assert.Equal(6, window.SettingsOverlay.MaterializedTabCount);
        }
        finally
        {
            window.Close();
        }
    }

    private static string LocateRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Tessel.sln"))) return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new FileNotFoundException("Could not locate repository root (Tessel.sln).");
    }

    private sealed class DelayedTelemetryProvider(TimeSpan delay) : ITelemetryProvider
    {
        private int _calls;
        public int SampleCalls => Volatile.Read(ref _calls);

        public async Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            await Task.Delay(delay, ct).ConfigureAwait(false);
            return TelemetryFixtures.CreateSnapshot();
        }

        public void Dispose() { }
    }
}
