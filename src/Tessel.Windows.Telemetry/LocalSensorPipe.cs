using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Converts between <see cref="LibreHardwareSnapshot"/> and wire-safe <see cref="SensorPipeSnapshotDto"/>.
/// </summary>
public static class SensorPipeSnapshotMapper
{
    public static SensorPipeSnapshotDto ToDto(LibreHardwareSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var storage = new SensorPipeStorageTempDto[snapshot.StorageTemperatures.Count];
        for (int i = 0; i < snapshot.StorageTemperatures.Count; i++)
        {
            LhmStorageTemperature s = snapshot.StorageTemperatures[i];
            storage[i] = new SensorPipeStorageTempDto(s.Name, s.Identifier, s.TemperatureC);
        }

        return new SensorPipeSnapshotDto(
            HasHardwareSensors: snapshot.HasHardwareSensors,
            CpuName: snapshot.CpuName,
            CpuPackageTempC: snapshot.CpuPackageTempC,
            CpuPackagePowerWatts: snapshot.CpuPackagePowerWatts,
            CpuClockMHz: snapshot.CpuClockMHz,
            CpuLoadPercent: snapshot.CpuLoadPercent,
            CpuCoreClocksMHz: snapshot.CpuCoreClocksMHz is double?[] c ? c : snapshot.CpuCoreClocksMHz.ToArray(),
            CpuCoreTempsC: snapshot.CpuCoreTempsC is double?[] t ? t : snapshot.CpuCoreTempsC.ToArray(),
            CpuCorePowersWatts: snapshot.CpuCorePowersWatts is double?[] p ? p : snapshot.CpuCorePowersWatts.ToArray(),
            GpuName: snapshot.GpuName,
            GpuUtilizationPercent: snapshot.GpuUtilizationPercent,
            GpuCoreClockMHz: snapshot.GpuCoreClockMHz,
            GpuTempC: snapshot.GpuTempC,
            GpuHotspotTempC: snapshot.GpuHotspotTempC,
            GpuPowerWatts: snapshot.GpuPowerWatts,
            GpuVramUsedMB: snapshot.GpuVramUsedMB,
            GpuVramTotalMB: snapshot.GpuVramTotalMB,
            GpuSharedMemoryUsedMB: snapshot.GpuSharedMemoryUsedMB,
            StorageTemperatures: storage,
            Fans: snapshot.Fans is FanReading[] f ? f : snapshot.Fans.ToArray(),
            Temperatures: snapshot.Temperatures is TemperatureReading[] tr ? tr : snapshot.Temperatures.ToArray(),
            Battery: snapshot.Battery);
    }

    public static LibreHardwareSnapshot FromDto(SensorPipeSnapshotDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var storage = new LhmStorageTemperature[dto.StorageTemperatures?.Length ?? 0];
        if (dto.StorageTemperatures is not null)
        {
            for (int i = 0; i < dto.StorageTemperatures.Length; i++)
            {
                SensorPipeStorageTempDto s = dto.StorageTemperatures[i];
                storage[i] = new LhmStorageTemperature(s.Name, s.Identifier, s.TemperatureC);
            }
        }

        return new LibreHardwareSnapshot(
            HasHardwareSensors: dto.HasHardwareSensors,
            CpuName: dto.CpuName,
            CpuPackageTempC: dto.CpuPackageTempC,
            CpuPackagePowerWatts: dto.CpuPackagePowerWatts,
            CpuClockMHz: dto.CpuClockMHz,
            CpuLoadPercent: dto.CpuLoadPercent,
            CpuCoreClocksMHz: dto.CpuCoreClocksMHz ?? Array.Empty<double?>(),
            CpuCoreTempsC: dto.CpuCoreTempsC ?? Array.Empty<double?>(),
            CpuCorePowersWatts: dto.CpuCorePowersWatts ?? Array.Empty<double?>(),
            GpuName: dto.GpuName,
            GpuUtilizationPercent: dto.GpuUtilizationPercent,
            GpuCoreClockMHz: dto.GpuCoreClockMHz,
            GpuTempC: dto.GpuTempC,
            GpuHotspotTempC: dto.GpuHotspotTempC,
            GpuPowerWatts: dto.GpuPowerWatts,
            GpuVramUsedMB: dto.GpuVramUsedMB,
            GpuVramTotalMB: dto.GpuVramTotalMB,
            GpuSharedMemoryUsedMB: dto.GpuSharedMemoryUsedMB,
            StorageTemperatures: storage,
            Fans: dto.Fans ?? Array.Empty<FanReading>(),
            Temperatures: dto.Temperatures ?? Array.Empty<TemperatureReading>(),
            Battery: dto.Battery);
    }
}

