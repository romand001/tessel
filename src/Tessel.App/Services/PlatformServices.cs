using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Pure Win32 <c>Shell_NotifyIconW</c> system tray and native balloon notification adapter with zero WinForms
/// or System.Drawing dependencies. Stays completely unmaterialized until <see cref="SetVisible"/> is enabled
/// or a notification is dispatched, keeping default startup tray cost at 0 ms.
/// </summary>
public sealed class WindowsTrayAndNotificationService : ITrayIconService, INotificationService
{
    private const uint WmApp = 0x8000;
    private const uint WmTrayCallback = WmApp + 100;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;
    private const uint NotifyIconVersion4 = 4;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifInfo = 0x00000010;

    private const uint NiifInfo = 0x00000001;
    private const uint NiifWarning = 0x00000002;

    private const uint MfString = 0x00000000;
    private const uint MfChecked = 0x00000008;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmRightButton = 0x0002;

    private const uint CmdShow = 1001;
    private const uint CmdCommandPalette = 1002;
    private const uint CmdSettings = 1003;
    private const uint CmdAlwaysOnTop = 1004;
    private const uint CmdRestart = 1005;
    private const uint CmdQuit = 1006;

    private HwndSource? _messageWindow;
    private IntPtr _iconHandle;
    private bool _ownsIconHandle;
    private bool _iconAdded;
    private bool _alwaysOnTop;
    private bool _disposed;
    private bool _persistentTrayVisible;

    public bool IsVisible => !_disposed && _iconAdded;

    /// <summary>
    /// Indicates whether the underlying Win32 tray window and icon handle have been materialized.
    /// </summary>
    internal bool IsMaterialized => _messageWindow is not null;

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
        if (!visible && _messageWindow is null) return;

