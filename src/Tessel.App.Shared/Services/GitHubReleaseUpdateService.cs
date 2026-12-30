using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Queries GitHub Releases for <c>romand001/tessel</c>, downloads the platform installer/AppImage and
/// <c>SHA256SUMS.txt</c> over HTTPS, verifies the SHA-256 digest strictly, and launches the verified asset.
/// </summary>
public sealed class GitHubReleaseUpdateService : IAppUpdateService
{
    private readonly Lazy<HttpClient> _http;
    private readonly Func<string, bool> _launchInstaller;
    private readonly string _repository;
    private readonly string _platformKey;

    public GitHubReleaseUpdateService(
        HttpClient? httpClient = null,
        Func<string, bool>? launchInstaller = null,
        string repository = ReleaseUpdateEvaluator.DefaultRepository,
        string? platformKey = null)
    {
        // Defer HttpClient/SocketsHttpHandler creation off startup until an update check actually runs
        _http = httpClient is not null
            ? new Lazy<HttpClient>(() => httpClient)
            : new Lazy<HttpClient>(CreateDefaultHttpClient);
        _launchInstaller = launchInstaller ?? LaunchVerifiedFile;
        _repository = repository;
        _platformKey = string.IsNullOrWhiteSpace(platformKey) ? ResolveDefaultPlatformKey() : platformKey;
    }

    /// <summary>
    /// Resolves the GitHub Release platform key for the current OS and architecture.
    /// </summary>
    public static string ResolveDefaultPlatformKey()
    {
        if (OperatingSystem.IsLinux())
        {
            return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        }

        if (OperatingSystem.IsMacOS())
        {
            return "macos-arm64";
        }

        return "windows-x64";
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

        using HttpResponseMessage resp = await _http.Value.SendAsync(req, ct).ConfigureAwait(false);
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
                using HttpResponseMessage csResp = await _http.Value.SendAsync(csReq, ct).ConfigureAwait(false);
                csResp.EnsureSuccessStatusCode();
                checksumsText = await csResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }

            if (!ReleaseUpdateEvaluator.TryFindExpectedSha256(checksumsText, safeFileName, out _))
            {
                return new UpdateInstallResult(false, $"SHA256SUMS.txt does not contain an entry for {safeFileName}.");
            }

            // Step 2: Stream asset download to temp path while computing SHA-256
            progress?.Report(new UpdateDownloadProgress($"Downloading {safeFileName}…", 0.10, 0, null));
            string actualHash;
            long received = 0;
            long? totalBytes = null;

            using (var dlReq = new HttpRequestMessage(HttpMethod.Get, updateInfo.AssetDownloadUrl))
            {
                dlReq.Headers.TryAddWithoutValidation("User-Agent", $"Tessel/{updateInfo.CurrentVersion}");
                using HttpResponseMessage dlResp = await _http.Value.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                dlResp.EnsureSuccessStatusCode();
                totalBytes = dlResp.Content.Headers.ContentLength;

                await using Stream netStream = await dlResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                await using (var fileStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    byte[] buffer = new byte[81920];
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
                }

                actualHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            }

            // Step 3: Verify SHA-256 strictly after closing file handle so deletion succeeds on Windows and Linux
            progress?.Report(new UpdateDownloadProgress("Verifying SHA-256 checksum…", 0.95, received, totalBytes));
            if (!ReleaseUpdateEvaluator.VerifySha256Match(checksumsText, safeFileName, actualHash))
            {
                TryDeleteFile(targetPath);
                return new UpdateInstallResult(false, "SHA-256 verification failed! The downloaded installer was deleted.");
            }

            // Step 4: Set executable bit on Linux AppImages and launch verified asset
            if (OperatingSystem.IsLinux() && targetPath.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase))
            {
                File.SetUnixFileMode(
                    targetPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }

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
            // On Linux, execute verified AppImages directly (UseShellExecute=true invokes xdg-open instead of running)
            if (OperatingSystem.IsLinux() && path.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = false });
                return true;
            }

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
