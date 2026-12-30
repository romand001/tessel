using Tessel.Core;

namespace Tessel.App.Services;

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

public sealed class NullSensorServiceManager : ISensorServiceManager
{
    public bool IsSupported => false;
    public SensorServiceState QueryState() => SensorServiceState.NotSupported;
    public Task<(bool Succeeded, string Message)> InstallOrStartAsync(CancellationToken ct = default) =>
        Task.FromResult((false, "Local Windows sensor service is not supported on this platform."));
    public void RestartElevated() { }
    public event EventHandler? StatusChanged { add { } remove { } }
}