        if (visible)
        {
            EnsureMaterializedAndAdded();
        }
        else
        {
            RemoveTrayIcon();
        }
    }

    public void UpdateAlwaysOnTopState(bool alwaysOnTop)
    {
        if (_disposed) return;
        _alwaysOnTop = alwaysOnTop;
    }

    public void Send(AppNotification notification)
    {
        if (_disposed || notification is null) return;

        bool wasAdded = _iconAdded;
        EnsureMaterializedAndAdded();
        if (_messageWindow is null || !_iconAdded) return;

        uint infoFlags = notification.Category switch
        {
            NotificationCategory.Thermal => NiifWarning,
            NotificationCategory.RemoteDisconnect => NiifWarning,
            _ => NiifInfo
        };

        NOTIFYICONDATA nid = CreateBaseNotifyIconData();
        nid.uFlags = NifInfo;
        nid.szInfoTitle = Truncate(notification.Title, 63);
        nid.szInfo = Truncate(notification.Body, 255);
        nid.dwInfoFlags = infoFlags;
        nid.uTimeoutOrVersion = 5000;
        _ = Shell_NotifyIconW(NimModify, ref nid);

        if (!_persistentTrayVisible && !wasAdded)
        {
            _ = Task.Delay(6000).ContinueWith(_ =>
            {
                if (!_disposed && !_persistentTrayVisible)
                {
                    Application.Current?.Dispatcher.BeginInvoke(RemoveTrayIcon);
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
            RemoveTrayIcon();
            if (_messageWindow is not null)
            {
                _messageWindow.RemoveHook(WndProc);
                _messageWindow.Dispose();
                _messageWindow = null;
            }
            if (_ownsIconHandle && _iconHandle != IntPtr.Zero)
            {
                DestroyIcon(_iconHandle);
            }
            _iconHandle = IntPtr.Zero;
            _ownsIconHandle = false;
        }
        catch
        {
            // Ignore Win32 tray teardown errors on shutdown
        }
    }

    private void EnsureMaterializedAndAdded()
    {
        if (_disposed) return;

        if (_messageWindow is null)
        {
            var parameters = new HwndSourceParameters("TesselTrayMessageWindow")
            {
                Width = 0,
                Height = 0,
                ParentWindow = new IntPtr(-3) // HWND_MESSAGE
            };
            _messageWindow = new HwndSource(parameters);
            _messageWindow.AddHook(WndProc);
            LoadAppIcon();
        }

        if (!_iconAdded)
        {
            NOTIFYICONDATA nid = CreateBaseNotifyIconData();
            nid.uFlags = NifMessage | NifIcon | NifTip;
            nid.uCallbackMessage = WmTrayCallback;
            nid.hIcon = _iconHandle;
            nid.szTip = "Tessel Hardware Monitor";
            if (Shell_NotifyIconW(NimAdd, ref nid))
            {
                _iconAdded = true;
                nid.uTimeoutOrVersion = NotifyIconVersion4;
                _ = Shell_NotifyIconW(NimSetVersion, ref nid);
            }
        }
    }

    private void RemoveTrayIcon()
    {
        if (!_iconAdded || _messageWindow is null) return;
        NOTIFYICONDATA nid = CreateBaseNotifyIconData();
        _ = Shell_NotifyIconW(NimDelete, ref nid);
        _iconAdded = false;
    }

    private NOTIFYICONDATA CreateBaseNotifyIconData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _messageWindow?.Handle ?? IntPtr.Zero,
        uID = 1,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)WmTrayCallback)
        {
            int eventId = unchecked((int)(lParam.ToInt64() & 0xFFFF));
            if (eventId == WmLButtonDblClk)
            {
                handled = true;
                ShowWindowRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (eventId is WmRButtonUp or WmContextMenu)
            {
                handled = true;
                ShowNativeContextMenu(hwnd);
            }
        }
        return IntPtr.Zero;
    }

    private void ShowNativeContextMenu(IntPtr ownerHwnd)
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            AppendMenuW(menu, MfString, CmdShow, "Show Tessel");
            AppendMenuW(menu, MfString, CmdCommandPalette, "Command Palette");
            AppendMenuW(menu, MfString, CmdSettings, "Settings");
            AppendMenuW(menu, MfSeparator, 0, string.Empty);
            AppendMenuW(menu, MfString | (_alwaysOnTop ? MfChecked : 0u), CmdAlwaysOnTop, "Always on Top");
            AppendMenuW(menu, MfSeparator, 0, string.Empty);
            AppendMenuW(menu, MfString, CmdRestart, "Restart Tessel");
            AppendMenuW(menu, MfString, CmdQuit, "Quit Tessel");

            GetCursorPos(out POINT pt);
            SetForegroundWindow(ownerHwnd);
            uint cmd = TrackPopupMenuEx(menu, TpmReturnCmd | TpmRightButton, pt.X, pt.Y, ownerHwnd, IntPtr.Zero);
            PostMessageW(ownerHwnd, 0x0000, IntPtr.Zero, IntPtr.Zero);

            switch (cmd)
            {
                case CmdShow: ShowWindowRequested?.Invoke(this, EventArgs.Empty); break;
                case CmdCommandPalette: CommandPaletteRequested?.Invoke(this, EventArgs.Empty); break;
                case CmdSettings: SettingsRequested?.Invoke(this, EventArgs.Empty); break;
                case CmdAlwaysOnTop: ToggleAlwaysOnTopRequested?.Invoke(this, EventArgs.Empty); break;
                case CmdRestart: RestartRequested?.Invoke(this, EventArgs.Empty); break;
                case CmdQuit: QuitRequested?.Invoke(this, EventArgs.Empty); break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void LoadAppIcon()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                IntPtr[] small = new IntPtr[1];
                uint extracted = ExtractIconExW(exePath, 0, null, small, 1);
                if (extracted > 0 && small[0] != IntPtr.Zero)
                {
                    _iconHandle = small[0];
                    _ownsIconHandle = true;
                    return;
                }
            }
        }
        catch
        {
            // Fall back to standard Win32 application icon
        }

        _iconHandle = LoadIconW(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
        _ownsIconHandle = false;
    }

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= maxLen ? value : value[..maxLen];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, IntPtr[]? phiconLarge, IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, uint uIDNewItem, string lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}

