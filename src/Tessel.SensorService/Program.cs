using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Tessel.App.Services;
using Tessel.Core;

namespace Tessel.SensorService;

/// <summary>
/// Lightweight persistent zero-idle Windows Service (<c>TesselSensorService</c>) hosting
/// PawnIO / <see cref="LibreHardwareMonitorProvider"/> over the strictly local read-only Named Pipe
/// <c>\\.\pipe\TesselLocalSensors</c>, eliminating UAC prompts on GUI launch while keeping idle CPU at ~0%.
/// </summary>
internal static class Program
{
    private const uint ServiceWin32OwnProcess = 0x00000010;
    private const uint ServiceStopped = 0x00000001;
    private const uint ServiceStartPending = 0x00000002;
    private const uint ServiceStopPending = 0x00000003;
    private const uint ServiceRunning = 0x00000004;
    private const uint ServiceAcceptStop = 0x00000001;
    private const uint ServiceAcceptShutdown = 0x00000004;
    private const uint ServiceControlStop = 0x00000001;
    private const uint ServiceControlInterrogate = 0x00000004;
    private const uint ServiceControlShutdown = 0x00000005;
    private const uint NoError = 0;

    private static readonly string ServiceVersion = ResolveServiceVersion();
    private static string _pipeName = SensorPipeConstants.DefaultPipeName;

    // Keep native callback delegates rooted for the lifetime of the SCM session
    private static ServiceMainCallback? _serviceMainDelegate;
    private static ServiceControlHandlerEx? _serviceHandlerDelegate;
    private static IntPtr _serviceStatusHandle;
    private static SERVICE_STATUS _serviceStatus;
    private static ManualResetEventSlim? _stopSignal;

