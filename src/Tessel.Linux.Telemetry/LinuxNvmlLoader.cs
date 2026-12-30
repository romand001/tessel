using System.Runtime.InteropServices;
using System.Text;

namespace Tessel.Linux.Telemetry;

/// <summary>
/// GPU snapshot retrieved from NVIDIA NVML (<c>libnvidia-ml.so.1</c>) via runtime <c>NativeLibrary.TryLoad</c>.
/// </summary>
public sealed record NvmlGpuSnapshot(
    string Name,
    double? UtilizationPercent,
    double? CoreClockMHz,
    double? TemperatureC,
    double? PowerWatts,
    double? VramUsedMB,
    double? VramTotalMB);

/// <summary>
/// Testable abstraction over runtime NVIDIA NVML queries.
/// </summary>
public interface INvmlProvider : IDisposable
{
    NvmlGpuSnapshot? SampleGpu();
    IReadOnlyDictionary<int, double> SampleProcessUtilization();
}

/// <summary>
/// Zero-dependency runtime <c>dlopen</c> (<see cref="NativeLibrary.TryLoad"/>) bindings for
/// <c>libnvidia-ml.so.1</c> on Linux. Degrades cleanly to <see langword="null"/> when no NVIDIA driver is present.
/// </summary>
public sealed unsafe class LinuxNvmlHandle : INvmlProvider
{
    private const int NvmlSuccess = 0;
    private const uint NvmlClockGraphics = 0;
    private const uint NvmlTemperatureGpu = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization
    {
        public uint Gpu;
        public uint Memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlProcessUtilizationSample
    {
        public uint Pid;
        public ulong TimeStamp;
        public uint SmUtil;
        public uint MemUtil;
        public uint EncUtil;
        public uint DecUtil;
    }

    private readonly object _sync = new();
    private nint _libraryHandle;
    private nint _deviceHandle;
    private readonly string _deviceName;
    private readonly delegate* unmanaged[Cdecl]<int> _shutdown;
    private readonly delegate* unmanaged[Cdecl]<nint, NvmlUtilization*, int> _getUtil;
    private readonly delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int> _getMem;
    private readonly delegate* unmanaged[Cdecl]<nint, uint, uint*, int> _getClock;
    private readonly delegate* unmanaged[Cdecl]<nint, uint, uint*, int> _getTemp;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, int> _getPower;
    private readonly delegate* unmanaged[Cdecl]<nint, NvmlProcessUtilizationSample*, uint*, ulong, int> _getProcUtil;
    private ulong _lastProcTs;
    private bool _disposed;

    private LinuxNvmlHandle(
        nint libraryHandle,
        nint deviceHandle,
        string deviceName,
        delegate* unmanaged[Cdecl]<int> shutdown,
        delegate* unmanaged[Cdecl]<nint, NvmlUtilization*, int> getUtil,
        delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int> getMem,
        delegate* unmanaged[Cdecl]<nint, uint, uint*, int> getClock,
        delegate* unmanaged[Cdecl]<nint, uint, uint*, int> getTemp,
        delegate* unmanaged[Cdecl]<nint, uint*, int> getPower,
        delegate* unmanaged[Cdecl]<nint, NvmlProcessUtilizationSample*, uint*, ulong, int> getProcUtil)
    {
        _libraryHandle = libraryHandle;
        _deviceHandle = deviceHandle;
        _deviceName = deviceName;
        _shutdown = shutdown;
        _getUtil = getUtil;
        _getMem = getMem;
        _getClock = getClock;
        _getTemp = getTemp;
        _getPower = getPower;
        _getProcUtil = getProcUtil;
    }

    /// <summary>
    /// Attempts to load <c>libnvidia-ml.so.1</c> and bind GPU index 0 on Linux; returns <see langword="null"/> otherwise.
    /// </summary>
    public static LinuxNvmlHandle? TryLoad()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        nint handle = nint.Zero;
        if (!NativeLibrary.TryLoad("libnvidia-ml.so.1", out handle) &&
            !NativeLibrary.TryLoad("libnvidia-ml.so", out handle))
        {
            return null;
        }

        try
        {
            nint initSym = GetExportOrZero(handle, "nvmlInit_v2");
            if (initSym == nint.Zero) initSym = GetExportOrZero(handle, "nvmlInit");

            nint shutdownSym = GetExportOrZero(handle, "nvmlShutdown");

            nint countSym = GetExportOrZero(handle, "nvmlDeviceGetCount_v2");
            if (countSym == nint.Zero) countSym = GetExportOrZero(handle, "nvmlDeviceGetCount");

            nint devSym = GetExportOrZero(handle, "nvmlDeviceGetHandleByIndex_v2");
            if (devSym == nint.Zero) devSym = GetExportOrZero(handle, "nvmlDeviceGetHandleByIndex");

            if (initSym == nint.Zero || countSym == nint.Zero || devSym == nint.Zero)
            {
                NativeLibrary.Free(handle);
                return null;
            }

            var initFn = (delegate* unmanaged[Cdecl]<int>)initSym;
            var shutdownFn = (delegate* unmanaged[Cdecl]<int>)shutdownSym;
            var countFn = (delegate* unmanaged[Cdecl]<uint*, int>)countSym;
            var devFn = (delegate* unmanaged[Cdecl]<uint, nint*, int>)devSym;

            if (initFn() != NvmlSuccess)
            {
                NativeLibrary.Free(handle);
                return null;
            }

            uint count = 0;
            if (countFn(&count) != NvmlSuccess || count == 0)
            {
                if (shutdownFn != null) shutdownFn();
                NativeLibrary.Free(handle);
                return null;
            }

            nint device = nint.Zero;
            if (devFn(0, &device) != NvmlSuccess || device == nint.Zero)
            {
                if (shutdownFn != null) shutdownFn();
                NativeLibrary.Free(handle);
                return null;
            }

            string deviceName = "NVIDIA GPU";
            nint nameSym = GetExportOrZero(handle, "nvmlDeviceGetName");
            if (nameSym != nint.Zero)
            {
                var nameFn = (delegate* unmanaged[Cdecl]<nint, byte*, uint, int>)nameSym;
                byte* buf = stackalloc byte[96];
                if (nameFn(device, buf, 96) == NvmlSuccess)
                {
                    int len = 0;
                    while (len < 96 && buf[len] != 0) len++;
                    string parsed = Encoding.UTF8.GetString(buf, len).Trim();
                    if (!string.IsNullOrEmpty(parsed))
                    {
                        deviceName = parsed;
                    }
                }
            }

            return new LinuxNvmlHandle(
                handle,
                device,
                deviceName,
                shutdownFn,
                (delegate* unmanaged[Cdecl]<nint, NvmlUtilization*, int>)GetExportOrZero(handle, "nvmlDeviceGetUtilizationRates"),
                (delegate* unmanaged[Cdecl]<nint, NvmlMemory*, int>)GetExportOrZero(handle, "nvmlDeviceGetMemoryInfo"),
                (delegate* unmanaged[Cdecl]<nint, uint, uint*, int>)GetExportOrZero(handle, "nvmlDeviceGetClockInfo"),
                (delegate* unmanaged[Cdecl]<nint, uint, uint*, int>)GetExportOrZero(handle, "nvmlDeviceGetTemperature"),
                (delegate* unmanaged[Cdecl]<nint, uint*, int>)GetExportOrZero(handle, "nvmlDeviceGetPowerUsage"),
                (delegate* unmanaged[Cdecl]<nint, NvmlProcessUtilizationSample*, uint*, ulong, int>)GetExportOrZero(handle, "nvmlDeviceGetProcessUtilization"));
        }
        catch
        {
            if (handle != nint.Zero)
            {
                NativeLibrary.Free(handle);
            }
            return null;
        }
    }

