using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using Tessel.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Tessel.App.Services;

/// <summary>
/// Windows System Tray icon and native OS balloon/toast notification adapter backed by <c>NotifyIcon</c>.
/// Works identically in installed Setup.exe and unpackaged Portable.zip builds without MSIX AUMID crashes.
/// </summary>
public sealed class WindowsTrayAndNotificationService : ITrayIconService, INotificationService
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ToolStripMenuItem _alwaysOnTopItem;
    private bool _disposed;
    private bool _persistentTrayVisible;

    public WindowsTrayAndNotificationService()
    {
        _notifyIcon = new WinForms.NotifyIcon
        {
            Text = "Tessel Hardware Monitor",
            Icon = LoadAppIcon(),
            Visible = false
        };

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Show Tessel", null, (_, _) => ShowWindowRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Command Palette", null, (_, _) => CommandPaletteRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Settings", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new WinForms.ToolStripSeparator());

        _alwaysOnTopItem = new WinForms.ToolStripMenuItem("Always on Top") { CheckOnClick = false };
        _alwaysOnTopItem.Click += (_, _) => ToggleAlwaysOnTopRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(_alwaysOnTopItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Restart Tessel", null, (_, _) => RestartRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Quit Tessel", null, (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty));

        _notifyIcon.ContextMenuStrip = menu;
        _notifyIcon.DoubleClick += (_, _) => ShowWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    public bool IsVisible => !_disposed && _notifyIcon.Visible;

    public event EventHandler? ShowWindowRequested;
    public event EventHandler? CommandPaletteRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ToggleAlwaysOnTopRequested;
    public event EventHandler? RestartRequested;
    public event EventHandler? QuitRequested;

    public void SetVisible(bool visible)
    {
        if (_disposed) return;
        _persistentTrayVisible = visible;
        _notifyIcon.Visible = visible;
    }

    public void UpdateAlwaysOnTopState(bool alwaysOnTop)
    {
        if (_disposed) return;
        _alwaysOnTopItem.Checked = alwaysOnTop;
    }

    public void Send(AppNotification notification)
    {
        if (_disposed || notification is null) return;

        // Ensure tray icon is briefly visible so Windows delivers the native notification banner cleanly
        bool wasVisible = _notifyIcon.Visible;
        if (!wasVisible)
        {
            _notifyIcon.Visible = true;
        }

        WinForms.ToolTipIcon icon = notification.Category switch
        {
            NotificationCategory.Thermal => WinForms.ToolTipIcon.Warning,
            NotificationCategory.RemoteDisconnect => WinForms.ToolTipIcon.Warning,
            _ => WinForms.ToolTipIcon.Info
        };

        _notifyIcon.ShowBalloonTip(5000, notification.Title, notification.Body, icon);

        if (!_persistentTrayVisible && !wasVisible)
        {
            _ = Task.Delay(6000).ContinueWith(_ =>
            {
                if (!_disposed && !_persistentTrayVisible)
                {
                    try { _notifyIcon.Visible = false; } catch { }
                }
            }, TaskScheduler.Default);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch
        {
            // Ignore tray disposal exceptions on shutdown
        }
    }

    private static Drawing.Icon LoadAppIcon()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                Drawing.Icon? extracted = Drawing.Icon.ExtractAssociatedIcon(exePath);
                if (extracted is not null)
                {
                    return extracted;
                }
            }
        }
        catch
        {
            // Fall back to standard application icon
        }

        return Drawing.SystemIcons.Application;
    }
}

/// <summary>
/// Registers or removes an elevated Windows Task Scheduler logon task (<c>TesselAutoStart</c>)
/// via <c>schtasks.exe</c> using <see cref="ProcessStartInfo.ArgumentList"/> without shell interpolation.
/// </summary>
public sealed class WindowsStartupRegistrationService : IStartupRegistrationService
{
    public const string TaskName = "TesselAutoStart";

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool IsEnabled()
    {
        if (!IsSupported) return false;
        return RunSchtasks(["/Query", "/TN", TaskName], out _);
    }

