using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using Tessel.Core;

namespace Tessel.Linux.App.Services;

/// <summary>
/// OS-native Linux desktop notification service backed by FreeDesktop <c>notify-send</c>
/// using <see cref="ProcessStartInfo.ArgumentList"/> without shell interpolation.
/// </summary>
public sealed class LinuxNotificationService : INotificationService
{
    public void Send(AppNotification notification)
    {
        if (!OperatingSystem.IsLinux() || notification is null) return;

        string urgency = notification.Category switch
        {
            NotificationCategory.Thermal => "critical",
            NotificationCategory.RemoteDisconnect => "normal",
            _ => "low"
        };

        try
        {
            var psi = new ProcessStartInfo("notify-send")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("--app-name=Tessel");
            psi.ArgumentList.Add($"--urgency={urgency}");
            psi.ArgumentList.Add("--icon=tessel");
            psi.ArgumentList.Add(notification.Title);
            psi.ArgumentList.Add(notification.Body);

            Process.Start(psi);
        }
        catch
        {
            // Degrade cleanly if notify-send or a desktop notification daemon is unavailable
        }
    }
}

/// <summary>
/// Manages FreeDesktop XDG login autostart (<c>$XDG_CONFIG_HOME/autostart/tessel.desktop</c>).
/// Prefers <c>$APPIMAGE</c> over ephemeral FUSE mount paths when running as an AppImage.
/// </summary>
public sealed class LinuxStartupRegistrationService : IStartupRegistrationService
{
    private readonly string _autostartFilePath;
    private readonly Func<string?> _executablePathProvider;

    public LinuxStartupRegistrationService()
        : this(GetDefaultAutostartFilePath(), ResolveLaunchExecutablePath)
    {
    }

    public LinuxStartupRegistrationService(
        string autostartFilePath,
        Func<string?>? executablePathProvider = null)
    {
        _autostartFilePath = Path.GetFullPath(autostartFilePath);
        _executablePathProvider = executablePathProvider ?? ResolveLaunchExecutablePath;
    }

    public string AutostartFilePath => _autostartFilePath;

    public bool IsSupported => OperatingSystem.IsLinux();

    public bool IsEnabled()
    {
        try
        {
            return File.Exists(_autostartFilePath);
        }
        catch
        {
            return false;
        }
    }

