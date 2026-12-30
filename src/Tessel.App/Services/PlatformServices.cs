using System.Diagnostics;
using System.IO;
using System.Windows;
using Tessel.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Tessel.App.Services;

/// <summary>
/// Windows System Tray icon and native OS balloon/toast notification adapter backed by <c>NotifyIcon</c>.
/// Defers WinForms/GDI+ tray creation and exe icon extraction until <see cref="SetVisible"/> is enabled
/// or a notification is actually dispatched, eliminating WinForms overhead on default launches.
/// </summary>
public sealed class WindowsTrayAndNotificationService : ITrayIconService, INotificationService
{
    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ToolStripMenuItem? _alwaysOnTopItem;
    private bool _alwaysOnTop;
    private bool _disposed;
    private bool _persistentTrayVisible;

    public bool IsVisible => !_disposed && _notifyIcon is { Visible: true };

    /// <summary>
    /// Indicates whether the underlying WinForms <see cref="WinForms.NotifyIcon"/> has been materialized.
    /// </summary>
    internal bool IsMaterialized => _notifyIcon is not null;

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
        if (!visible && _notifyIcon is null) return;

        EnsureNotifyIconCreated();
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = visible;
        }
    }

    public void UpdateAlwaysOnTopState(bool alwaysOnTop)
    {
        if (_disposed) return;
        _alwaysOnTop = alwaysOnTop;
        if (_alwaysOnTopItem is not null)
        {
            _alwaysOnTopItem.Checked = alwaysOnTop;
        }
    }

    public void Send(AppNotification notification)
    {
        if (_disposed || notification is null) return;

        EnsureNotifyIconCreated();
        if (_notifyIcon is null) return;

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
                if (!_disposed && !_persistentTrayVisible && _notifyIcon is not null)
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
            if (_notifyIcon is not null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
        }
        catch
        {
            // Ignore tray disposal exceptions on shutdown
        }
    }

    private void EnsureNotifyIconCreated()
    {
        if (_notifyIcon is not null || _disposed) return;

        var notifyIcon = new WinForms.NotifyIcon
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

        _alwaysOnTopItem = new WinForms.ToolStripMenuItem("Always on Top")
        {
            CheckOnClick = false,
            Checked = _alwaysOnTop
        };
        _alwaysOnTopItem.Click += (_, _) => ToggleAlwaysOnTopRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(_alwaysOnTopItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Restart Tessel", null, (_, _) => RestartRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("Quit Tessel", null, (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty));

        notifyIcon.ContextMenuStrip = menu;
        notifyIcon.DoubleClick += (_, _) => ShowWindowRequested?.Invoke(this, EventArgs.Empty);
        _notifyIcon = notifyIcon;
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