    public bool TrySetEnabled(bool enabled, out string? errorMessage)
    {
        errorMessage = null;
        if (!IsSupported)
        {
            errorMessage = "Startup registration is only supported on Windows.";
            return false;
        }

        if (!enabled)
        {
            bool deleted = RunSchtasks(["/Delete", "/TN", TaskName, "/F"], out string stderr);
            if (!deleted && IsEnabled())
            {
                errorMessage = string.IsNullOrWhiteSpace(stderr) ? "Failed to remove startup task." : stderr.Trim();
                return false;
            }
            return true;
        }

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            errorMessage = "Could not locate current Tessel executable path.";
            return false;
        }

        bool created = RunSchtasks(
            ["/Create", "/TN", TaskName, "/TR", $"\"{exePath}\"", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F"],
            out string createErr);
        if (!created)
        {
            errorMessage = string.IsNullOrWhiteSpace(createErr)
                ? "Could not register startup task (Administrator permission may be required)."
                : createErr.Trim();
            return false;
        }

        return true;
    }

    private static bool RunSchtasks(string[] args, out string stderr)
    {
        stderr = string.Empty;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using Process? proc = Process.Start(psi);
            if (proc is null) return false;
            stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            stderr = ex.Message;
            return false;
        }
    }
}

/// <summary>
/// Queries GitHub Releases for <c>romand001/tessel</c>, downloads the Windows Setup installer and
/// <c>SHA256SUMS.txt</c> over HTTPS, verifies the SHA-256 digest strictly, and launches the installer.
/// </summary>
public sealed class GitHubReleaseUpdateService : IAppUpdateService
{
    private readonly HttpClient _http;
    private readonly Func<string, bool> _launchInstaller;
    private readonly string _repository;
    private readonly string _platformKey;

    public GitHubReleaseUpdateService(
        HttpClient? httpClient = null,
        Func<string, bool>? launchInstaller = null,
        string repository = ReleaseUpdateEvaluator.DefaultRepository,
        string platformKey = "windows-x64")
    {
        _http = httpClient ?? CreateDefaultHttpClient();
        _launchInstaller = launchInstaller ?? LaunchVerifiedFile;
        _repository = repository;
        _platformKey = platformKey;
    }

    public async Task<ReleaseUpdateInfo> CheckForUpdatesAsync(
        string currentVersion,
        bool includePrereleases,
        CancellationToken ct = default)
    {
        string url = includePrereleases
            ? $"https://api.github.com/repos/{_repository}/releases?per_page=15"
            : $"https://api.github.com/repos/{_repository}/releases/latest";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        req.Headers.TryAddWithoutValidation("User-Agent", $"Tessel/{currentVersion}");

        using HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        return ReleaseUpdateEvaluator.ParseGitHubReleaseJson(json, currentVersion, _platformKey, includePrereleases);
    }

    public async Task<UpdateInstallResult> DownloadVerifyAndLaunchAsync(
        ReleaseUpdateInfo updateInfo,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updateInfo);

        if (string.IsNullOrWhiteSpace(updateInfo.AssetDownloadUrl) ||
            !ReleaseUpdateEvaluator.IsSafeHttpsUrl(updateInfo.AssetDownloadUrl))
        {
            return new UpdateInstallResult(false, "Release does not contain a valid HTTPS installer asset URL.");
        }

        if (string.IsNullOrWhiteSpace(updateInfo.ChecksumsDownloadUrl) ||
            !ReleaseUpdateEvaluator.IsSafeHttpsUrl(updateInfo.ChecksumsDownloadUrl))
        {
            return new UpdateInstallResult(false, "Release is missing SHA256SUMS.txt; refusing unverified download.");
        }

