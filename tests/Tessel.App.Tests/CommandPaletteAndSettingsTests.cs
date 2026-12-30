using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Tessel.App.Services;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;
using Xunit;

namespace Tessel.App.Tests;

/// <summary>
/// Non-elevated STA & ViewModel test suite covering the Command Palette (Ctrl+Shift+P),
/// 6-tab left-rail Settings modal (Ctrl+,), dynamic theme switching, custom shortcuts,
/// OS notification dispatch & cooldown, Close-to-Tray lifecycle, backward-compatible SettingsStore,
/// and SHA-256-verified GitHub Release download & install flow.
/// </summary>
public sealed class CommandPaletteAndSettingsTests
{
    [Fact]
    public Task CommandPalette_ExecutesCommandsRecordsMruAndJumpsToSettingsTabs()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settingsStore = new InMemorySettingsStore(new AppSettings());
            var lifecycle = new RecordingLifecycleService();
            var notifications = new RecordingNotificationService();
            var startup = new RecordingStartupService();
            var tray = new RecordingTrayService();

            using var dash = new DashboardViewModel(
                new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot(packageTempC: 65.0)),
                new FakeProcessTelemetryProvider(),
                settingsStore,
                autoStartPolling: false);
            await dash.SampleOnceAsync();

            using var ws = new WorkspaceViewModel(
                dash,
                dash.ProcessProvider,
                settingsStore,
                new InMemoryCredentialStore(),
                new NullDeviceDiscoveryService(),
                new DefaultRemoteAgentClientFactory(),
                startDiscovery: false,
                restoreSavedLayout: false,
                notificationService: notifications,
                startupService: startup,
                trayIconService: tray,
                lifecycleService: lifecycle,
                settingsFilePath: @"C:\Temp\Tessel\settings.json");

            try
            {
                // Open Command Palette and fuzzy-search for Notifications tab
                ws.OpenCommandPalette();
                Assert.True(ws.IsCommandPaletteOpen);
                ws.CommandPalette.SearchText = "noti";
                Assert.NotNull(ws.CommandPalette.SelectedItem);
                Assert.Equal(CommandIds.SettingsNotifications, ws.CommandPalette.SelectedItem!.Id);

                await ws.ExecuteCommandAsync(ws.CommandPalette.SelectedItem.Id, recordMru: true);
                Assert.True(ws.IsSettingsOpen);
                Assert.Equal(SettingsTabId.Notifications, ws.SettingsModal.ActiveTab);
                Assert.Equal(CommandIds.SettingsNotifications, ws.Settings.RecentCommandIds[0]);

                // Reopen palette with empty query -> MRU item ranks first
                ws.OpenCommandPalette();
                Assert.Equal(CommandIds.SettingsNotifications, ws.CommandPalette.FilteredCommands[0].Id);
                Assert.True(ws.CommandPalette.FilteredCommands[0].IsRecent);

                // Toggle temperature unit -> Celsius -> Fahrenheit live
                await ws.ExecuteCommandAsync(CommandIds.ToggleTemperatureUnit, recordMru: true);
                Assert.Equal(TemperatureUnit.Fahrenheit, ws.Settings.TemperatureUnit);
                Assert.EndsWith("°F", dash.CpuTempText);

                // Copy telemetry snapshot & restart/quit hooks
                await ws.ExecuteCommandAsync(CommandIds.CopySnapshot, recordMru: true);
                Assert.Contains("CPU:", lifecycle.LastClipboardText);

                await ws.ExecuteCommandAsync(CommandIds.OpenSettingsFolder);
                Assert.Equal(@"C:\Temp\Tessel\settings.json", lifecycle.LastOpenedFolder);

                await ws.ExecuteCommandAsync(CommandIds.RestartApp);
                Assert.Equal(1, lifecycle.RestartCalls);
            }
            finally
            {
                ThemeManager.Apply(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);
            }
        });
    }

    [Fact]
    public Task SettingsModal_AllSixTabsApplyLiveAndEnforceGuards()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settingsStore = new InMemorySettingsStore(new AppSettings());
            var notifications = new RecordingNotificationService();
            var startup = new RecordingStartupService();
            var tray = new RecordingTrayService();

            using var dash = new DashboardViewModel(
                new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot(packageTempC: 90.0)),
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
                notificationService: notifications,
                startupService: startup,
                trayIconService: tray);

            var window = new MainWindow(ws) { ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                ws.OpenSettings(SettingsTabId.General);
                Assert.True(ws.IsSettingsOpen);

                // General: Startup & MinimizeToTray
                ws.SettingsModal.LaunchOnStartup = true;
                Assert.True(startup.Enabled);
                ws.SettingsModal.MinimizeToTray = true;
                Assert.True(tray.IsVisible);

                // Appearance: switch through DaylightLight + Emerald live and verify DynamicResource updates
                ws.SettingsModal.SelectTab(SettingsTabId.Appearance);
                ws.SettingsModal.ThemeId = ThemePresetId.DaylightLight;
                ws.SettingsModal.AccentId = AccentPresetId.Emerald;
                ws.SettingsModal.UiScale = UiScalePreset.Comfortable;
                ws.SettingsModal.ShowSparklineFill = false;
                ws.SettingsModal.ShowHeatmapGlow = false;

                var canvasBrush = Assert.IsType<SolidColorBrush>(window.TryFindResource("CanvasBrush"));
                Assert.Equal(Color.FromRgb(0xF3, 0xF5, 0xF8), canvasBrush.Color);
                Assert.Equal(1.10, ws.UiScaleFactor, 3);
                Assert.False(dash.ShowSparklineFill);
                Assert.False(dash.ShowHeatmapGlow);

                // Telemetry: units, history window, custom thresholds, tile hiding guard
                ws.SettingsModal.SelectTab(SettingsTabId.Telemetry);
                ws.SettingsModal.TemperatureUnit = TemperatureUnit.Fahrenheit;
                ws.SettingsModal.NetworkUnit = NetworkUnit.BytesPerSecond;
                ws.SettingsModal.HistoryWindowSeconds = 120;
                Assert.Equal(120, dash.HistoryStore.HistoryWindowSeconds);

                ws.SettingsModal.ShowStorageTile = false;
                ws.SettingsModal.ShowNetworkTile = false;
                Assert.DoesNotContain(DashboardTileId.Storage, dash.VisibleTiles);
                Assert.DoesNotContain(DashboardTileId.Network, dash.VisibleTiles);

                // Attempt to hide every remaining core tile -> last core tile guard blocks it
                ws.SettingsModal.ShowGpuTile = false;
                ws.SettingsModal.ShowMemoryTile = false;
                ws.SettingsModal.ShowThermalsPowerTile = false;
                ws.SettingsModal.ShowCpuTile = false;
                Assert.True(ws.SettingsModal.HasTileGuardMessage);
                Assert.Single(dash.VisibleTiles);

                // Notifications: enable & verify thermal alert + cooldown + test notification
                ws.SettingsModal.SelectTab(SettingsTabId.Notifications);
                ws.SettingsModal.NotificationsEnabled = true;
                ws.SettingsModal.NotifyOnThermalAlert = true;
                ws.SettingsModal.ThermalAlertTempC = 85.0;
                await dash.SampleOnceAsync();
                await dash.SampleOnceAsync(); // suppressed by cooldown
                Assert.Single(notifications.Sent);
                Assert.Equal(NotificationCategory.Thermal, notifications.Sent[0].Category);

                ws.SettingsModal.SendTestNotification();
                Assert.Equal(2, notifications.Sent.Count);

                // Shortcuts: conflict detection, valid remap, live dropdown text update, reset
                ws.SettingsModal.SelectTab(SettingsTabId.Shortcuts);
                ws.SettingsModal.BeginRecording(CommandIds.OpenSettings);
                Assert.True(ws.SettingsModal.IsRecordingShortcut);

                Assert.True(ShortcutChord.TryParse("Primary+P", out ShortcutChord conflictChord));
                Assert.False(ws.SettingsModal.TryApplyRecordedChord(conflictChord));
                Assert.True(ws.SettingsModal.HasShortcutConflictWarning);

                Assert.True(ShortcutChord.TryParse("Primary+Shift+K", out ShortcutChord validChord));
                Assert.True(ws.SettingsModal.TryApplyRecordedChord(validChord));
                Assert.Equal("Ctrl+Shift+K", ws.SettingsShortcutText);

                ws.SettingsModal.ResetAllShortcuts();
                Assert.Equal("Ctrl+,", ws.SettingsShortcutText);

                // Close-to-Tray: closing window hides instead of disposing when MinimizeToTray == true
                window.Close();
                Assert.False(ws.IsExplicitQuitRequested);
            }
            finally
            {
                ws.RequestExplicitQuit();
                window.Close();
                ThemeManager.Apply(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);
            }
        });
    }

    [Fact]
    public Task SettingsModal_UsesModernObsidianControlsWithZeroLegacyCheckBoxes()
    {
        return StaTestHelper.RunAsync(async () =>
        {
            var settingsStore = new InMemorySettingsStore(new AppSettings());
            using var dash = new DashboardViewModel(
                new FakeTelemetryProvider(() => TelemetryFixtures.CreateSnapshot()),
                new FakeProcessTelemetryProvider(),
                settingsStore,
                autoStartPolling: false);
            await dash.SampleOnceAsync();

            using var ws = new WorkspaceViewModel(
                dash,
                dash.ProcessProvider,
                settingsStore,
                new InMemoryCredentialStore(),
                new NullDeviceDiscoveryService(),
                new DefaultRemoteAgentClientFactory(),
                startDiscovery: false,
                restoreSavedLayout: false,
                notificationService: new RecordingNotificationService(),
                startupService: new RecordingStartupService(),
                trayIconService: new RecordingTrayService(),
                lifecycleService: new RecordingLifecycleService());

            var window = new MainWindow(ws) { ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                ws.OpenSettings(SettingsTabId.General);
                window.UpdateLayout();
                StaTestHelper.FlushDispatcher();

                SettingsModal? settingsModal = FindLogicalChildren<SettingsModal>(window).FirstOrDefault();
                Assert.NotNull(settingsModal);

                // Initially only the active General tab is materialized (lazy per-tab templates)
                Assert.Equal(1, settingsModal!.MaterializedTabCount);
                Assert.True(settingsModal.IsTabMaterialized(SettingsTabId.General));
                Assert.False(settingsModal.IsTabMaterialized(SettingsTabId.Appearance));

                var switchStyle = Assert.IsType<Style>(window.TryFindResource("ObsidianToggleSwitchStyle"));
                var chipStyle = Assert.IsType<Style>(window.TryFindResource("ObsidianToggleChipStyle"));
                var inputStyle = Assert.IsType<Style>(window.TryFindResource("ObsidianTextBoxStyle"));

                // Toggle the first switch on General tab (Always on Top) and verify live ViewModel sync
                List<ToggleButton> generalSwitches = FindLogicalChildren<ToggleButton>(settingsModal)
                    .Where(tb => ReferenceEquals(tb.Style, switchStyle))
                    .ToList();
                Assert.Equal(4, generalSwitches.Count);
                generalSwitches[0].IsChecked = true;
                Assert.True(ws.SettingsModal.AlwaysOnTop);

                // Step through all 6 tabs and verify modern Obsidian controls with zero legacy CheckBoxes
                int totalSwitches = 0;
                int totalChips = 0;
                int totalInputs = 0;

                foreach (SettingsTabId tab in Enum.GetValues<SettingsTabId>())
                {
                    ws.SettingsModal.SelectTab(tab);
                    window.UpdateLayout();
                    StaTestHelper.FlushDispatcher();

                    Assert.True(settingsModal.IsTabMaterialized(tab));
                    Assert.Empty(FindLogicalChildren<CheckBox>(settingsModal));

                    List<ToggleButton> tabToggles = FindLogicalChildren<ToggleButton>(settingsModal).ToList();
                    totalSwitches += tabToggles.Count(tb => ReferenceEquals(tb.Style, switchStyle));
                    totalChips += tabToggles.Count(tb => ReferenceEquals(tb.Style, chipStyle));

                    List<TextBox> tabInputs = FindLogicalChildren<TextBox>(settingsModal).ToList();
                    Assert.All(tabInputs, tb => Assert.Same(inputStyle, tb.Style));
                    totalInputs += tabInputs.Count;
                }

                Assert.Equal(6, settingsModal.MaterializedTabCount);
                Assert.Equal(12, totalSwitches);
                Assert.Equal(7, totalChips);
                Assert.Equal(7, totalInputs);
            }
            finally
            {
                ws.RequestExplicitQuit();
                window.Close();
                ThemeManager.Apply(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);
            }
        });
    }

    private static IEnumerable<T> FindLogicalChildren<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (object? child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject dep) continue;
            if (dep is T typed) yield return typed;
            foreach (T nested in FindLogicalChildren<T>(dep)) yield return nested;
        }
    }

    [Fact]
    public async Task GitHubReleaseUpdateService_VerifiesSha256StrictlyAndRejectsMismatch()
    {
        byte[] payload = Encoding.UTF8.GetBytes("mock-tessel-setup-installer-bytes");
        string goodSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string badSha = new string('0', 64);

        const string assetName = "Tessel-v0.9.0-Windows-x64-Setup.exe";
        const string assetUrl = "https://github.com/romand001/tessel/releases/download/v0.9.0/Tessel-v0.9.0-Windows-x64-Setup.exe";
        const string sumsUrl = "https://github.com/romand001/tessel/releases/download/v0.9.0/SHA256SUMS.txt";

        var updateInfo = new ReleaseUpdateInfo(
            "0.2.0", "0.9.0", "v0.9.0", true, false, "Notes",
            "https://github.com/romand001/tessel/releases/tag/v0.9.0",
            assetName, assetUrl, sumsUrl);

        // Case 1: Matching SHA-256 launches verified file
        string? launchedPath = null;
        var goodHandler = new StubHttpMessageHandler(new Dictionary<string, (byte[] Body, string ContentType)>
        {
            [sumsUrl] = (Encoding.UTF8.GetBytes($"{goodSha}  {assetName}\n"), "text/plain"),
            [assetUrl] = (payload, "application/octet-stream")
        });
        var goodService = new GitHubReleaseUpdateService(new HttpClient(goodHandler), path => { launchedPath = path; return true; });
        UpdateInstallResult ok = await goodService.DownloadVerifyAndLaunchAsync(updateInfo);
        Assert.True(ok.Succeeded);
        Assert.NotNull(launchedPath);
        Assert.True(File.Exists(launchedPath));
        File.Delete(launchedPath);

        // Case 2: Mismatched SHA-256 deletes file and refuses to launch
        string? badLaunchedPath = null;
        var badHandler = new StubHttpMessageHandler(new Dictionary<string, (byte[] Body, string ContentType)>
        {
            [sumsUrl] = (Encoding.UTF8.GetBytes($"{badSha}  {assetName}\n"), "text/plain"),
            [assetUrl] = (payload, "application/octet-stream")
        });
        var badService = new GitHubReleaseUpdateService(new HttpClient(badHandler), path => { badLaunchedPath = path; return true; });
        UpdateInstallResult fail = await badService.DownloadVerifyAndLaunchAsync(updateInfo);
        Assert.False(fail.Succeeded);
        Assert.Null(badLaunchedPath);
        Assert.Contains("SHA-256", fail.Message);
    }

    [Fact]
    public void SettingsStore_LoadsLegacyJsonLackingCustomizationFieldsCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"tessel-legacy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "settings.json");

        try
        {
            // Minimal pre-customization settings.json
            File.WriteAllText(path, """
            {
              "WindowWidth": 1100,
              "WindowHeight": 700,
              "AlwaysOnTop": true,
              "SamplingIntervalMs": 500,
              "CoreDisplayMode": "Logical"
            }
            """);

            var store = new SettingsStore(path);
            AppSettings loaded = store.Load();

            Assert.True(loaded.AlwaysOnTop);
            Assert.Equal(500, loaded.SamplingIntervalMs);
            Assert.Equal(CoreDisplayMode.Logical, loaded.CoreDisplayMode);
            Assert.Equal(ThemePresetId.ObsidianDark, loaded.ThemeId);
            Assert.Equal(AccentPresetId.Cyan, loaded.AccentId);
            Assert.Equal(TemperatureUnit.Celsius, loaded.TemperatureUnit);
            Assert.Equal(60, loaded.HistoryWindowSeconds);
            Assert.True(loaded.RestoreWorkspaceLayout);
            Assert.False(loaded.MinimizeToTray);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<AppNotification> Sent { get; } = new();
        public void Send(AppNotification notification) => Sent.Add(notification);
    }

    private sealed class RecordingStartupService : IStartupRegistrationService
    {
        public bool IsSupported => true;
        public bool Enabled { get; private set; }
        public bool IsEnabled() => Enabled;
        public bool TrySetEnabled(bool enabled, out string? errorMessage) { Enabled = enabled; errorMessage = null; return true; }
    }

    private sealed class RecordingTrayService : ITrayIconService
    {
        public bool IsVisible { get; private set; }
        public bool AlwaysOnTop { get; private set; }
        public event EventHandler? ShowWindowRequested { add { } remove { } }
        public event EventHandler? CommandPaletteRequested { add { } remove { } }
        public event EventHandler? SettingsRequested { add { } remove { } }
        public event EventHandler? ToggleAlwaysOnTopRequested { add { } remove { } }
        public event EventHandler? RestartRequested { add { } remove { } }
        public event EventHandler? QuitRequested { add { } remove { } }
        public void SetVisible(bool visible) => IsVisible = visible;
        public void UpdateAlwaysOnTopState(bool alwaysOnTop) => AlwaysOnTop = alwaysOnTop;
        public void Dispose() { }
    }

    private sealed class RecordingLifecycleService : IAppLifecycleService
    {
        public int RestartCalls { get; private set; }
        public int QuitCalls { get; private set; }
        public string? LastOpenedFolder { get; private set; }
        public string? LastOpenedUrl { get; private set; }
        public string? LastClipboardText { get; private set; }

        public void RestartApplication() => RestartCalls++;
        public void QuitApplication() => QuitCalls++;
        public void OpenFolderInFileManager(string path) => LastOpenedFolder = path;
        public void OpenUrlInBrowser(string url) => LastOpenedUrl = url;
        public void CopyTextToClipboard(string text) => LastClipboardText = text;
    }

    private sealed class StubHttpMessageHandler(Dictionary<string, (byte[] Body, string ContentType)> responses) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            if (responses.TryGetValue(url, out var entry))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(entry.Body)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