/// <summary>
/// Strictly local, strictly read-only Windows Named Pipe server hosting on-demand PawnIO/LHM sensor snapshots.
/// Enforces <c>PIPE_REJECT_REMOTE_CLIENTS</c> in the Windows kernel and performs zero periodic polling while idle.
/// </summary>
public sealed class LocalSensorPipeServer : IAsyncDisposable
{
    private const uint PipeAccessDuplex = 0x00000003;
    private const uint FileFlagOverlapped = 0x40000000;
    private const uint PipeTypeByte = 0x00000000;
    private const uint PipeReadModeByte = 0x00000000;
    private const uint PipeWait = 0x00000000;
    private const uint PipeRejectRemoteClients = 0x00000008;
    private const int MaxPipeInstances = 16;
    private const uint BufferSize = 65536;
    private const uint SddlRevision1 = 1;

    // DACL granting FullControl to LocalSystem (SY), Administrators (BA), and Owner (OW),
    // and Read/Write to local AuthenticatedUsers (AU). Remote clients are rejected by PIPE_REJECT_REMOTE_CLIENTS.
    internal const string DefaultSecurityDescriptorSddl = "D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;GA;;;OW)(A;;GRGW;;;AU)";

    private readonly string _pipeName;
    private readonly Func<LibreHardwareSnapshot> _sampleProvider;
    private readonly Func<bool> _isReadyProvider;
    private readonly string _serviceVersion;
    private readonly TimeSpan _coalesceWindow;
    private readonly object _cacheLock = new();

    private LibreHardwareSnapshot? _cachedSnapshot;
    private long _cachedTimestamp;
    private long _sampleInvocationCount;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoopTask;
    private bool _disposed;

    public LocalSensorPipeServer(
        Func<LibreHardwareSnapshot> sampleProvider,
        Func<bool> isReadyProvider,
        string serviceVersion = RemoteAgentDeployer.DefaultAppVersion,
        string pipeName = SensorPipeConstants.DefaultPipeName,
        TimeSpan? coalesceWindow = null)
    {
        _sampleProvider = sampleProvider ?? throw new ArgumentNullException(nameof(sampleProvider));
        _isReadyProvider = isReadyProvider ?? throw new ArgumentNullException(nameof(isReadyProvider));
        _serviceVersion = string.IsNullOrWhiteSpace(serviceVersion) ? RemoteAgentDeployer.DefaultAppVersion : serviceVersion;
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? SensorPipeConstants.DefaultPipeName : pipeName;
        _coalesceWindow = coalesceWindow ?? TimeSpan.FromMilliseconds(200);
    }

    public string PipeName => _pipeName;

    /// <summary>
    /// Flags passed to Win32 <c>CreateNamedPipeW</c> (exposed internally for security regression tests).
    /// </summary>
    internal static uint PipeModeFlags => PipeTypeByte | PipeReadModeByte | PipeWait | PipeRejectRemoteClients;