/// <summary>
/// Registers or removes Tessel from Windows user logon startup via unprivileged
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> (zero UAC elevation required),
/// cleaning up any legacy elevated <c>TesselAutoStart</c> scheduled task on toggle/migration.
/// </summary>
public sealed class WindowsStartupRegistrationService : IStartupRegistrationService
{
    public const string LegacyTaskName = "TesselAutoStart";
    public const string DefaultRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "Tessel";

    private readonly string _runKeyPath;
    private readonly string _valueName;
    private readonly bool _cleanupLegacyTask;

    public WindowsStartupRegistrationService()
        : this(DefaultRunKeyPath, DefaultValueName, cleanupLegacyTask: true)
    {
    }

    internal WindowsStartupRegistrationService(string runKeyPath, string valueName, bool cleanupLegacyTask = false)
    {
        _runKeyPath = runKeyPath;
        _valueName = valueName;
        _cleanupLegacyTask = cleanupLegacyTask;
    }

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool IsEnabled()
    {
        if (!IsSupported) return false;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: false);
            return key?.GetValue(_valueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch
        {
            return false;
        }
    }

    public bool TrySetEnabled(bool enabled, out string? errorMessage)
    {
        errorMessage = null;
        if (!IsSupported)
        {
            errorMessage = "Startup registration is only supported on Windows.";
            return false;
        }

        try
        {
            if (!enabled)
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: true);
                if (key is not null && key.GetValue(_valueName) is not null)
                {
                    key.DeleteValue(_valueName, throwOnMissingValue: false);
                }

                if (_cleanupLegacyTask)
                {
                    TryDeleteLegacyScheduledTask();
                }
                return true;
            }

            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                errorMessage = "Could not locate current Tessel executable path.";
                return false;
            }

            using RegistryKey? runKey = Registry.CurrentUser.CreateSubKey(_runKeyPath, writable: true);
            if (runKey is null)
            {
                errorMessage = "Could not open HKCU Run registry key.";
                return false;
            }

            runKey.SetValue(_valueName, $"\"{exePath}\"", RegistryValueKind.String);
            if (_cleanupLegacyTask)
            {
                TryDeleteLegacyScheduledTask();
            }
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private static void TryDeleteLegacyScheduledTask()
    {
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
            psi.ArgumentList.Add("/Delete");
            psi.ArgumentList.Add("/TN");
            psi.ArgumentList.Add(LegacyTaskName);
            psi.ArgumentList.Add("/F");

            using Process? proc = Process.Start(psi);
            proc?.WaitForExit(2000);
        }
        catch
        {
            // Best-effort legacy task cleanup; never fail unprivileged HKCU registration
        }
    }
}

/// <summary>
/// Queries and manages the local elevated <c>TesselSensorService</c> Windows Service from unprivileged
/// <c>Tessel.App</c> using read-only Win32 SCM probes (&lt; 1 ms) and one-click elevated install/start.
/// </summary>
public sealed class WindowsSensorServiceManager : ISensorServiceManager
{
    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceRunningState = 0x00000004;

    private readonly LocalSensorPipeClient _pipeClient;
    private readonly Action? _onServiceActivated;
    private readonly Action? _beforeRestart;

    public WindowsSensorServiceManager(
        Action? onServiceActivated = null,
        Action? beforeRestart = null,
        string pipeName = SensorPipeConstants.DefaultPipeName)
    {
        _pipeClient = new LocalSensorPipeClient(pipeName);
        _onServiceActivated = onServiceActivated;
        _beforeRestart = beforeRestart;
    }

    public bool IsSupported => OperatingSystem.IsWindows();
    public event EventHandler? StatusChanged;

