using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Tessel.App.Services;
using Tessel.Core;
using Tessel.Linux.App.Services;

namespace Tessel.Linux.Tests;

/// <summary>
/// Unit tests for Linux XDG settings persistence, AES-256-GCM encrypted credentials,
/// XDG autostart desktop entries, SHA-256 verified Linux AppImage updates, mock-snapshot loader,
/// and design-token parity against <c>shared/design-tokens.json</c>.
/// </summary>
public sealed class LinuxPlatformServicesTests
{
    [Fact]
    public void LinuxSettingsStore_SavesAtomicallyLoadsClampedBoundsAndDegradesCorruptJson()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"tessel-linux-settings-{Guid.NewGuid():N}");
        string file = Path.Combine(dir, "settings.json");

        try
        {
            var store = new LinuxSettingsStore(file, () => (0, 0, 1920, 1080));
            Assert.Equal(Path.GetFullPath(file), store.FilePath);

            // Missing file returns defaults cleanly
            AppSettings initial = store.Load();
            Assert.Equal(ThemePresetId.ObsidianDark, initial.ThemeId);
            Assert.Equal(1000, initial.SamplingIntervalMs);

            // Save customized preferences including off-screen window position
            initial.WindowLeft = 9999;
            initial.WindowTop = -500;
            initial.WindowWidth = 1024;
            initial.WindowHeight = 640;
            initial.ThemeId = ThemePresetId.DaylightLight;
            initial.AccentId = AccentPresetId.Emerald;
            initial.TemperatureUnit = TemperatureUnit.Fahrenheit;
            initial.NetworkUnit = NetworkUnit.BytesPerSecond;
            initial.HistoryWindowSeconds = 120;
            initial.MinimizeToTray = true;
            initial.CustomShortcuts[CommandIds.OpenSettings] = "Primary+Shift+K";
            store.Save(initial);

            AppSettings reloaded = store.Load();
            Assert.Equal(ThemePresetId.DaylightLight, reloaded.ThemeId);
            Assert.Equal(AccentPresetId.Emerald, reloaded.AccentId);
            Assert.Equal(TemperatureUnit.Fahrenheit, reloaded.TemperatureUnit);
            Assert.Equal(NetworkUnit.BytesPerSecond, reloaded.NetworkUnit);
            Assert.Equal(120, reloaded.HistoryWindowSeconds);
            Assert.True(reloaded.MinimizeToTray);
            Assert.Equal("Primary+Shift+K", reloaded.CustomShortcuts[CommandIds.OpenSettings]);
            Assert.InRange(reloaded.WindowLeft!.Value, -1024, 1920);
            Assert.InRange(reloaded.WindowTop!.Value, 0, 1080);

            // Without an explicit virtualBoundsProvider, multi-monitor / 4K bounds are preserved for MainWindow to clamp against live Screens.All
            var multiMonitorStore = new LinuxSettingsStore(file);
            reloaded.WindowLeft = 2560;
            reloaded.WindowTop = 120;
            reloaded.WindowWidth = 1600;
            reloaded.WindowHeight = 1200;
            multiMonitorStore.Save(reloaded);

            AppSettings highRes = multiMonitorStore.Load();
            Assert.Equal(2560.0, highRes.WindowLeft);
            Assert.Equal(120.0, highRes.WindowTop);
            Assert.Equal(1600.0, highRes.WindowWidth);
            Assert.Equal(1200.0, highRes.WindowHeight);

            // Corrupt JSON degrades cleanly to defaults
            File.WriteAllText(file, "{ broken-json");
            AppSettings recovered = store.Load();
            Assert.Equal(ThemePresetId.ObsidianDark, recovered.ThemeId);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LinuxCredentialStore_EncryptsFallbackTokensWithOwnerOnlyPermissions()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"tessel-linux-cred-{Guid.NewGuid():N}");
        try
        {
            const string secretToken = "tessel-super-secret-token-987654321";
            var store = new LinuxCredentialStore(dir, useSecretTool: false);

            Assert.Null(store.GetToken("srv-linux-01"));
            store.SaveToken("srv-linux-01", secretToken);
            Assert.Equal(secretToken, store.GetToken("srv-linux-01"));

            // Ensure token is NOT stored in plaintext on disk
            byte[] rawBytes = File.ReadAllBytes(store.FallbackStorePath);
            string rawUtf8 = Encoding.UTF8.GetString(rawBytes);
            Assert.DoesNotContain(secretToken, rawUtf8, StringComparison.Ordinal);

            if (!OperatingSystem.IsWindows())
            {
                UnixFileMode mode = File.GetUnixFileMode(store.FallbackStorePath);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
            }

            // Re-open store from disk and verify round-trip + deletion
            var reloaded = new LinuxCredentialStore(dir, useSecretTool: false);
            Assert.Equal(secretToken, reloaded.GetToken("srv-linux-01"));
            reloaded.DeleteToken("srv-linux-01");
            Assert.Null(reloaded.GetToken("srv-linux-01"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LinuxStartupRegistrationService_WritesAndRemovesXdgAutostartDesktopEntry()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"tessel-linux-autostart-{Guid.NewGuid():N}");
        string desktopFile = Path.Combine(dir, "tessel.desktop");

        try
        {
            var svc = new LinuxStartupRegistrationService(desktopFile, () => "/opt/tessel/Tessel.AppImage");
            Assert.False(svc.IsEnabled());

            Assert.True(svc.TrySetEnabled(true, out string? err));
            Assert.Null(err);
            Assert.True(svc.IsEnabled());
            string content = File.ReadAllText(desktopFile);
            Assert.Contains("Type=Application", content);
            Assert.Contains("Exec=/opt/tessel/Tessel.AppImage", content);
            Assert.Contains("X-GNOME-Autostart-enabled=true", content);

            Assert.True(svc.TrySetEnabled(false, out err));
            Assert.Null(err);
            Assert.False(svc.IsEnabled());
            Assert.False(File.Exists(desktopFile));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task GitHubReleaseUpdateService_LinuxAppImageVerifiesSha256AndRejectsTampering()
    {
        byte[] payload = Encoding.UTF8.GetBytes("#!/bin/sh\necho verified-appimage\n");
        string goodSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string badSha = new('0', 64);

        const string assetName = "Tessel-v0.4.0-Linux-x86_64.AppImage";
        string releaseJson = $$"""
        {
          "tag_name": "v0.4.0",
          "draft": false,
          "prerelease": false,
          "body": "Linux AppImage release",
          "html_url": "https://github.com/romand001/tessel/releases/tag/v0.4.0",
          "assets": [
            { "name": "{{assetName}}", "browser_download_url": "https://example.test/download/{{assetName}}" },
            { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.test/download/SHA256SUMS.txt" }
          ]
        }
        """;

        // 1. Valid SHA-256 -> succeeds, sets executable mode on Linux, and invokes launcher
        string? launchedPath = null;
        var goodHttp = new HttpClient(new StubHttpHandler(req =>
        {
            string u = req.RequestUri!.AbsoluteUri;
            if (u.Contains("releases/latest")) return TextResponse(releaseJson);
            if (u.EndsWith("SHA256SUMS.txt")) return TextResponse($"{goodSha}  {assetName}\n");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }));

        var updater = new GitHubReleaseUpdateService(goodHttp, path => { launchedPath = path; return true; }, platformKey: "linux-x64");
        ReleaseUpdateInfo info = await updater.CheckForUpdatesAsync("0.2.0", includePrereleases: false);
        Assert.True(info.IsUpdateAvailable);
        Assert.Equal(assetName, info.AssetName);

        UpdateInstallResult okRes = await updater.DownloadVerifyAndLaunchAsync(info);
        Assert.True(okRes.Succeeded);
        Assert.NotNull(launchedPath);
        Assert.True(File.Exists(launchedPath));
        if (OperatingSystem.IsLinux())
        {
            UnixFileMode mode = File.GetUnixFileMode(launchedPath!);
            Assert.True(mode.HasFlag(UnixFileMode.UserExecute));
        }

        // Cleanup verified temp artifact
        try { File.Delete(launchedPath!); } catch { }

        // 2. Tampered SHA-256 -> deletes file and refuses to launch
        launchedPath = null;
        var badHttp = new HttpClient(new StubHttpHandler(req =>
        {
            string u = req.RequestUri!.AbsoluteUri;
            if (u.EndsWith("SHA256SUMS.txt")) return TextResponse($"{badSha}  {assetName}\n");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }));

        var badUpdater = new GitHubReleaseUpdateService(badHttp, path => { launchedPath = path; return true; }, platformKey: "linux-x64");
        UpdateInstallResult failRes = await badUpdater.DownloadVerifyAndLaunchAsync(info);
        Assert.False(failRes.Succeeded);
        Assert.Null(launchedPath);
        Assert.Contains("SHA-256", failRes.Message, StringComparison.OrdinalIgnoreCase);

        string expectedTempPath = Path.Combine(Path.GetTempPath(), "TesselUpdates", "v0.4.0", assetName);
        Assert.False(File.Exists(expectedTempPath), "Tampered update download must be deleted after closing file handle.");
    }

    [Fact]
    public void MockSnapshotLauncher_LoadsAllSharedFixturesAndDegradesInvalidNames()
    {
        foreach (string name in new[] { "nominal-desktop", "peak-npu-load", "missing-sensors", "apple-silicon-unified" })
        {
            bool ok = Tessel.Linux.App.App.TryCreateMockProviders(["--mock-snapshot", name], out ITelemetryProvider? tp, out IProcessTelemetryProvider? pp);
            Assert.True(ok, $"Expected mock snapshot '{name}' to load.");
            Assert.NotNull(tp);
            Assert.NotNull(pp);
            tp!.Dispose();
            pp!.Dispose();
        }

        Assert.False(Tessel.Linux.App.App.TryCreateMockProviders(["--mock-snapshot", "does-not-exist-xyz"], out _, out _));
        Assert.False(Tessel.Linux.App.App.TryCreateMockProviders(Array.Empty<string>(), out _, out _));
    }

    [AvaloniaFact]
    public void DesignTokens_LinuxFontsAndAllThemePresetsMatchAvaloniaThemeManager()
    {
        string path = ResolveSharedDesignTokensPath();
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));

        JsonElement typography = doc.RootElement.GetProperty("typography");
        string? linuxUi = typography.GetProperty("linuxUiFont").GetString();
        string? linuxMono = typography.GetProperty("linuxMonoFont").GetString();
        Assert.False(string.IsNullOrWhiteSpace(linuxUi));
        Assert.False(string.IsNullOrWhiteSpace(linuxMono));
        Assert.Contains("Inter", linuxUi!, StringComparison.Ordinal);
        Assert.Contains("monospace", linuxMono!, StringComparison.Ordinal);

        var dict = new ResourceDictionary();
        foreach (ThemePresetId theme in Enum.GetValues<ThemePresetId>())
        {
            foreach (AccentPresetId accent in Enum.GetValues<AccentPresetId>())
            {
                ResolvedThemePalette palette = ThemeCatalog.Resolve(theme, accent);
                AvaloniaThemeManager.ApplyToDictionary(dict, palette);
                Assert.Equal(Color.Parse(palette.CanvasHex), Assert.IsType<Color>(dict["CanvasColor"]));
                Assert.Equal(Color.Parse(palette.AccentHex), Assert.IsType<Color>(dict["SeverityNominalColor"]));
                Assert.IsAssignableFrom<IBrush>(dict["CanvasBrush"]);
                Assert.IsAssignableFrom<IBrush>(dict["NominalFillBrush"]);
            }
        }
    }

    private static string ResolveSharedDesignTokensPath()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, "shared", "design-tokens.json");
            if (File.Exists(candidate)) return candidate;
            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new FileNotFoundException("Could not locate shared/design-tokens.json");
    }

    private static HttpResponseMessage TextResponse(string content) =>
        new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