        string safeFileName = ReleaseUpdateEvaluator.SanitizeAssetFileName(updateInfo.AssetName);
        string downloadDir = Path.Combine(Path.GetTempPath(), "TesselUpdates", $"v{updateInfo.LatestVersion}");
        Directory.CreateDirectory(downloadDir);
        string targetPath = Path.Combine(downloadDir, safeFileName);

        try
        {
            // Step 1: Fetch SHA256SUMS.txt manifest
            progress?.Report(new UpdateDownloadProgress("Fetching SHA256SUMS.txt…", 0.05, 0, null));
            string checksumsText;
            using (var csReq = new HttpRequestMessage(HttpMethod.Get, updateInfo.ChecksumsDownloadUrl))
            {
                csReq.Headers.TryAddWithoutValidation("User-Agent", $"Tessel/{updateInfo.CurrentVersion}");
                using HttpResponseMessage csResp = await _http.SendAsync(csReq, ct).ConfigureAwait(false);
                csResp.EnsureSuccessStatusCode();
                checksumsText = await csResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }

            if (!ReleaseUpdateEvaluator.TryFindExpectedSha256(checksumsText, safeFileName, out _))
            {
                return new UpdateInstallResult(false, $"SHA256SUMS.txt does not contain an entry for {safeFileName}.");
            }

            // Step 2: Stream installer download to temp path while computing SHA-256
            progress?.Report(new UpdateDownloadProgress($"Downloading {safeFileName}…", 0.10, 0, null));
            using (var dlReq = new HttpRequestMessage(HttpMethod.Get, updateInfo.AssetDownloadUrl))
            {
                dlReq.Headers.TryAddWithoutValidation("User-Agent", $"Tessel/{updateInfo.CurrentVersion}");
                using HttpResponseMessage dlResp = await _http.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                dlResp.EnsureSuccessStatusCode();
                long? totalBytes = dlResp.Content.Headers.ContentLength;

                await using Stream netStream = await dlResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fileStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                byte[] buffer = new byte[81920];
                long received = 0;
                int read;
                while ((read = await netStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    hasher.AppendData(buffer, 0, read);
                    received += read;

                    double frac = totalBytes is > 0 ? 0.10 + (0.80 * ((double)received / totalBytes.Value)) : 0.50;
                    progress?.Report(new UpdateDownloadProgress($"Downloading {safeFileName}…", Math.Clamp(frac, 0.10, 0.90), received, totalBytes));
                }

                await fileStream.FlushAsync(ct).ConfigureAwait(false);

                // Step 3: Verify SHA-256 strictly before launching
                progress?.Report(new UpdateDownloadProgress("Verifying SHA-256 checksum…", 0.95, received, totalBytes));
                string actualHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
                if (!ReleaseUpdateEvaluator.VerifySha256Match(checksumsText, safeFileName, actualHash))
                {
                    TryDeleteFile(targetPath);
                    return new UpdateInstallResult(false, "SHA-256 verification failed! The downloaded installer was deleted.");
                }
            }

            // Step 4: Launch verified installer
            progress?.Report(new UpdateDownloadProgress("Launching verified installer…", 1.0, 0, null));
            bool launched = _launchInstaller(targetPath);
            return launched
                ? new UpdateInstallResult(true, $"Verified SHA-256 and launched {safeFileName}.", targetPath)
                : new UpdateInstallResult(false, $"Verified {safeFileName}, but failed to launch installer.", targetPath);
        }
        catch (Exception ex)
        {
            TryDeleteFile(targetPath);
            return new UpdateInstallResult(false, $"Update download failed: {ex.Message}");
        }
    }

    private static HttpClient CreateDefaultHttpClient() => new() { Timeout = TimeSpan.FromMinutes(5) };

