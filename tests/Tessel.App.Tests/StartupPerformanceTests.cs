using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// Structural and behavioral startup/interactive latency regression tests covering lazy modal/MiniStrip/menu
/// instantiation, detached ThemeManager swaps, local Sensor Pipe zero-idle &amp; security invariants,
/// graceful fallback + live reconnect, per-user single-instance wake, progressive Ctrl+P sampling,
/// unprivileged HKCU logon startup, and packaging/manifest/PDH architecture guards.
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

                // Zero modal views, zero MiniStripView, and zero dropdown menu content should exist at wide startup
                Assert.False(window.HasAnyMaterializedModal);
                Assert.False(window.AreAllModalsMaterialized);
                Assert.False(window.HasMaterializedMiniStrip);
                Assert.False(window.HasMaterializedMenuPopup);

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
    public Task MainWindow_DefersTesselMenuPopupUntilClickedAndRestoresFromHiddenState()
    {
        return StaTestHelper.RunAsync(() =>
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

                Assert.False(window.HasMaterializedMenuPopup);
                Assert.False(window.HasMaterializedMiniStrip);

                // Clicking TESSEL menu button lazily materializes the dropdown popup content
                Button? menuBtn = window.FindName("TesselMenuButton") as Button;
                Assert.NotNull(menuBtn);
                menuBtn!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                StaTestHelper.FlushDispatcher();
                Assert.True(window.HasMaterializedMenuPopup);

                // Single-instance wake restores a hidden window without crashing
                window.Hide();
                Assert.False(window.IsVisible);
                window.RestoreAndActivate();
                Assert.True(window.IsVisible);
                Assert.Equal(WindowState.Normal, window.WindowState);
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task ThemeManager_UsesDetachedMergedDictionarySwapWithFrozenBrushes()
    {
        return StaTestHelper.RunAsync(() =>
        {
            Assert.True(ThemeManager.IsCompiledDefault(ThemePresetId.ObsidianDark, AccentPresetId.Cyan));
            Assert.False(ThemeManager.IsCompiledDefault(ThemePresetId.DaylightLight, AccentPresetId.Cyan));
            Assert.False(ThemeManager.IsCompiledDefault(ThemePresetId.ObsidianDark, AccentPresetId.Emerald));

            var hostResources = new ResourceDictionary();
            ThemeManager.SwapPaletteDictionary(hostResources, ThemeCatalog.Resolve(ThemePresetId.DaylightLight, AccentPresetId.Emerald));
            Assert.Single(hostResources.MergedDictionaries);
            var lightCanvas = Assert.IsType<SolidColorBrush>(hostResources["CanvasBrush"]);
            Assert.Equal(Color.FromRgb(0xF3, 0xF5, 0xF8), lightCanvas.Color);
            Assert.True(lightCanvas.IsFrozen);

            // Second swap replaces the detached dictionary in-place rather than leaking merged dictionaries
            ThemeManager.SwapPaletteDictionary(hostResources, ThemeCatalog.Resolve(ThemePresetId.ObsidianDark, AccentPresetId.Cyan));
            Assert.Single(hostResources.MergedDictionaries);
            var darkCanvas = Assert.IsType<SolidColorBrush>(hostResources["CanvasBrush"]);
            Assert.Equal(Color.FromRgb(0x0E, 0x10, 0x14), darkCanvas.Color);
            Assert.True(darkCanvas.IsFrozen);

            // Live Apply swaps cleanly inside Application.Current.Resources without touching an isolated fallback dictionary
            var untouchedWindowResources = new ResourceDictionary();
            try
            {
                ThemeManager.Apply(ThemePresetId.DaylightLight, AccentPresetId.Emerald, untouchedWindowResources);
                if (Application.Current is not null)
                {
                    Assert.Empty(untouchedWindowResources.MergedDictionaries);
                    var appCanvas = Assert.IsType<SolidColorBrush>(Application.Current.Resources["CanvasBrush"]);
                    Assert.Equal(Color.FromRgb(0xF3, 0xF5, 0xF8), appCanvas.Color);
                }
            }
            finally
            {
                ThemeManager.Apply(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);
            }

            return Task.CompletedTask;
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

    [Fact]
    public async Task LocalSensorPipe_EnforcesLocalOnlyZeroIdleCoalescedOnDemandSamplingAndReadOnlySecurity()
    {
        // Security invariants: PIPE_REJECT_REMOTE_CLIENTS (0x8) and local-only DACL
        const uint pipeRejectRemoteClients = 0x00000008;
        Assert.Equal(pipeRejectRemoteClients, LocalSensorPipeServer.PipeModeFlags & pipeRejectRemoteClients);
        Assert.Contains("(A;;GA;;;SY)", LocalSensorPipeServer.DefaultSecurityDescriptorSddl, StringComparison.Ordinal);
        Assert.Contains("(A;;GA;;;BA)", LocalSensorPipeServer.DefaultSecurityDescriptorSddl, StringComparison.Ordinal);
        Assert.Contains("(A;;GRGW;;;AU)", LocalSensorPipeServer.DefaultSecurityDescriptorSddl, StringComparison.Ordinal);

        string pipeName = $"TesselTestSensors_{Guid.NewGuid():N}";
        var stubSnapshot = new LibreHardwareSnapshot(
            HasHardwareSensors: true,
            CpuName: "AMD Ryzen AI 9 HX PRO 370",
            CpuPackageTempC: 61.5,
            CpuPackagePowerWatts: 31.2,
            CpuClockMHz: 4250.0,
            CpuLoadPercent: 22.0,
            CpuCoreClocksMHz: [4250.0, 4200.0],
            CpuCoreTempsC: [59.0, 61.5],
            CpuCorePowersWatts: [3.2, 3.0],
            GpuName: "AMD Radeon 890M",
            GpuUtilizationPercent: 18.0,
            GpuCoreClockMHz: 1900.0,
            GpuTempC: 51.0,
            GpuHotspotTempC: 55.0,
            GpuPowerWatts: 11.4,
            GpuVramUsedMB: 1024.0,
            GpuVramTotalMB: 4096.0,
            GpuSharedMemoryUsedMB: 256.0,
            StorageTemperatures: [new LhmStorageTemperature("NVMe0", "/nvme/0", 42.0)],
            Fans: [new FanReading("CPU Fan", 1750.0)],
            Temperatures: [new TemperatureReading("CPU", "CPU Package", 61.5)],
            Battery: null);

        await using var server = new LocalSensorPipeServer(
            sampleProvider: () => stubSnapshot,
            isReadyProvider: () => true,
            serviceVersion: "0.7.0",
            pipeName: pipeName,
            coalesceWindow: TimeSpan.FromMilliseconds(250));
        server.Start();

        // Zero periodic background polling while idle
        await Task.Delay(80);
        Assert.Equal(0, server.SampleInvocationCount);

        var client = new LocalSensorPipeClient(pipeName);
        Assert.True(client.IsPipeAvailable());

        // Ping must succeed without triggering a hardware poll
        SensorPipeResponse? ping = await client.TryPingAsync(timeoutMs: 500);
        Assert.NotNull(ping);
        Assert.True(ping!.Ok);
        Assert.True(ping.Ready);
        Assert.Equal("0.7.0", ping.ServiceVersion);
        Assert.Equal(0, server.SampleInvocationCount);

        // First on-demand sample triggers 1 provider poll; immediate second call coalesces within 250ms
        LibreHardwareSnapshot? first = await client.TrySampleAsync(connectTimeoutMs: 250, ioTimeoutMs: 500);
        Assert.NotNull(first);
        Assert.Equal(61.5, first!.CpuPackageTempC);
        Assert.Single(first.Fans);
        Assert.Equal(1750.0, first.Fans[0].Rpm);
        Assert.Equal(1, server.SampleInvocationCount);

        LibreHardwareSnapshot? coalesced = await client.TrySampleAsync(connectTimeoutMs: 250, ioTimeoutMs: 500);
        Assert.NotNull(coalesced);
        Assert.Equal(1, server.SampleInvocationCount);

        // Reject mutating/unknown commands strictly
        byte[] badCmd = Encoding.UTF8.GetBytes("{\"v\":1,\"op\":\"kill\"}");
        SensorPipeResponse? badResp = await client.SendRawRequestAsync(badCmd, connectTimeoutMs: 250, ioTimeoutMs: 500);
        Assert.NotNull(badResp);
        Assert.False(badResp!.Ok);
        Assert.Equal(SensorPipeConstants.ErrorUnsupportedCommand, badResp.Error);

        // Reject oversized requests (> 4 KiB) strictly
        byte[] oversized = new byte[SensorPipeConstants.MaxRequestBytes + 128];
        Array.Fill(oversized, (byte)'x');
        SensorPipeResponse? oversizedResp = await client.SendRawRequestAsync(oversized, connectTimeoutMs: 250, ioTimeoutMs: 500);
        Assert.NotNull(oversizedResp);
        Assert.False(oversizedResp!.Ok);
        Assert.Equal(SensorPipeConstants.ErrorInvalidFrame, oversizedResp.Error);
    }

    [Fact]
    public async Task CompositeTelemetryProvider_FallsBackGracefullyAndAutoReconnectsToSensorPipeWithoutRestart()
    {
        string pipeName = $"TesselReconnect_{Guid.NewGuid():N}";
        using var native = new NativeWindowsTelemetryProvider();
        using var lhm = new LibreHardwareMonitorProvider(eagerInitialize: false);
        var pipeClient = new LocalSensorPipeClient(pipeName);

        using var composite = new CompositeTelemetryProvider(
            native,
            lhm,
            ownsProviders: false,
            progressiveHardwareInit: false,
            pipeClient: pipeClient);

        // Phase 1: service absent -> native OS telemetry works cleanly unprivileged with zero exceptions
        SystemTelemetrySnapshot initial = await composite.SampleAsync();
        Assert.False(composite.IsUsingLocalSensorService);
        Assert.True(initial.Cpu.PhysicalCoreCount >= 1);
        Assert.True(initial.Memory.TotalGB > 0.0);

        // Phase 2: service starts later -> reconnect picks up full sensor readings without app restart
        var liveSensors = new LibreHardwareSnapshot(
            HasHardwareSensors: true,
            CpuName: null,
            CpuPackageTempC: 64.0,
            CpuPackagePowerWatts: 33.0,
            CpuClockMHz: 4100.0,
            CpuLoadPercent: null,
            CpuCoreClocksMHz: Array.Empty<double?>(),
            CpuCoreTempsC: Array.Empty<double?>(),
            CpuCorePowersWatts: Array.Empty<double?>(),
            GpuName: "Test GPU",
            GpuUtilizationPercent: 25.0,
            GpuCoreClockMHz: 1850.0,
            GpuTempC: 52.0,
            GpuHotspotTempC: 56.0,
            GpuPowerWatts: 18.0,
            GpuVramUsedMB: 1500.0,
            GpuVramTotalMB: 8192.0,
            GpuSharedMemoryUsedMB: null,
            StorageTemperatures: Array.Empty<LhmStorageTemperature>(),
            Fans: [new FanReading("System Fan", 1800.0)],
            Temperatures: [new TemperatureReading("CPU", "CPU Package", 64.0)],
            Battery: null);

        await using var server = new LocalSensorPipeServer(
            sampleProvider: () => liveSensors,
            isReadyProvider: () => true,
            pipeName: pipeName);
        server.Start();

        composite.TriggerSensorServiceReconnect();
        SystemTelemetrySnapshot enriched = await composite.SampleAsync();
        Assert.True(composite.IsUsingLocalSensorService);
        Assert.Equal(64.0, enriched.Cpu.PackageTempC);
        Assert.Single(enriched.PowerCooling.Fans);
        Assert.Equal(1800.0, enriched.PowerCooling.Fans[0].Rpm);
    }

    [Fact]
    public async Task SingleInstanceCoordinator_WakesPrimaryQuicklyAndReleasesOwnershipForRestart()
    {
        string id = Guid.NewGuid().ToString("N");
        string mutexName = $@"Local\Tessel.Test.SingleInstance.{id}";
        string pipeName = $"TesselTestWake_{id}";

        using var primary = new SingleInstanceCoordinator(mutexName, pipeName);
        Assert.True(primary.TryAcquirePrimary());
        Assert.True(primary.IsPrimary);

        var wakeSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.WakeRequested += (_, _) => wakeSignal.TrySetResult(true);

        // Run secondary instance on a guaranteed distinct OS thread (Win32 Mutex is re-entrant on the owning thread)
        var sw = Stopwatch.StartNew();
        bool secondaryAcquired = false;
        bool ack = false;
        var secondaryDone = new ManualResetEventSlim(false);
        var secondaryThread = new Thread(() =>
        {
            try
            {
                using var secondary = new SingleInstanceCoordinator(mutexName, pipeName);
                secondaryAcquired = secondary.TryAcquirePrimary();
                if (!secondaryAcquired)
                {
                    ack = secondary.SignalPrimary(timeoutMs: 500);
                }
            }
            finally
            {
                secondaryDone.Set();
            }
        }) { IsBackground = true };
        secondaryThread.Start();

        Assert.True(secondaryDone.Wait(TimeSpan.FromSeconds(2)));
        bool woken = await wakeSignal.Task.WaitAsync(TimeSpan.FromSeconds(1));
        sw.Stop();

        Assert.False(secondaryAcquired);
        Assert.True(ack);
        Assert.True(woken);
        Assert.True(sw.Elapsed.TotalMilliseconds < 250.0, $"Single-instance wake took {sw.Elapsed.TotalMilliseconds:F2} ms.");

        // Releasing for restart lets the replacement instance claim primary ownership cleanly
        primary.ReleaseForRestart();
        Assert.False(primary.IsPrimary);

        bool replacementAcquired = false;
        var replacementDone = new ManualResetEventSlim(false);
        var replacementThread = new Thread(() =>
        {
            try
            {
                using var replacement = new SingleInstanceCoordinator(mutexName, pipeName);
                replacementAcquired = replacement.TryAcquirePrimary();
            }
            finally
            {
                replacementDone.Set();
            }
        }) { IsBackground = true };
        replacementThread.Start();

        Assert.True(replacementDone.Wait(TimeSpan.FromSeconds(2)));
        Assert.True(replacementAcquired);
    }

    [Fact]
    public async Task ProcessTelemetryProvider_ProgressiveFirstSnapshotReturnsWithoutBlockingPrimeSleep()
    {
        using var provider = new ProcessTelemetryProvider();
        var sw = Stopwatch.StartNew();
        IReadOnlyList<ProcessMetricsSnapshot> snapshot = await provider.SampleProcessesAsync();
        sw.Stop();

        Assert.NotEmpty(snapshot);
        int currentPid = Environment.ProcessId;
        Assert.Contains(snapshot, p => p.Pid == currentPid);
        Assert.True(sw.Elapsed.TotalMilliseconds < 500.0, $"First progressive process snapshot took {sw.Elapsed.TotalMilliseconds:F2} ms.");
    }

    [Fact]
    public void WindowsStartupRegistrationService_TogglesUnprivilegedHkcuRunEntryCleanly()
    {
        string testSubKey = $@"Software\Tessel\Tests\Run_{Guid.NewGuid():N}";
        var service = new WindowsStartupRegistrationService(testSubKey, "TesselTestEntry", cleanupLegacyTask: false);

        try
        {
            Assert.True(service.IsSupported);
            Assert.False(service.IsEnabled());

            Assert.True(service.TrySetEnabled(true, out string? enableErr));
            Assert.Null(enableErr);
            Assert.True(service.IsEnabled());

            Assert.True(service.TrySetEnabled(false, out string? disableErr));
            Assert.Null(disableErr);
            Assert.False(service.IsEnabled());
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(testSubKey, throwOnMissingSubKey: false); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void StartupArchitectureGuards_EnforceAsInvokerZeroWinRtWinFormsFrozenBrushesAndNoPdhCategoryScans()
    {
        string repoRoot = LocateRepoRoot();

        // 1. Windows GUI manifest must run unprivileged (asInvoker) with zero launch UAC prompt
        string manifest = File.ReadAllText(Path.Combine(repoRoot, "src", "Tessel.App", "app.manifest"));
        Assert.Contains("level=\"asInvoker\"", manifest, StringComparison.Ordinal);
        Assert.DoesNotContain("requireAdministrator", manifest, StringComparison.Ordinal);

        // 2. All Windows projects must target net10.0-windows with zero WinRT SDK or WinForms bloat
        string[] winProjects =
        [
            Path.Combine(repoRoot, "src", "Tessel.App", "Tessel.App.csproj"),
            Path.Combine(repoRoot, "src", "Tessel.Windows.Telemetry", "Tessel.Windows.Telemetry.csproj"),
            Path.Combine(repoRoot, "src", "Tessel.Agent", "Tessel.Agent.csproj"),
            Path.Combine(repoRoot, "src", "Tessel.SensorService", "Tessel.SensorService.csproj")
        ];
        foreach (string csproj in winProjects)
        {
            string xml = File.ReadAllText(csproj);
            Assert.Contains("<TargetFramework>net10.0-windows</TargetFramework>", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("windows10.0.19041.0", xml, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UseWindowsForms", xml, StringComparison.OrdinalIgnoreCase);
        }

        // 3. ObsidianTheme.xaml must freeze every SolidColorBrush resource
        string themeXaml = File.ReadAllText(Path.Combine(repoRoot, "src", "Tessel.App", "Themes", "ObsidianTheme.xaml"));
        MatchCollection brushTags = Regex.Matches(themeXaml, @"<SolidColorBrush\b[^>]*>");
        Assert.True(brushTags.Count >= 20, "Expected compiled ObsidianTheme.xaml to declare >= 20 SolidColorBrush resources.");
        foreach (Match match in brushTags)
        {
            Assert.Contains("po:Freeze=\"True\"", match.Value, StringComparison.Ordinal);
        }

        // 4. Zero PerformanceCounterCategory.GetCategories() or Exists() scans in Windows telemetry/app code
        string[] scanDirs =
        [
            Path.Combine(repoRoot, "src", "Tessel.Windows.Telemetry"),
            Path.Combine(repoRoot, "src", "Tessel.App")
        ];
        foreach (string dir in scanDirs)
        {
            foreach (string csFile in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string src = File.ReadAllText(csFile);
                // Strip comments so explanatory comments referencing removed APIs do not trigger false positives
                string codeOnly = Regex.Replace(src, @"//[^\r\n]*|/\*[\s\S]*?\*/", string.Empty);
                Assert.DoesNotContain("PerformanceCounterCategory.GetCategories(", codeOnly, StringComparison.Ordinal);
                Assert.DoesNotContain("PerformanceCounterCategory.Exists(", codeOnly, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void WindowsInstaller_PurgesStaleSelfContainedRuntimeFilesOnUpgrade()
    {
        // Regression guard: upgrading from a pre-0.7.0 self-contained install to a framework-dependent
        // install must purge stale DLLs (especially hostfxr.dll) so the .NET apphost resolves the
        // system-wide .NET 10 runtime instead of looking inside {app} and prompting endlessly.
        string repoRoot = LocateRepoRoot();
        string iss = File.ReadAllText(Path.Combine(repoRoot, "packaging", "Tessel.iss"));

        Assert.Contains("CloseApplications=force", iss, StringComparison.Ordinal);
        Assert.Contains("[InstallDelete]", iss, StringComparison.Ordinal);
        Assert.Contains("Type: files; Name: \"{app}\\*.dll\"", iss, StringComparison.Ordinal);
        Assert.Contains("Type: files; Name: \"{app}\\*.pdb\"", iss, StringComparison.Ordinal);
        Assert.Contains("Type: files; Name: \"{app}\\createdump.exe\"", iss, StringComparison.Ordinal);
        Assert.Contains("Type: files; Name: \"{app}\\Tessel*.deps.json\"", iss, StringComparison.Ordinal);
        Assert.Contains("Type: files; Name: \"{app}\\Tessel*.runtimeconfig.json\"", iss, StringComparison.Ordinal);

        string[] legacyCultureDirs = ["cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-Hans", "zh-Hant"];
        foreach (string dir in legacyCultureDirs)
        {
            Assert.Contains($"Type: filesandordirs; Name: \"{{app}}\\{dir}\"", iss, StringComparison.Ordinal);
        }

        // Preserve Inno Setup's own uninstaller metadata and never wipe the entire {app} tree indiscriminately
        Assert.DoesNotContain("Name: \"{app}\\*\"", iss, StringComparison.Ordinal);
        Assert.DoesNotContain("Name: \"{app}\\unins", iss, StringComparison.OrdinalIgnoreCase);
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
}
