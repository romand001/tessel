using System.Diagnostics;
using System.IO.Pipes;

namespace Tessel.App.Services;

/// <summary>
/// Per-user single-instance coordinator that wakes an already-running (or tray-hidden) Tessel window
/// over a per-user local Named Pipe before WPF even initializes, enabling &lt;= 50 ms instant refocus.
/// </summary>
public sealed class SingleInstanceCoordinator : IDisposable
{
    private static readonly byte[] WakePayload = "WAKE"u8.ToArray();
    private static readonly byte[] AckPayload = "OK"u8.ToArray();

    private readonly string _mutexName;
    private readonly string _pipeName;
    private Mutex? _mutex;
    private CancellationTokenSource? _listenerCts;
    private Task? _listenerTask;
    private bool _ownsMutex;
    private bool _disposed;

    public SingleInstanceCoordinator(string? mutexName = null, string? pipeName = null)
    {
        string userSuffix = ComputePerUserSuffix();
        _mutexName = string.IsNullOrWhiteSpace(mutexName)
            ? $@"Local\Tessel.Desktop.SingleInstance.v1.{userSuffix}"
            : mutexName;
        _pipeName = string.IsNullOrWhiteSpace(pipeName)
            ? $"TesselDesktopWake_{userSuffix}"
            : pipeName;
    }

    /// <summary>
    /// Raised on a thread-pool thread when a secondary Tessel launch requests focusing the primary window.
    /// </summary>
    public event EventHandler? WakeRequested;

    public bool IsPrimary => _ownsMutex && !_disposed;

    /// <summary>
    /// Attempts to claim primary ownership for this user session. When acquired, starts the background
    /// per-user wake pipe listener immediately.
    /// </summary>
    public bool TryAcquirePrimary()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_ownsMutex) return true;

        bool createdNew;
        var mutex = new Mutex(initiallyOwned: true, _mutexName, out createdNew);
        if (!createdNew)
        {
            // Try non-blocking acquisition in case a prior instance crashed and abandoned the mutex
            try
            {
                if (!mutex.WaitOne(0))
                {
                    mutex.Dispose();
                    return false;
                }
            }
            catch (AbandonedMutexException)
            {
                // Recovered abandoned mutex cleanly
            }
        }

        _mutex = mutex;
        _ownsMutex = true;
        StartWakeListener();
        return true;
    }

    /// <summary>
    /// Sends a wake signal to the primary instance over the per-user pipe and waits briefly for acknowledgement.
    /// </summary>
    public bool SignalPrimary(int timeoutMs = 400)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".",
                _pipeName,
                PipeDirection.InOut,
                PipeOptions.CurrentUserOnly);
            client.Connect(Math.Max(25, timeoutMs));
            client.Write(WakePayload, 0, WakePayload.Length);
            client.Flush();

            byte[] ack = new byte[AckPayload.Length];
            int read = client.Read(ack, 0, ack.Length);
            return read == AckPayload.Length && ack[0] == AckPayload[0] && ack[1] == AckPayload[1];
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Releases single-instance ownership cleanly before spawning a replacement process (e.g., Restart / Elevate)
    /// so the replacement instance becomes the new primary rather than waking this exiting process.
    /// </summary>
    public void ReleaseForRestart()
    {
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        CancellationTokenSource? cts = _listenerCts;
        _listenerCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch { /* ignore */ }
            }
            _mutex.Dispose();
            _mutex = null;
            _ownsMutex = false;
        }
    }

    private void StartWakeListener()
    {
        // Create the first listening pipe handle synchronously so secondary launches can connect immediately
        var firstServer = new NamedPipeServerStream(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 4,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        _listenerCts = new CancellationTokenSource();
        CancellationToken ct = _listenerCts.Token;
        _listenerTask = Task.Run(() => ListenLoopAsync(firstServer, ct), CancellationToken.None);
    }

    private async Task ListenLoopAsync(NamedPipeServerStream? initialServer, CancellationToken ct)
    {
        NamedPipeServerStream? pending = initialServer;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = pending;
            pending = null;
            try
            {
                server ??= new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 4,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await using (server)
                {
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                    byte[] buf = new byte[WakePayload.Length];
                    int read = await server.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false);
                    if (read == WakePayload.Length &&
                        buf[0] == WakePayload[0] &&
                        buf[1] == WakePayload[1] &&
                        buf[2] == WakePayload[2] &&
                        buf[3] == WakePayload[3])
                    {
                        try
                        {
                            await server.WriteAsync(AckPayload.AsMemory(), ct).ConfigureAwait(false);
                            await server.FlushAsync(ct).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Secondary client may exit immediately
                        }

                        WakeRequested?.Invoke(this, EventArgs.Empty);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(50, ct).ConfigureAwait(false); } catch { break; }
            }
        }

        pending?.Dispose();
    }

    private static string ComputePerUserSuffix()
    {
        // Pure 64-bit FNV-1a hash avoids loading System.Security.Cryptography / CNG before WPF or on wake exit
        string raw = $"{Environment.UserDomainName}\\{Environment.UserName}#{Process.GetCurrentProcess().SessionId}";
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < raw.Length; i++)
        {
            hash ^= raw[i];
            hash *= 1099511628211UL;
        }
        return hash.ToString("x12");
    }
}
