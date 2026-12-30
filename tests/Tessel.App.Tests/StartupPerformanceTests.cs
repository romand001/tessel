using System.Diagnostics;
using System.Windows;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// Structural startup regression tests verifying lazy modal/tray instantiation, idle post-launch
/// modal pre-warming, non-blocking Windows telemetry constructors, and deferred background service startup.
/// </summary>
public sealed class StartupPerformanceTests
{
    [Fact]
    public Task MainWindow_DefersAllFiveModalsAtLaunchAndPrewarmsOnIdle()
    {
        return StaTestHelper.RunAsync(async () =>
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
                new DefaultRemoteAgentClientFactory(),
                startDiscovery: false,
                restoreSavedLayout: false,
                applyThemeOnConstruct: false,
                deferRemoteConnect: true);

            var window = new MainWindow(ws) { ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                // Zero modal views should exist at initial window paint
                Assert.False(window.HasAnyMaterializedModal);
                Assert.False(window.AreAllModalsMaterialized);

                // Idle pre-warm materializes all 5 modals while keeping every modal collapsed
                window.ScheduleIdleModalPrewarm(initialDelayMs: 0, stepDelayMs: 0);
                var deadline = Stopwatch.StartNew();
                while (!window.AreAllModalsMaterialized && deadline.ElapsedMilliseconds < 2000)
                {
                    StaTestHelper.FlushDispatcher();
                    await Task.Delay(10);
                }

                StaTestHelper.FlushDispatcher();
                Assert.True(window.AreAllModalsMaterialized);
                Assert.False(ws.IsAnyModalOpen);
                Assert.Equal(Visibility.Collapsed, window.SettingsOverlay.Visibility);
                Assert.Equal(Visibility.Collapsed, window.CommandPaletteOverlay.Visibility);
                Assert.Equal(Visibility.Collapsed, window.DeviceSelectorOverlay.Visibility);
                Assert.Equal(Visibility.Collapsed, window.ProcessPickerOverlay.Visibility);
                Assert.Equal(Visibility.Collapsed, window.ProcessDetailOverlay.Visibility);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void WindowsTrayAndTelemetryConstructors_DeferHeavyInitialization()
    {
        using var tray = new WindowsTrayAndNotificationService();
        Assert.False(tray.IsMaterialized);
        tray.SetVisible(false);
        tray.UpdateAlwaysOnTopState(true);
        Assert.False(tray.IsMaterialized);

        // Hardware/process telemetry constructors must not eagerly open PawnIO, WMI, or PDH categories
        var sw = Stopwatch.StartNew();
        using var lhm = new LibreHardwareMonitorProvider();
        using var native = new NativeWindowsTelemetryProvider();
        using var proc = new ProcessTelemetryProvider();
        sw.Stop();

        Assert.False(lhm.IsReady);
        Assert.True(sw.Elapsed.TotalMilliseconds < 250.0, $"Constructors took {sw.Elapsed.TotalMilliseconds:F2} ms.");
    }
}