    public static int Main(string[] args)
    {
        bool consoleMode = false;
        string? command = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--console":
                    consoleMode = true;
                    break;
                case "--pipe" when i + 1 < args.Length:
                    _pipeName = args[++i];
                    break;
                case "--install":
                case "--uninstall":
                case "--start":
                case "--stop":
                    command = args[i];
                    break;
                case "-h":
                case "--help":
                    Console.WriteLine($"Tessel.SensorService {ServiceVersion} ({SensorPipeConstants.ServiceName})");
                    Console.WriteLine("USAGE: Tessel.SensorService [--console] [--pipe <name>] [--install | --uninstall | --start | --stop]");
                    return 0;
                default:
                    Console.Error.WriteLine($"error: unknown argument '{args[i]}'");
                    return 2;
            }
        }

        if (command is not null)
        {
            return ExecuteServiceControlCommand(command);
        }

        if (consoleMode)
        {
            RunConsoleMode(_pipeName);
            return 0;
        }

        return RunAsWindowsService();
    }

    private static void RunConsoleMode(string pipeName)
    {
        using var stopCts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stopCts.Cancel();
        };

        using var lhm = new LibreHardwareMonitorProvider(eagerInitialize: false);
        lhm.StartBackgroundInitialize();

        using var serverScope = new SyncPipeServerHost(lhm, pipeName, ServiceVersion);
        serverScope.Start();

        Console.WriteLine($"Tessel.SensorService {ServiceVersion} listening on \\\\.\\pipe\\{pipeName} (Ctrl+C to stop)");
        stopCts.Token.WaitHandle.WaitOne();
    }

    private static int RunAsWindowsService()
    {
        _stopSignal = new ManualResetEventSlim(false);
        _serviceMainDelegate = ServiceMain;
        _serviceHandlerDelegate = ServiceControlHandler;

        IntPtr namePtr = Marshal.StringToHGlobalUni(SensorPipeConstants.ServiceName);
        try
        {
            SERVICE_TABLE_ENTRY[] table =
            [
                new SERVICE_TABLE_ENTRY
                {
                    lpServiceName = namePtr,
                    lpServiceProc = Marshal.GetFunctionPointerForDelegate(_serviceMainDelegate)
                },
                new SERVICE_TABLE_ENTRY
                {
                    lpServiceName = IntPtr.Zero,
                    lpServiceProc = IntPtr.Zero
                }
            ];

            if (!StartServiceCtrlDispatcherW(table))
            {
                int err = Marshal.GetLastWin32Error();
                Console.Error.WriteLine($"StartServiceCtrlDispatcherW failed (Win32 error {err}). Pass --console to run interactively.");
                return 1;
            }

            return 0;
        }
        finally
        {
            Marshal.FreeHGlobal(namePtr);
            _stopSignal?.Dispose();
            _stopSignal = null;
        }
    }

    private static void ServiceMain(uint argc, IntPtr argv)
    {
        _serviceStatusHandle = RegisterServiceCtrlHandlerExW(
            SensorPipeConstants.ServiceName,
            _serviceHandlerDelegate!,
            IntPtr.Zero);

        if (_serviceStatusHandle == IntPtr.Zero)
        {
            return;
        }

        ReportServiceState(ServiceStartPending, waitHintMs: 3000);

        using var lhm = new LibreHardwareMonitorProvider(eagerInitialize: false);
        lhm.StartBackgroundInitialize();

        using var host = new SyncPipeServerHost(lhm, _pipeName, ServiceVersion);
        try
        {
            host.Start();
            ReportServiceState(ServiceRunning);
            _stopSignal?.Wait();
        }
        finally
        {
            ReportServiceState(ServiceStopPending, waitHintMs: 2000);
            host.Dispose();
            lhm.Dispose();
            ReportServiceState(ServiceStopped);
        }
    }

    private static uint ServiceControlHandler(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        switch (control)
        {
            case ServiceControlStop:
            case ServiceControlShutdown:
                ReportServiceState(ServiceStopPending, waitHintMs: 2000);
                _stopSignal?.Set();
                return NoError;
            case ServiceControlInterrogate:
                ReportServiceState(_serviceStatus.dwCurrentState);
                return NoError;
            default:
                return NoError;
        }
    }

    private static void ReportServiceState(uint state, uint waitHintMs = 0)
    {
        if (_serviceStatusHandle == IntPtr.Zero) return;

        _serviceStatus.dwServiceType = ServiceWin32OwnProcess;
        _serviceStatus.dwCurrentState = state;
        _serviceStatus.dwControlsAccepted = state == ServiceRunning ? (ServiceAcceptStop | ServiceAcceptShutdown) : 0;
        _serviceStatus.dwWin32ExitCode = NoError;
        _serviceStatus.dwServiceSpecificExitCode = 0;
        _serviceStatus.dwCheckPoint = state is ServiceStartPending or ServiceStopPending ? 1u : 0u;
        _serviceStatus.dwWaitHint = waitHintMs;
        SetServiceStatus(_serviceStatusHandle, ref _serviceStatus);
    }

    private static int ExecuteServiceControlCommand(string command)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            Console.Error.WriteLine("Unable to locate Tessel.SensorService executable path.");
            return 1;
        }

        switch (command)
        {
            case "--install":
            {
                // Update existing service or create new LocalSystem delayed-auto service idempotently
                bool exists = RunSc(["query", SensorPipeConstants.ServiceName], out _);
                if (exists)
                {
                    _ = RunSc(["stop", SensorPipeConstants.ServiceName], out _);
                    WaitForServiceStopped(TimeSpan.FromSeconds(5));
                    bool cfgOk = RunSc(
                        ["config", SensorPipeConstants.ServiceName, "binPath=", $"\"{exePath}\"", "start=", "delayed-auto", "obj=", "LocalSystem"],
                        out string cfgErr);
                    if (!cfgOk)
                    {
                        Console.Error.WriteLine(cfgErr);
                        return 1;
                    }
                }
                else
                {
                    bool createOk = RunSc(
                        [
                            "create", SensorPipeConstants.ServiceName,
                            "binPath=", $"\"{exePath}\"",
                            "DisplayName=", SensorPipeConstants.ServiceDisplayName,
                            "start=", "delayed-auto",
                            "obj=", "LocalSystem"
                        ],
                        out string createErr);
                    if (!createOk)
                    {
                        Console.Error.WriteLine(createErr);
                        return 1;
                    }
                }

                _ = RunSc(
                    ["description", SensorPipeConstants.ServiceName, "Provides local read-only PawnIO hardware sensor readings to Tessel without UAC prompts."],
                    out _);
                _ = RunSc(["failure", SensorPipeConstants.ServiceName, "reset=", "60", "actions=", "restart/5000/restart/10000/none/0"], out _);

                bool startOk = RunSc(["start", SensorPipeConstants.ServiceName], out string startOut);
                if (!startOk && !startOut.Contains("1056", StringComparison.Ordinal))
                {
                    Console.Error.WriteLine(startOut);
                    return 1;
                }

                return 0;
            }

            case "--uninstall":
                _ = RunSc(["stop", SensorPipeConstants.ServiceName], out _);
                WaitForServiceStopped(TimeSpan.FromSeconds(5));
                _ = RunSc(["delete", SensorPipeConstants.ServiceName], out _);
                return 0;

            case "--start":
                bool ok = RunSc(["start", SensorPipeConstants.ServiceName], out string outText);
                return (ok || outText.Contains("1056", StringComparison.Ordinal)) ? 0 : 1;

            case "--stop":
                _ = RunSc(["stop", SensorPipeConstants.ServiceName], out _);
                WaitForServiceStopped(TimeSpan.FromSeconds(5));
                return 0;

            default:
                return 2;
        }
    }

    private static void WaitForServiceStopped(TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (!RunSc(["query", SensorPipeConstants.ServiceName], out string output) ||
                output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            Thread.Sleep(150);
        }
    }

    private static bool RunSc(string[] args, out string combinedOutput)
    {
        combinedOutput = string.Empty;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using Process? p = Process.Start(psi);
            if (p is null) return false;
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            combinedOutput = $"{stdout}\n{stderr}".Trim();
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            combinedOutput = ex.Message;
            return false;
        }
    }

    private static string ResolveServiceVersion()
    {
        Assembly asm = typeof(Program).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            string clean = (plusIdx >= 0 ? infoVer[..plusIdx] : infoVer).Trim();
            if (!string.IsNullOrEmpty(clean)) return clean;
        }

        Version? ver = asm.GetName().Version;
        if (ver is not null && (ver.Major > 0 || ver.Minor > 0 || ver.Build > 0))
        {
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
        }

        return RemoteAgentDeployer.DefaultAppVersion;
    }

    private sealed class SyncPipeServerHost : IDisposable
    {
        private readonly LocalSensorPipeServer _server;
        private bool _disposed;

        public SyncPipeServerHost(LibreHardwareMonitorProvider lhm, string pipeName, string version)
        {
            _server = new LocalSensorPipeServer(
                sampleProvider: lhm.SampleNonBlocking,
                isReadyProvider: () => lhm.IsReady,
                serviceVersion: version,
                pipeName: pipeName);
        }

        public void Start() => _server.Start();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _server.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        }
    }

    private delegate void ServiceMainCallback(uint dwArgc, IntPtr lpszArgv);
    private delegate uint ServiceControlHandlerEx(uint dwControl, uint dwEventType, IntPtr lpEventData, IntPtr lpContext);

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_TABLE_ENTRY
    {
        public IntPtr lpServiceName;
        public IntPtr lpServiceProc;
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceCtrlDispatcherW(SERVICE_TABLE_ENTRY[] lpServiceTable);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr RegisterServiceCtrlHandlerExW(
        string lpServiceName,
        ServiceControlHandlerEx lpHandlerProc,
        IntPtr lpContext);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetServiceStatus(IntPtr hServiceStatus, ref SERVICE_STATUS lpServiceStatus);
}