    public SensorServiceState QueryState()
    {
        if (!IsSupported) return SensorServiceState.NotSupported;

        // Fast sub-millisecond Named Pipe availability check first
        if (_pipeClient.IsPipeAvailable())
        {
            return SensorServiceState.Running;
        }

        if (IsCurrentProcessElevated())
        {
            return SensorServiceState.ElevatedInProcess;
        }

        // Read-only Win32 SCM check distinguishes Stopped vs NotInstalled without spawning sc.exe
        IntPtr scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == IntPtr.Zero)
        {
            return SensorServiceState.NotInstalled;
        }

        try
        {
            IntPtr svc = OpenServiceW(scm, SensorPipeConstants.ServiceName, ServiceQueryStatus);
            if (svc == IntPtr.Zero)
            {
                return SensorServiceState.NotInstalled;
            }

            try
            {
                if (QueryServiceStatus(svc, out SERVICE_STATUS status) && status.dwCurrentState == ServiceRunningState)
                {
                    return SensorServiceState.Running;
                }
                return SensorServiceState.Stopped;
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    public async Task<(bool Succeeded, string Message)> InstallOrStartAsync(CancellationToken ct = default)
    {
        if (!IsSupported)
        {
            return (false, "Sensor service is only supported on Windows.");
        }

        string? serviceExe = FindSensorServiceExecutable();
        if (string.IsNullOrWhiteSpace(serviceExe))
        {
            return (false, "Tessel.SensorService.exe was not found next to Tessel.exe. Run the Tessel installer or Restart as Administrator.");
        }

        SensorServiceState current = QueryState();
        string arg = current == SensorServiceState.Stopped ? "--start" : "--install";

        try
        {
            var psi = new ProcessStartInfo(serviceExe)
            {
                Arguments = arg,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, "Failed to launch Tessel.SensorService installer.");
            }

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                return (false, $"Sensor service setup returned exit code {proc.ExitCode}.");
            }

            // Wait briefly for the Named Pipe to come online before notifying the dashboard
            for (int i = 0; i < 20 && !ct.IsCancellationRequested; i++)
            {
                if (_pipeClient.IsPipeAvailable()) break;
                await Task.Delay(100, ct).ConfigureAwait(false);
            }

            _onServiceActivated?.Invoke();
            StatusChanged?.Invoke(this, EventArgs.Empty);
            return (true, "Tessel Sensor Service is running. Hardware sensors are now streaming without UAC.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, "Elevation was cancelled.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public void RestartElevated()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                // Release single-instance mutex/pipe first so the elevated process owns the session cleanly
                _beforeRestart?.Invoke();
                var psi = new ProcessStartInfo(exePath)
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                Application.Current?.Dispatcher.BeginInvoke(() => Application.Current?.Shutdown());
            }
        }
        catch
        {
            // Ignore if user cancels UAC elevation prompt
        }
    }

    private static string? FindSensorServiceExecutable()
    {
        string baseDir = AppContext.BaseDirectory;
        string candidate = Path.Combine(baseDir, "Tessel.SensorService.exe");
        return File.Exists(candidate) ? candidate : null;
    }

    private static bool IsCurrentProcessElevated()
    {
        try
        {
            using WindowsIdentity id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManagerW(string? lpMachineName, string? lpDatabaseName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenServiceW(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr hService, out SERVICE_STATUS lpServiceStatus);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr hSCObject);
}

/// <summary>
/// Production Windows lifecycle service for clean relaunch, shutdown, Explorer reveal, browser links, and clipboard.
/// </summary>
public sealed class WindowsAppLifecycleService : IAppLifecycleService
{
    private readonly Action? _beforeRestart;

    public WindowsAppLifecycleService(Action? beforeRestart = null)
    {
        _beforeRestart = beforeRestart;
    }

    public void RestartApplication()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                // Release single-instance lock before spawning replacement process so it doesn't wake this exiting app
                _beforeRestart?.Invoke();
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