    public NvmlGpuSnapshot? SampleGpu()
    {
        lock (_sync)
        {
            if (_disposed || _deviceHandle == nint.Zero) return null;

            double? utilPct = null;
            if (_getUtil != null)
            {
                NvmlUtilization u = default;
                if (_getUtil(_deviceHandle, &u) == NvmlSuccess)
                {
                    utilPct = Math.Clamp((double)u.Gpu, 0.0, 100.0);
                }
            }

            double? vramUsedMb = null;
            double? vramTotalMb = null;
            if (_getMem != null)
            {
                NvmlMemory m = default;
                if (_getMem(_deviceHandle, &m) == NvmlSuccess && m.Total > 0)
                {
                    vramUsedMb = m.Used / (1024.0 * 1024.0);
                    vramTotalMb = m.Total / (1024.0 * 1024.0);
                }
            }

            double? coreClockMhz = null;
            if (_getClock != null)
            {
                uint mhz = 0;
                if (_getClock(_deviceHandle, NvmlClockGraphics, &mhz) == NvmlSuccess && mhz > 0)
                {
                    coreClockMhz = mhz;
                }
            }

            double? tempC = null;
            if (_getTemp != null)
            {
                uint temp = 0;
                if (_getTemp(_deviceHandle, NvmlTemperatureGpu, &temp) == NvmlSuccess && temp is > 0 and < 150)
                {
                    tempC = temp;
                }
            }

            double? powerW = null;
            if (_getPower != null)
            {
                uint mw = 0;
                if (_getPower(_deviceHandle, &mw) == NvmlSuccess && mw > 0)
                {
                    powerW = mw / 1000.0;
                }
            }

            return new NvmlGpuSnapshot(_deviceName, utilPct, coreClockMhz, tempC, powerW, vramUsedMb, vramTotalMb);
        }
    }

    public IReadOnlyDictionary<int, double> SampleProcessUtilization()
    {
        var result = new Dictionary<int, double>();
        lock (_sync)
        {
            if (_disposed || _deviceHandle == nint.Zero || _getProcUtil == null) return result;

            const int MaxSamples = 256;
            NvmlProcessUtilizationSample* samples = stackalloc NvmlProcessUtilizationSample[MaxSamples];
            uint count = MaxSamples;
            int rc = _getProcUtil(_deviceHandle, samples, &count, _lastProcTs);
            if (rc != NvmlSuccess) return result;

            ulong maxTs = _lastProcTs;
            int n = (int)Math.Min(count, MaxSamples);
            for (int i = 0; i < n; i++)
            {
                if (samples[i].TimeStamp > maxTs) maxTs = samples[i].TimeStamp;
                int pid = (int)samples[i].Pid;
                double pct = Math.Clamp((double)samples[i].SmUtil, 0.0, 100.0);
                result[pid] = result.TryGetValue(pid, out double existing)
                    ? Math.Clamp(existing + pct, 0.0, 100.0)
                    : pct;
            }

            _lastProcTs = maxTs;
        }

        return result;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_shutdown != null) _shutdown();
            }
            catch
            {
                // Ignore NVML shutdown errors
            }

            if (_libraryHandle != nint.Zero)
            {
                NativeLibrary.Free(_libraryHandle);
                _libraryHandle = nint.Zero;
            }

            _deviceHandle = nint.Zero;
        }
    }

    private static nint GetExportOrZero(nint handle, string symbol) =>
        NativeLibrary.TryGetExport(handle, symbol, out nint ptr) ? ptr : nint.Zero;
}