    /// <summary>
    /// Total number of on-demand hardware sample calls performed (remains 0 while idle with zero clients).
    /// </summary>
    public long SampleInvocationCount => Interlocked.Read(ref _sampleInvocationCount);

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_cts is not null)
        {
            return;
        }

        // Create the first listening pipe handle synchronously so WaitNamedPipeW sees the endpoint immediately
        NamedPipeServerStream firstStream = CreateHardenedPipeStream(_pipeName);
        _cts = new CancellationTokenSource();
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(firstStream, _cts.Token), CancellationToken.None);
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? cts = _cts;
        _cts = null;
        if (cts is not null)
        {
            try { await cts.CancelAsync().ConfigureAwait(false); } catch { /* ignore */ }
            cts.Dispose();
        }

        Task? loop = _acceptLoopTask;
        _acceptLoopTask = null;
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); } catch { /* ignore */ }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(NamedPipeServerStream? initialStream, CancellationToken ct)
    {
        NamedPipeServerStream? pendingStream = initialStream;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? serverStream = pendingStream;
            pendingStream = null;
            try
            {
                serverStream ??= CreateHardenedPipeStream(_pipeName);
                await serverStream.WaitForConnectionAsync(ct).ConfigureAwait(false);

                NamedPipeServerStream connected = serverStream;
                serverStream = null;
                _ = Task.Run(() => HandleClientAsync(connected, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                serverStream?.Dispose();
                break;
            }
            catch
            {
                serverStream?.Dispose();
                try { await Task.Delay(50, ct).ConfigureAwait(false); } catch { break; }
            }
        }

        pendingStream?.Dispose();
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken serverCt)
    {
        await using (stream)
        {
            using var ioCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
            ioCts.CancelAfter(TimeSpan.FromSeconds(2));

            try
            {
                (byte[]? payload, bool oversized) = await SensorPipeProtocol
                    .ReadFrameAsync(stream, SensorPipeConstants.MaxRequestBytes, ioCts.Token)
                    .ConfigureAwait(false);

                if (oversized)
                {
                    await TryWriteResponseAsync(
                        stream,
                        new SensorPipeResponse(
                            SensorPipeConstants.ProtocolVersion,
                            Ok: false,
                            Ready: _isReadyProvider(),
                            ServiceVersion: _serviceVersion,
                            Error: SensorPipeConstants.ErrorInvalidFrame),
                        ioCts.Token).ConfigureAwait(false);
                    return;
                }

                if (payload is null)
                {
                    return;
                }

                if (!SensorPipeProtocol.TryValidateRequest(payload, out SensorPipeRequest? request, out string errorCode) ||
                    request is null)
                {
                    await TryWriteResponseAsync(
                        stream,
                        new SensorPipeResponse(
                            SensorPipeConstants.ProtocolVersion,
                            Ok: false,
                            Ready: _isReadyProvider(),
                            ServiceVersion: _serviceVersion,
                            Error: errorCode),
                        ioCts.Token).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(request.Op, SensorPipeConstants.OpPing, StringComparison.Ordinal))
                {
                    await TryWriteResponseAsync(
                        stream,
                        new SensorPipeResponse(
                            SensorPipeConstants.ProtocolVersion,
                            Ok: true,
                            Ready: _isReadyProvider(),
                            ServiceVersion: _serviceVersion),
                        ioCts.Token).ConfigureAwait(false);
                    return;
                }

                // On-demand sample with short coalescing window so multiple panes share one PawnIO poll
                LibreHardwareSnapshot snap = SampleCoalesced();
                await TryWriteResponseAsync(
                    stream,
                    new SensorPipeResponse(
                        SensorPipeConstants.ProtocolVersion,
                        Ok: true,
                        Ready: _isReadyProvider(),
                        ServiceVersion: _serviceVersion,
                        Snapshot: SensorPipeSnapshotMapper.ToDto(snap)),
                    ioCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Client disconnected or timed out cleanly
            }
        }
    }

    private LibreHardwareSnapshot SampleCoalesced()
    {
        lock (_cacheLock)
        {
            if (_cachedSnapshot is not null && _coalesceWindow > TimeSpan.Zero)
            {
                TimeSpan age = System.Diagnostics.Stopwatch.GetElapsedTime(_cachedTimestamp);
                if (age < _coalesceWindow)
                {
                    return _cachedSnapshot;
                }
            }

            Interlocked.Increment(ref _sampleInvocationCount);
            LibreHardwareSnapshot fresh = _sampleProvider();
            _cachedSnapshot = fresh;
            _cachedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            return fresh;
        }
    }

    private static async Task TryWriteResponseAsync(Stream stream, SensorPipeResponse response, CancellationToken ct)
    {
        try
        {
            byte[] bytes = SensorPipeProtocol.SerializeResponse(response);
            await SensorPipeProtocol.WriteFrameAsync(stream, bytes, SensorPipeConstants.MaxResponseBytes, ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore broken pipe writes when client disconnects early
        }
    }

    /// <summary>
    /// Creates a Windows Named Pipe handle with <c>PIPE_REJECT_REMOTE_CLIENTS</c> and an explicit DACL
    /// allowing local authenticated users while rejecting all SMB/network connections in the kernel.
    /// </summary>
    internal static NamedPipeServerStream CreateHardenedPipeStream(string pipeName)
    {
        string fullPipePath = $@"\\.\pipe\{pipeName}";
        IntPtr secDescPtr = IntPtr.Zero;

        try
        {
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(
                    DefaultSecurityDescriptorSddl,
                    SddlRevision1,
                    out secDescPtr,
                    out _))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to build sensor Named Pipe security descriptor.");
            }

            var sa = new SECURITY_ATTRIBUTES
            {
                nLength = (uint)Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = secDescPtr,
                bInheritHandle = false
            };

            SafePipeHandle handle = CreateNamedPipeW(
                fullPipePath,
                PipeAccessDuplex | FileFlagOverlapped,
                PipeModeFlags,
                MaxPipeInstances,
                BufferSize,
                BufferSize,
                0,
                ref sa);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(err, $"CreateNamedPipeW failed for '{fullPipePath}'.");
            }

            return new NamedPipeServerStream(PipeDirection.InOut, isAsync: true, isConnected: false, handle);
        }
        finally
        {
            if (secDescPtr != IntPtr.Zero)
            {
                LocalFree(secDescPtr);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public uint nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bInheritHandle;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafePipeHandle CreateNamedPipeW(
        string lpName,
        uint dwOpenMode,
        uint dwPipeMode,
        uint nMaxInstances,
        uint nOutBufferSize,
        uint nInBufferSize,
        uint nDefaultTimeOut,
        ref SECURITY_ATTRIBUTES lpSecurityAttributes);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string stringSecurityDescriptor,
        uint stringSDRevision,
        out IntPtr securityDescriptor,
        out uint securityDescriptorSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}

/// <summary>
/// Fast, non-blocking local Named Pipe client querying <c>TesselSensorService</c>.
/// Uses a sub-millisecond <c>WaitNamedPipeW</c> presence probe so missing services cost &lt; 0.1 ms.
/// </summary>
public sealed class LocalSensorPipeClient
{
    private const int ErrorFileNotFound = 2;
    private readonly string _pipeName;
    private readonly string _fullPipePath;

    public LocalSensorPipeClient(string pipeName = SensorPipeConstants.DefaultPipeName)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? SensorPipeConstants.DefaultPipeName : pipeName;
        _fullPipePath = $@"\\.\pipe\{_pipeName}";
    }

    public string PipeName => _pipeName;

    /// <summary>
    /// Returns <see langword="true"/> when a local server instance is currently listening on the pipe (&lt; 0.1 ms check).
    /// </summary>
    public bool IsPipeAvailable()
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (WaitNamedPipeW(_fullPipePath, 1))
        {
            return true;
        }

        int err = Marshal.GetLastWin32Error();
        // ERROR_FILE_NOT_FOUND means no server exists; ERROR_SEM_TIMEOUT means server exists but is busy
        return err != ErrorFileNotFound;
    }

    public async Task<SensorPipeResponse?> SendRawRequestAsync(
        byte[] rawPayload,
        int connectTimeoutMs = 50,
        int ioTimeoutMs = 250,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows() || !IsPipeAvailable())
        {
            return null;
        }

        try
        {
            await using var client = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous);

            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(Math.Max(10, connectTimeoutMs));
            await client.ConnectAsync(connectCts.Token).ConfigureAwait(false);

            using var ioCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ioCts.CancelAfter(Math.Max(50, ioTimeoutMs));

            await SensorPipeProtocol.WriteFrameAsync(
                client,
                rawPayload,
                Math.Max(SensorPipeConstants.MaxRequestBytes, rawPayload.Length),
                ioCts.Token).ConfigureAwait(false);

            (byte[]? responseBytes, bool oversized) = await SensorPipeProtocol
                .ReadFrameAsync(client, SensorPipeConstants.MaxResponseBytes, ioCts.Token)
                .ConfigureAwait(false);

            if (oversized || responseBytes is null)
            {
                return null;
            }

            return SensorPipeProtocol.DeserializeResponse(responseBytes);
        }
        catch
        {
            return null;
        }
    }

    public async Task<SensorPipeResponse?> TryPingAsync(int timeoutMs = 100, CancellationToken ct = default)
    {
        byte[] req = SensorPipeProtocol.SerializeRequest(
            new SensorPipeRequest(SensorPipeConstants.ProtocolVersion, SensorPipeConstants.OpPing));
        return await SendRawRequestAsync(req, connectTimeoutMs: Math.Min(30, timeoutMs), ioTimeoutMs: timeoutMs, ct)
            .ConfigureAwait(false);
    }

    public async Task<LibreHardwareSnapshot?> TrySampleAsync(
        int connectTimeoutMs = 30,
        int ioTimeoutMs = 250,
        CancellationToken ct = default)
    {
        byte[] req = SensorPipeProtocol.SerializeRequest(
            new SensorPipeRequest(SensorPipeConstants.ProtocolVersion, SensorPipeConstants.OpSample));
        SensorPipeResponse? resp = await SendRawRequestAsync(req, connectTimeoutMs, ioTimeoutMs, ct).ConfigureAwait(false);
        if (resp is not { Ok: true, Snapshot: not null })
        {
            return null;
        }

        return SensorPipeSnapshotMapper.FromDto(resp.Snapshot);
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WaitNamedPipeW(string lpNamedPipeName, uint nTimeOut);
}