    private static bool LaunchVerifiedFile(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}

/// <summary>
/// Production Windows lifecycle service for clean relaunch, shutdown, Explorer reveal, browser links, and clipboard.
/// </summary>
public sealed class WindowsAppLifecycleService : IAppLifecycleService
{
    public void RestartApplication()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                string[] rawArgs = Environment.GetCommandLineArgs();
                var psi = new ProcessStartInfo(exePath) { UseShellExecute = true };
                if (rawArgs.Length > 1)
                {
                    psi.Arguments = string.Join(' ', rawArgs.Skip(1).Select(QuoteArg));
                }

                Process.Start(psi);
            }
        }
        catch
        {
            // Ignore launch failures on restricted hosts
        }

        QuitApplication();
    }

    public void QuitApplication()
    {
        Application.Current?.Dispatcher.BeginInvoke(() => Application.Current?.Shutdown());
    }

    public void OpenFolderInFileManager(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            if (File.Exists(path))
            {
                psi.ArgumentList.Add($"/select,{path}");
            }
            else
            {
                string? dir = Path.GetDirectoryName(path);
                psi.ArgumentList.Add(Directory.Exists(path) ? path : (dir ?? path));
            }

            Process.Start(psi);
        }
        catch
        {
            // Ignore explorer launch errors
        }
    }

    public void OpenUrlInBrowser(string url)
    {
        if (!ReleaseUpdateEvaluator.IsSafeHttpsUrl(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore browser launch errors
        }
    }

    public void CopyTextToClipboard(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            if (Application.Current?.Dispatcher is not null)
            {
                Application.Current.Dispatcher.Invoke(() => Clipboard.SetText(text));
            }
            else
            {
                Clipboard.SetText(text);
            }
        }
        catch
        {
            // Ignore clipboard lock contention
        }
    }

    private static string QuoteArg(string arg) =>
        arg.Contains(' ') ? $"\"{arg.Replace("\"", "\\\"")}\"" : arg;
}

public sealed class NullNotificationService : INotificationService
{
    public void Send(AppNotification notification) { }
}

public sealed class NullStartupRegistrationService : IStartupRegistrationService
{
    public bool IsSupported => false;
    public bool IsEnabled() => false;
    public bool TrySetEnabled(bool enabled, out string? errorMessage) { errorMessage = null; return true; }
}

public sealed class NullTrayIconService : ITrayIconService
{
    public bool IsVisible { get; private set; }
    public event EventHandler? ShowWindowRequested { add { } remove { } }
    public event EventHandler? CommandPaletteRequested { add { } remove { } }
    public event EventHandler? SettingsRequested { add { } remove { } }
    public event EventHandler? ToggleAlwaysOnTopRequested { add { } remove { } }
    public event EventHandler? RestartRequested { add { } remove { } }
    public event EventHandler? QuitRequested { add { } remove { } }
    public void SetVisible(bool visible) => IsVisible = visible;
    public void UpdateAlwaysOnTopState(bool alwaysOnTop) { }
    public void Dispose() { }
}

public sealed class NullAppUpdateService : IAppUpdateService
{
    public Task<ReleaseUpdateInfo> CheckForUpdatesAsync(string currentVersion, bool includePrereleases, CancellationToken ct = default) =>
        Task.FromResult(new ReleaseUpdateInfo(currentVersion, currentVersion, $"v{currentVersion}", false, false, string.Empty, "https://github.com/romand001/tessel/releases", null, null, null));

    public Task<UpdateInstallResult> DownloadVerifyAndLaunchAsync(ReleaseUpdateInfo updateInfo, IProgress<UpdateDownloadProgress>? progress = null, CancellationToken ct = default) =>
        Task.FromResult(new UpdateInstallResult(false, "Update service is unavailable in offline mode."));
}

public sealed class NullAppLifecycleService : IAppLifecycleService
{
    public void RestartApplication() { }
    public void QuitApplication() { }
    public void OpenFolderInFileManager(string path) { }
    public void OpenUrlInBrowser(string url) { }
    public void CopyTextToClipboard(string text) { }
}