    public bool TrySetEnabled(bool enabled, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            if (!enabled)
            {
                if (File.Exists(_autostartFilePath))
                {
                    File.Delete(_autostartFilePath);
                }

                return true;
            }

            string? execPath = _executablePathProvider();
            if (string.IsNullOrWhiteSpace(execPath))
            {
                errorMessage = "Could not locate current Tessel executable path.";
                return false;
            }

            string? dir = Path.GetDirectoryName(_autostartFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string escapedExec = execPath.Contains(' ') ? $"\"{execPath}\"" : execPath;
            string content = $"""
                [Desktop Entry]
                Type=Application
                Version=1.0
                Name=Tessel
                Comment=Pure native multi-machine hardware & process monitor
                Exec={escapedExec}
                Icon=tessel
                Terminal=false
                Categories=System;Monitor;
                X-GNOME-Autostart-enabled=true
                """;

            File.WriteAllText(_autostartFilePath, content + Environment.NewLine);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static string GetDefaultAutostartFilePath()
    {
        string? xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string configRoot = !string.IsNullOrWhiteSpace(xdgConfig)
            ? xdgConfig.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(configRoot, "autostart", "tessel.desktop");
    }

    public static string? ResolveLaunchExecutablePath()
    {
        string? appImage = Environment.GetEnvironmentVariable("APPIMAGE");
        if (!string.IsNullOrWhiteSpace(appImage) && File.Exists(appImage))
        {
            return appImage;
        }

        string? procPath = Environment.ProcessPath;
        return !string.IsNullOrWhiteSpace(procPath) && File.Exists(procPath) ? procPath : null;
    }
}

/// <summary>
/// Linux StatusNotifierItem / AppIndicator system tray icon backed by Avalonia <see cref="TrayIcon"/>.
/// Defers native tray and menu creation until <see cref="SetVisible"/> is enabled so default launches pay zero DBus/tray cost.
/// </summary>
public sealed class LinuxTrayIconService : ITrayIconService
{
    private static WindowIcon? s_cachedWindowIcon;

    private TrayIcon? _trayIcon;
    private NativeMenuItem? _alwaysOnTopItem;
    private bool _alwaysOnTop;
    private bool _isVisible;
    private bool _disposed;

    public bool IsVisible => !_disposed && _isVisible;

    /// <summary>
    /// Indicates whether the native Avalonia <see cref="TrayIcon"/> has been materialized.
    /// </summary>
    internal bool IsMaterialized => _trayIcon is not null;

    public event EventHandler? ShowWindowRequested;
    public event EventHandler? CommandPaletteRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ToggleAlwaysOnTopRequested;
    public event EventHandler? RestartRequested;
    public event EventHandler? QuitRequested;

    public void SetVisible(bool visible)
    {
        if (_disposed) return;
        _isVisible = visible;

        if (!visible && _trayIcon is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            if (visible)
            {
                EnsureTrayCreated();
            }

            if (_trayIcon is not null)
            {
                _trayIcon.IsVisible = _isVisible;
            }
        });
    }

    public void UpdateAlwaysOnTopState(bool alwaysOnTop)
    {
        if (_disposed) return;
        _alwaysOnTop = alwaysOnTop;
        if (_alwaysOnTopItem is null) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && _alwaysOnTopItem is not null)
            {
                _alwaysOnTopItem.IsChecked = _alwaysOnTop;
            }
        });
    }

    private void EnsureTrayCreated()
    {
        if (_trayIcon is not null || _disposed) return;

        try
        {
            var menu = new NativeMenu();

            var showItem = new NativeMenuItem("Show Tessel");
            showItem.Click += (_, _) => ShowWindowRequested?.Invoke(this, EventArgs.Empty);
            menu.Items.Add(showItem);

            var paletteItem = new NativeMenuItem("Command Palette");
            paletteItem.Click += (_, _) => CommandPaletteRequested?.Invoke(this, EventArgs.Empty);
            menu.Items.Add(paletteItem);

            var settingsItem = new NativeMenuItem("Settings");
            settingsItem.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
            menu.Items.Add(settingsItem);

            menu.Items.Add(new NativeMenuItemSeparator());

            _alwaysOnTopItem = new NativeMenuItem("Always on Top")
            {
                ToggleType = NativeMenuItemToggleType.CheckBox,
                IsChecked = _alwaysOnTop
            };
            _alwaysOnTopItem.Click += (_, _) => ToggleAlwaysOnTopRequested?.Invoke(this, EventArgs.Empty);
            menu.Items.Add(_alwaysOnTopItem);

            menu.Items.Add(new NativeMenuItemSeparator());

            var restartItem = new NativeMenuItem("Restart Tessel");
            restartItem.Click += (_, _) => RestartRequested?.Invoke(this, EventArgs.Empty);
            menu.Items.Add(restartItem);

            var quitItem = new NativeMenuItem("Quit Tessel");
            quitItem.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);
            menu.Items.Add(quitItem);

            _trayIcon = new TrayIcon
            {
                ToolTipText = "Tessel Hardware Monitor",
                Menu = menu,
                Icon = LoadWindowIcon(),
                IsVisible = _isVisible
            };
            _trayIcon.Clicked += (_, _) => ShowWindowRequested?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // Headless or restricted desktop without StatusNotifierItem support
            _trayIcon = null;
            _alwaysOnTopItem = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_trayIcon is not null)
            {
                _trayIcon.IsVisible = false;
                _trayIcon.Dispose();
            }
        }
        catch
        {
            // Ignore tray cleanup failures
        }
    }

    internal static WindowIcon? LoadWindowIcon()
    {
        if (s_cachedWindowIcon is not null)
        {
            return s_cachedWindowIcon;
        }

        try
        {
            using Stream stream = AssetLoader.Open(new Uri("avares://Tessel/Assets/Tessel.png"));
            s_cachedWindowIcon = new WindowIcon(stream);
            return s_cachedWindowIcon;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Production Linux application lifecycle service supporting clean AppImage/binary relaunch,
/// shutdown, <c>xdg-open</c> file manager/browser reveal, and Avalonia TopLevel clipboard access.
/// </summary>
public sealed class LinuxAppLifecycleService : IAppLifecycleService
{
    public void RestartApplication()
    {
        try
        {
            string? exePath = LinuxStartupRegistrationService.ResolveLaunchExecutablePath();
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                string[] rawArgs = Environment.GetCommandLineArgs();
                var psi = new ProcessStartInfo(exePath) { UseShellExecute = false };
                for (int i = 1; i < rawArgs.Length; i++)
                {
                    psi.ArgumentList.Add(rawArgs[i]);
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
        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.Shutdown();
            }
        });
    }

    public void OpenFolderInFileManager(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        string target = Directory.Exists(path)
            ? path
            : (Path.GetDirectoryName(path) ?? path);

        try
        {
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            psi.ArgumentList.Add(target);
            Process.Start(psi);
        }
        catch
        {
            // Ignore missing xdg-open on minimal servers
        }
    }

    public void OpenUrlInBrowser(string url)
    {
        if (!ReleaseUpdateEvaluator.IsSafeHttpsUrl(url)) return;
        try
        {
            var psi = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            psi.ArgumentList.Add(url);
            Process.Start(psi);
        }
        catch
        {
            // Ignore missing xdg-open
        }
    }

    public void CopyTextToClipboard(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
                desktop.MainWindow?.Clipboard is { } clipboard)
            {
                _ = clipboard.SetTextAsync(text);
            }
        });
    }
}
