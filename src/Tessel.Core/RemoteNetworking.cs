using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace Tessel.Core;

/// <summary>
/// Persisted identity config for a C# headless Tessel agent (`config.json`, owner-only permissions).
/// </summary>
public sealed class AgentIdentityConfig
{
    public string AgentId { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
}

/// <summary>
/// Self-signed TLS 1.3 certificate identity (loaded via PKCS#12 for Windows SChannel compatibility)
/// and pairing token for <see cref="TesselAgentServer"/>.
/// </summary>
public sealed class TesselAgentIdentity : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public TesselAgentIdentity(
        string agentId,
        string hostname,
        string token,
        string fingerprintSha256,
        X509Certificate2 certificate)
    {
        AgentId = agentId;
        Hostname = hostname;
        Token = token;
        FingerprintSha256 = fingerprintSha256;
        FingerprintPrefix = new string(fingerprintSha256.Where(c => c != ':').Take(16).ToArray());
        Certificate = certificate;
    }

    public string AgentId { get; }
    public string Hostname { get; }
    public string Token { get; }
    public string FingerprintSha256 { get; }
    public string FingerprintPrefix { get; }
    public X509Certificate2 Certificate { get; }

    /// <summary>
    /// Loads or bootstraps `cert.pem`, `key.pem`, and `config.json` inside <paramref name="configDir"/>.
    /// </summary>
    public static TesselAgentIdentity LoadOrCreate(string configDir, string? tokenOverride = null)
    {
        Directory.CreateDirectory(configDir);

        string hostname = Environment.MachineName;
        if (string.IsNullOrWhiteSpace(hostname))
        {
            hostname = "tessel-host";
        }

        string configPath = Path.Combine(configDir, "config.json");
        string certPath = Path.Combine(configDir, "cert.pem");
        string keyPath = Path.Combine(configDir, "key.pem");

        AgentIdentityConfig cfg;
        if (File.Exists(configPath))
        {
            cfg = JsonSerializer.Deserialize<AgentIdentityConfig>(File.ReadAllText(configPath))
                ?? new AgentIdentityConfig();
        }
        else
        {
            cfg = new AgentIdentityConfig
            {
                AgentId = GenerateAgentId(),
                Token = GeneratePairingToken()
            };
            File.WriteAllText(configPath, JsonSerializer.Serialize(cfg, JsonOptions));
            TryRestrictUnixPermissions(configPath);
        }

        if (string.IsNullOrWhiteSpace(cfg.AgentId)) cfg.AgentId = GenerateAgentId();
        if (string.IsNullOrWhiteSpace(cfg.Token)) cfg.Token = GeneratePairingToken();
        if (!string.IsNullOrWhiteSpace(tokenOverride))
        {
            cfg.Token = tokenOverride.Trim();
        }

        if (!File.Exists(certPath) || !File.Exists(keyPath))
        {
            GenerateSelfSignedPem(hostname, certPath, keyPath);
        }

        // Round-trip through PKCS#12 so Windows SChannel accepts the server private key handle cleanly
        using X509Certificate2 pemCert = X509Certificate2.CreateFromPemFile(certPath, keyPath);
        byte[] pfxBytes = pemCert.Export(X509ContentType.Pkcs12);
        X509Certificate2 serverCert = X509CertificateLoader.LoadPkcs12(
            pfxBytes,
            password: null,
            keyStorageFlags: X509KeyStorageFlags.Exportable);

        byte[] sha256 = SHA256.HashData(serverCert.GetRawCertData());
        string fingerprint = RemoteEndpointHelpers.FormatFingerprintSha256(sha256);
        return new TesselAgentIdentity(cfg.AgentId, hostname, cfg.Token, fingerprint, serverCert);
    }

    public void Dispose() => Certificate.Dispose();

    private static void GenerateSelfSignedPem(string hostname, string certPath, string keyPath)
    {
        using ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest(
            $"CN=Tessel Agent ({hostname})",
            ecdsa,
            HashAlgorithmName.SHA256);

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(hostname);
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));

        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 cert = req.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(10));

        File.WriteAllText(certPath, cert.ExportCertificatePem());
        File.WriteAllText(keyPath, ecdsa.ExportPkcs8PrivateKeyPem());
        TryRestrictUnixPermissions(certPath);
        TryRestrictUnixPermissions(keyPath);
    }

    private static void TryRestrictUnixPermissions(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch
            {
                // Best-effort permission hardening
            }
        }
    }

    private static string GenerateAgentId()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(8);
        string os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "mac" : "linux";
        return $"{os}-{Convert.ToHexString(bytes).ToLowerInvariant()}";
    }

    private static string GeneratePairingToken()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        byte[] rnd = RandomNumberGenerator.GetBytes(16);
        var sb = new StringBuilder("TESL-", 24);
        for (int i = 0; i < 16; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append('-');
            sb.Append(alphabet[rnd[i] % alphabet.Length]);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Demand-driven, strictly read-only TLS 1.3 tessel-wire/1 server usable by `Tessel.Agent` and loopback tests.
/// Performs zero hardware or process polling while zero clients are authenticated.
/// </summary>
public sealed class TesselAgentServer : IAsyncDisposable
{
    private readonly TesselAgentIdentity _identity;
    private readonly ITelemetryProvider _telemetryProvider;
    private readonly IProcessTelemetryProvider _processProvider;
    private readonly string _osKind;
    private readonly string _osVersion;
    private readonly string _agentVersion;
    private readonly ConcurrentDictionary<IPAddress, (int Count, DateTimeOffset LastUtc)> _authFailures = new();
    private readonly SemaphoreSlim _telemetryGate = new(1, 1);
    private readonly SemaphoreSlim _processGate = new(1, 1);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    public TesselAgentServer(
        TesselAgentIdentity identity,
        ITelemetryProvider telemetryProvider,
        IProcessTelemetryProvider processProvider,
        string? osKind = null,
        string? osVersion = null,
        string agentVersion = RemoteAgentDeployer.DefaultAppVersion)
    {
        _identity = identity ?? throw new ArgumentNullException(nameof(identity));
        _telemetryProvider = telemetryProvider ?? throw new ArgumentNullException(nameof(telemetryProvider));
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _osKind = osKind ?? (OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux");
        _osVersion = osVersion ?? RuntimeInformation.OSDescription;
        _agentVersion = agentVersion;
    }

    public IPEndPoint? LocalEndPoint => _listener?.LocalEndpoint as IPEndPoint;

    public void Start(IPAddress bindAddress, int port)
    {
        if (_listener is not null) return;
        _listener = new TcpListener(bindAddress, port);
        _listener.Start();
        _cts = new CancellationTokenSource();
        _acceptTask = AcceptLoopAsync(_cts.Token);
    }

    public async Task StopAsync()
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }

        _listener?.Stop();
        if (_acceptTask is not null)
        {
            try { await _acceptTask.ConfigureAwait(false); } catch { /* expected */ }
        }

        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _acceptTask = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _telemetryGate.Dispose();
        _processGate.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient tcp, CancellationToken serverCt)
    {
        using (tcp)
        {
            tcp.NoDelay = true;
            IPAddress peerIp = (tcp.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.Loopback;

            await using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            using var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
            handshakeCts.CancelAfter(TimeSpan.FromSeconds(10));

            try
            {
                var tlsOpts = new SslServerAuthenticationOptions
                {
                    ServerCertificate = _identity.Certificate,
                    ClientCertificateRequired = false,
                    EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                };
                await ssl.AuthenticateAsServerAsync(tlsOpts, handshakeCts.Token).ConfigureAwait(false);
            }
            catch
            {
                return;
            }

            // Read initial ClientHello
            (WireMessageType MessageType, byte[] Payload)? helloFrame;
            try
            {
                helloFrame = await TesselWireCodec.ReadFrameAsync(ssl, handshakeCts.Token).ConfigureAwait(false);
            }
            catch
            {
                return;
            }

            if (helloFrame is null) return;
            if (helloFrame.Value.MessageType != WireMessageType.ClientHello)
            {
                await TrySendRawAsync(ssl, TesselWireCodec.EncodeError(new WireErrorMessage(WireErrorCode.BadFrame, "Expected ClientHello")), serverCt).ConfigureAwait(false);
                return;
            }

            ClientHelloMessage hello;
            try
            {
                hello = TesselWireCodec.DecodeClientHello(helloFrame.Value.Payload);
            }
            catch (CborFormatException ex)
            {
                await TrySendRawAsync(ssl, TesselWireCodec.EncodeError(new WireErrorMessage(WireErrorCode.BadFrame, ex.Message)), serverCt).ConfigureAwait(false);
                return;
            }

            if (hello.ProtocolVersion != TesselWireConstants.ProtocolVersion)
            {
                await TrySendRawAsync(ssl, TesselWireCodec.EncodeError(new WireErrorMessage(WireErrorCode.UnsupportedVersion, $"Unsupported protocol version {hello.ProtocolVersion}")), serverCt).ConfigureAwait(false);
                return;
            }

            int recentFailures = 0;
            if (_authFailures.TryGetValue(peerIp, out var failInfo))
            {
                if (DateTimeOffset.UtcNow - failInfo.LastUtc >= TimeSpan.FromSeconds(AuthThrottlePolicy.WindowSeconds))
                {
                    _authFailures.TryRemove(peerIp, out _);
                }
                else
                {
                    recentFailures = failInfo.Count;
                }
            }

            (int throttleDelayMs, bool isRateLimited) = AuthThrottlePolicy.Evaluate(recentFailures);
            if (throttleDelayMs > 0)
            {
                await Task.Delay(throttleDelayMs, serverCt).ConfigureAwait(false);
            }

            if (isRateLimited)
            {
                await TrySendRawAsync(ssl, TesselWireCodec.EncodeError(new WireErrorMessage(WireErrorCode.RateLimited, "Too many failed authentication attempts; try again later")), serverCt).ConfigureAwait(false);
                return;
            }

            if (!RemoteEndpointHelpers.FixedTimeTokenEquals(hello.Token, _identity.Token))
            {
                _authFailures.AddOrUpdate(peerIp, _ => (1, DateTimeOffset.UtcNow), (_, old) => (old.Count + 1, DateTimeOffset.UtcNow));
                await TrySendRawAsync(ssl, TesselWireCodec.EncodeError(new WireErrorMessage(WireErrorCode.AuthFailed, "Invalid pairing token")), serverCt).ConfigureAwait(false);
                return;
            }

            _authFailures.TryRemove(peerIp, out _);

            // Authenticated! Send initial ServerManifest + TelemetryTick immediately.
            using var connCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
            using var writeGate = new SemaphoreSlim(1, 1);

            SystemTelemetrySnapshot firstSnap = await SampleTelemetrySafeAsync(connCts.Token).ConfigureAwait(false);
            ServerManifestMessage manifest = ServerManifestMessage.FromSnapshot(
                _identity.AgentId,
                _identity.Hostname,
                _osKind,
                _osVersion,
                RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(),
                _agentVersion,
                firstSnap);

            if (!await WriteLockedAsync(ssl, writeGate, TesselWireCodec.EncodeServerManifest(manifest), connCts.Token).ConfigureAwait(false))
            {
                return;
            }

            if (!await WriteLockedAsync(ssl, writeGate, TesselWireCodec.EncodeTelemetryTick(TelemetryTickMessage.FromSnapshot(firstSnap)), connCts.Token).ConfigureAwait(false))
            {
                return;
            }

            int intervalMs = AppSettings.NormalizeSamplingIntervalMs(hello.IntervalMs);
            int subMode = 0; // 0=none, 1=all, 2=single
            int subPid = 0;
            ProcessMetricsSnapshot? lastSingle = null;

            // Background sender loop driven by cadence + demand-driven process subscription
            Task sendTask = Task.Run(async () =>
            {
                while (!connCts.IsCancellationRequested)
                {
                    int waitMs = Volatile.Read(ref intervalMs);
                    try
                    {
                        await Task.Delay(waitMs, connCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    try
                    {
                        SystemTelemetrySnapshot snap = await SampleTelemetrySafeAsync(connCts.Token).ConfigureAwait(false);
                        if (!await WriteLockedAsync(ssl, writeGate, TesselWireCodec.EncodeTelemetryTick(TelemetryTickMessage.FromSnapshot(snap)), connCts.Token).ConfigureAwait(false))
                        {
                            break;
                        }

                        int mode = Volatile.Read(ref subMode);
                        if (mode == (int)ProcessSubscriptionMode.All)
                        {
                            var list = await SampleProcessesSafeAsync(connCts.Token).ConfigureAwait(false);
                            byte[] frame = TesselWireCodec.EncodeProcessListTick(new ProcessListTickMessage(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), list));
                            if (!await WriteLockedAsync(ssl, writeGate, frame, connCts.Token).ConfigureAwait(false))
                            {
                                break;
                            }
                        }
                        else if (mode == (int)ProcessSubscriptionMode.Single)
                        {
                            int pid = Volatile.Read(ref subPid);
                            var single = await SampleSingleProcessSafeAsync(pid, lastSingle, connCts.Token).ConfigureAwait(false);
                            lastSingle = single;
                            byte[] frame = TesselWireCodec.EncodeSingleProcessTick(new SingleProcessTickMessage(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), single));
                            if (!await WriteLockedAsync(ssl, writeGate, frame, connCts.Token).ConfigureAwait(false))
                            {
                                break;
                            }
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            }, CancellationToken.None);

            // Reader loop for client control frames
            try
            {
                while (!connCts.IsCancellationRequested)
                {
                    var frame = await TesselWireCodec.ReadFrameAsync(ssl, connCts.Token).ConfigureAwait(false);
                    if (frame is null) break;

                    switch (frame.Value.MessageType)
                    {
                        case WireMessageType.SetCadence:
                        {
                            SetCadenceMessage sc = TesselWireCodec.DecodeSetCadence(frame.Value.Payload);
                            Volatile.Write(ref intervalMs, AppSettings.NormalizeSamplingIntervalMs(sc.IntervalMs));
                            break;
                        }
                        case WireMessageType.ProcessSubscribe:
                        {
                            ProcessSubscribeMessage sub = TesselWireCodec.DecodeProcessSubscribe(frame.Value.Payload);
                            lastSingle = null;
                            Volatile.Write(ref subPid, sub.Pid ?? 0);
                            Volatile.Write(ref subMode, (int)sub.Mode);

                            // Immediately deliver first process snapshot on subscribe
                            if (sub.Mode == ProcessSubscriptionMode.All)
                            {
                                var list = await SampleProcessesSafeAsync(connCts.Token).ConfigureAwait(false);
                                byte[] bytes = TesselWireCodec.EncodeProcessListTick(new ProcessListTickMessage(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), list));
                                await WriteLockedAsync(ssl, writeGate, bytes, connCts.Token).ConfigureAwait(false);
                            }
                            else if (sub.Mode == ProcessSubscriptionMode.Single && sub.Pid is int targetPid)
                            {
                                var single = await SampleSingleProcessSafeAsync(targetPid, null, connCts.Token).ConfigureAwait(false);
                                lastSingle = single;
                                byte[] bytes = TesselWireCodec.EncodeSingleProcessTick(new SingleProcessTickMessage(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), single));
                                await WriteLockedAsync(ssl, writeGate, bytes, connCts.Token).ConfigureAwait(false);
                            }
                            break;
                        }
                        case WireMessageType.ProcessUnsubscribe:
                            Volatile.Write(ref subMode, 0);
                            lastSingle = null;
                            break;

                        case WireMessageType.Ping:
                        {
                            PingMessage ping = TesselWireCodec.DecodePing(frame.Value.Payload);
                            byte[] pong = TesselWireCodec.EncodePong(new PongMessage(ping.Seq, ping.SentUnixMs));
                            await WriteLockedAsync(ssl, writeGate, pong, connCts.Token).ConfigureAwait(false);
                            break;
                        }

                        default:
                        {
                            byte[] err = TesselWireCodec.EncodeError(new WireErrorMessage(
                                WireErrorCode.BadFrame,
                                $"Unsupported message type 0x{(byte)frame.Value.MessageType:X2}"));
                            await WriteLockedAsync(ssl, writeGate, err, connCts.Token).ConfigureAwait(false);
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Clean disconnect or protocol fault
            }
            finally
            {
                await connCts.CancelAsync().ConfigureAwait(false);
                try { await sendTask.ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
    }

    private async Task<SystemTelemetrySnapshot> SampleTelemetrySafeAsync(CancellationToken ct)
    {
        await _telemetryGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await _telemetryProvider.SampleAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _telemetryGate.Release();
        }
    }

    private async Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesSafeAsync(CancellationToken ct)
    {
        await _processGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await _processProvider.SampleProcessesAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _processGate.Release();
        }
    }

    private async Task<ProcessMetricsSnapshot?> SampleSingleProcessSafeAsync(int pid, ProcessMetricsSnapshot? lastKnown, CancellationToken ct)
    {
        await _processGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await _processProvider.SampleSingleProcessAsync(pid, lastKnown, ct).ConfigureAwait(false);
        }
        finally
        {
            _processGate.Release();
        }
    }

    private static async Task<bool> WriteLockedAsync(Stream stream, SemaphoreSlim gate, byte[] frameBytes, CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(frameBytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task TrySendRawAsync(Stream stream, byte[] frameBytes, CancellationToken ct)
    {
        try
        {
            await stream.WriteAsync(frameBytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            // Ignore write errors on error teardown
        }
    }
}

/// <summary>
/// Exception raised when a remote agent presents a certificate fingerprint that does not match the pinned TOFU digest.
/// </summary>
public sealed class CertificatePinMismatchException : Exception
{
    public CertificatePinMismatchException(string expected, string observed)
        : base($"Certificate fingerprint mismatch. Expected {expected}, observed {observed}.")
    {
        ExpectedFingerprint = expected;
        ObservedFingerprint = observed;
    }

    public string ExpectedFingerprint { get; }
    public string ObservedFingerprint { get; }
}

/// <summary>
/// Exception raised when a remote agent rejects the supplied pairing token.
/// </summary>
public sealed class RemoteAuthenticationException : Exception
{
    public RemoteAuthenticationException(string message) : base(message) { }
}

/// <summary>
/// Persistent TLS 1.3 tessel-wire/1 client implementing leaf SHA-256 fingerprint pinning (TOFU),
/// constant-time token handshake, manifest+tick reassembly, demand-driven process subscriptions,
/// and periodic Ping/Pong RTT probes.
/// </summary>
public sealed class RemoteAgentClient : IRemoteAgentClient
{
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private TcpClient? _tcp;
    private SslStream? _ssl;
    private CancellationTokenSource? _sessionCts;
    private Task? _readTask;
    private Task? _pingTask;
    private ulong _pingSeq;

    public RemoteConnectionState State { get; private set; } = RemoteConnectionState.Disconnected;
    public ServerManifestMessage? Manifest { get; private set; }
    public int? LatencyMs { get; private set; }
    public string? LastError { get; private set; }

    public event EventHandler<RemoteConnectionState>? StateChanged;
    public event EventHandler<ServerManifestMessage>? ManifestReceived;
    public event EventHandler<SystemTelemetrySnapshot>? TelemetryReceived;
    public event EventHandler<IReadOnlyList<ProcessMetricsSnapshot>>? ProcessListReceived;
    public event EventHandler<ProcessMetricsSnapshot?>? SingleProcessReceived;
    public event EventHandler<int?>? LatencyUpdated;

    /// <summary>
    /// Performs a TLS handshake only (sending zero credentials) to observe the agent's leaf SHA-256 fingerprint for TOFU approval.
    /// </summary>
    public async Task<TlsProbeResult> ProbeCertificateAsync(string host, int port, CancellationToken ct = default)
    {
        using var tcp = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

        await tcp.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
        string? observedFp = null;

        await using var ssl = new SslStream(
            tcp.GetStream(),
            leaveInnerStreamOpen: false,
            (_, cert, _, _) =>
            {
                if (cert is null) return false;
                byte[] sha = SHA256.HashData(cert.GetRawCertData());
                observedFp = RemoteEndpointHelpers.FormatFingerprintSha256(sha);
                return true;
            });

        var opts = new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        };
        await ssl.AuthenticateAsClientAsync(opts, timeoutCts.Token).ConfigureAwait(false);

        if (string.IsNullOrEmpty(observedFp))
        {
            throw new AuthenticationException("Remote agent did not present a TLS certificate.");
        }

        return new TlsProbeResult(host, port, observedFp);
    }

    /// <summary>
    /// Connects over TLS 1.3 enforcing exact leaf SHA-256 pin match BEFORE transmitting the pairing token,
    /// awaits <see cref="ServerManifestMessage"/>, and begins background tick streaming.
    /// </summary>
    public async Task<ServerManifestMessage> ConnectAsync(
        SavedRemoteDevice device,
        string token,
        int intervalMs,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        await DisconnectAsync(ct).ConfigureAwait(false);

        string expectedFp = RemoteEndpointHelpers.NormalizeFingerprint(device.CertificateFingerprintSha256);
        if (string.IsNullOrEmpty(expectedFp))
        {
            SetState(RemoteConnectionState.CertificateMismatch, "Missing pinned certificate fingerprint.");
            throw new CertificatePinMismatchException("(empty)", "(unverified)");
        }

        SetState(RemoteConnectionState.Connecting, null);

        var tcp = new TcpClient { NoDelay = true };
        string? mismatchObserved = null;
        SslStream? ssl = null;

        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(TimeSpan.FromSeconds(10));

            await tcp.ConnectAsync(device.Host, device.Port, connectCts.Token).ConfigureAwait(false);

            ssl = new SslStream(
                tcp.GetStream(),
                leaveInnerStreamOpen: false,
                (_, cert, _, _) =>
                {
                    if (cert is null) return false;
                    string observed = RemoteEndpointHelpers.FormatFingerprintSha256(SHA256.HashData(cert.GetRawCertData()));
                    if (!string.Equals(observed, expectedFp, StringComparison.Ordinal))
                    {
                        mismatchObserved = observed;
                        return false;
                    }
                    return true;
                });

            var tlsOpts = new SslClientAuthenticationOptions
            {
                TargetHost = device.Host,
                EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            };

            try
            {
                await ssl.AuthenticateAsClientAsync(tlsOpts, connectCts.Token).ConfigureAwait(false);
            }
            catch (Exception) when (mismatchObserved is not null)
            {
                SetState(RemoteConnectionState.CertificateMismatch, $"Certificate fingerprint mismatch ({mismatchObserved[..Math.Min(17, mismatchObserved.Length)]}...).");
                throw new CertificatePinMismatchException(expectedFp, mismatchObserved);
            }

            // Pin verified -> safe to transmit ClientHello with pairing token
            byte[] helloBytes = TesselWireCodec.EncodeClientHello(new ClientHelloMessage(
                TesselWireConstants.ProtocolVersion,
                token,
                Environment.MachineName,
                AppSettings.NormalizeSamplingIntervalMs(intervalMs)));
            await ssl.WriteAsync(helloBytes, connectCts.Token).ConfigureAwait(false);
            await ssl.FlushAsync(connectCts.Token).ConfigureAwait(false);

            var firstFrame = await TesselWireCodec.ReadFrameAsync(ssl, connectCts.Token).ConfigureAwait(false)
                ?? throw new IOException("Agent closed connection before sending ServerManifest.");

            if (firstFrame.MessageType == WireMessageType.Error)
            {
                WireErrorMessage err = TesselWireCodec.DecodeError(firstFrame.Payload);
                if (err.Code == WireErrorCode.AuthFailed)
                {
                    SetState(RemoteConnectionState.AuthFailed, err.Message);
                    throw new RemoteAuthenticationException(err.Message);
                }
                throw new IOException($"Remote agent error ({err.Code}): {err.Message}");
            }

            if (firstFrame.MessageType != WireMessageType.ServerManifest)
            {
                throw new CborFormatException($"Expected ServerManifest, received {firstFrame.MessageType}.");
            }

            ServerManifestMessage manifest = TesselWireCodec.DecodeServerManifest(firstFrame.Payload);
            _tcp = tcp;
            _ssl = ssl;
            Manifest = manifest;
            SetState(RemoteConnectionState.Connected, null);
            ManifestReceived?.Invoke(this, manifest);

            _sessionCts = new CancellationTokenSource();
            _readTask = ReadLoopAsync(ssl, _sessionCts.Token);
            _pingTask = PingLoopAsync(ssl, _sessionCts.Token);
            return manifest;
        }
        catch
        {
            if (ssl is not null) await ssl.DisposeAsync().ConfigureAwait(false);
            tcp.Dispose();
            if (State == RemoteConnectionState.Connecting)
            {
                SetState(RemoteConnectionState.Reconnecting, "Connection failed");
            }
            throw;
        }
    }

    public Task SetCadenceAsync(int intervalMs, CancellationToken ct = default) =>
        SendFrameAsync(TesselWireCodec.EncodeSetCadence(new SetCadenceMessage(intervalMs)), ct);

    public Task SubscribeProcessesAsync(ProcessSubscriptionMode mode, int? pid = null, CancellationToken ct = default) =>
        SendFrameAsync(TesselWireCodec.EncodeProcessSubscribe(new ProcessSubscribeMessage(mode, pid)), ct);

    public Task UnsubscribeProcessesAsync(CancellationToken ct = default) =>
        SendFrameAsync(TesselWireCodec.EncodeProcessUnsubscribe(), ct);

    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        CancellationTokenSource? cts = _sessionCts;
        _sessionCts = null;
        if (cts is not null)
        {
            try { await cts.CancelAsync().ConfigureAwait(false); } catch { /* ignore */ }
        }

        if (_ssl is not null)
        {
            try { await _ssl.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            _ssl = null;
        }

        _tcp?.Dispose();
        _tcp = null;

        if (_readTask is not null)
        {
            try { await _readTask.ConfigureAwait(false); } catch { /* ignore */ }
            _readTask = null;
        }
        if (_pingTask is not null)
        {
            try { await _pingTask.ConfigureAwait(false); } catch { /* ignore */ }
            _pingTask = null;
        }

        cts?.Dispose();
        LatencyMs = null;
        LatencyUpdated?.Invoke(this, null);
        SetState(RemoteConnectionState.Disconnected, null);
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        _writeGate.Dispose();
    }

    private async Task SendFrameAsync(byte[] frameBytes, CancellationToken ct)
    {
        SslStream? ssl = _ssl;
        if (ssl is null || State != RemoteConnectionState.Connected) return;

        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_ssl is not null)
            {
                await _ssl.WriteAsync(frameBytes, ct).ConfigureAwait(false);
                await _ssl.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task ReadLoopAsync(SslStream ssl, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var frame = await TesselWireCodec.ReadFrameAsync(ssl, ct).ConfigureAwait(false);
                if (frame is null) break;

                switch (frame.Value.MessageType)
                {
                    case WireMessageType.ServerManifest:
                    {
                        ServerManifestMessage m = TesselWireCodec.DecodeServerManifest(frame.Value.Payload);
                        Manifest = m;
                        ManifestReceived?.Invoke(this, m);
                        break;
                    }
                    case WireMessageType.TelemetryTick:
                    {
                        if (Manifest is not null)
                        {
                            TelemetryTickMessage tick = TesselWireCodec.DecodeTelemetryTick(frame.Value.Payload);
                            SystemTelemetrySnapshot snap = RemoteSnapshotReassembler.Reassemble(Manifest, tick);
                            TelemetryReceived?.Invoke(this, snap);
                        }
                        break;
                    }
                    case WireMessageType.ProcessListTick:
                    {
                        ProcessListTickMessage list = TesselWireCodec.DecodeProcessListTick(frame.Value.Payload);
                        ProcessListReceived?.Invoke(this, list.Processes);
                        break;
                    }
                    case WireMessageType.SingleProcessTick:
                    {
                        SingleProcessTickMessage single = TesselWireCodec.DecodeSingleProcessTick(frame.Value.Payload);
                        SingleProcessReceived?.Invoke(this, single.Process);
                        break;
                    }
                    case WireMessageType.Pong:
                    {
                        PongMessage pong = TesselWireCodec.DecodePong(frame.Value.Payload);
                        int rtt = (int)Math.Clamp(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - pong.SentUnixMs, 0, 60_000);
                        LatencyMs = rtt;
                        LatencyUpdated?.Invoke(this, rtt);
                        break;
                    }
                    case WireMessageType.Error:
                    {
                        WireErrorMessage err = TesselWireCodec.DecodeError(frame.Value.Payload);
                        LastError = err.Message;
                        if (err.Code == WireErrorCode.AuthFailed)
                        {
                            SetState(RemoteConnectionState.AuthFailed, err.Message);
                            return;
                        }
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }

        if (!ct.IsCancellationRequested && State == RemoteConnectionState.Connected)
        {
            LatencyMs = null;
            LatencyUpdated?.Invoke(this, null);
            SetState(RemoteConnectionState.Reconnecting, LastError ?? "Connection lost");
        }
    }

    private async Task PingLoopAsync(SslStream ssl, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                ulong seq = Interlocked.Increment(ref _pingSeq);
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await SendFrameAsync(TesselWireCodec.EncodePing(new PingMessage(seq, nowMs)), ct).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
        }
        catch
        {
            // Expected on disconnect/cancel
        }
    }

    private void SetState(RemoteConnectionState next, string? error)
    {
        LastError = error;
        if (State != next)
        {
            State = next;
            StateChanged?.Invoke(this, next);
        }
    }
}

/// <summary>
/// Default factory producing live TLS 1.3 <see cref="RemoteAgentClient"/> instances.
/// </summary>
public sealed class DefaultRemoteAgentClientFactory : IRemoteAgentClientFactory
{
    public IRemoteAgentClient CreateClient() => new RemoteAgentClient();
}

/// <summary>
/// Zero-dependency RFC 6762 UDP multicast mDNS helper for `_tessel._tcp.local.` announcement and LAN browsing.
/// Never transmits authentication tokens and degrades silently if multicast is unavailable.
/// </summary>
public static class MdnsPacketHelper
{
    public static readonly IPAddress MulticastAddress = IPAddress.Parse("224.0.0.251");
    public const int MulticastPort = 5353;

    public const string SshFullServiceName = "_ssh._tcp.local.";
    public const string SftpSshFullServiceName = "_sftp-ssh._tcp.local.";
    public const string WorkstationFullServiceName = "_workstation._tcp.local.";

    public static byte[] BuildQueryPacket(string serviceName = TesselWireConstants.MdnsFullServiceName)
    {
        using var ms = new MemoryStream(64);
        // Header: QD=1
        ms.Write([0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        WriteDnsName(ms, serviceName);
        ms.Write([0x00, 0x0C, 0x00, 0x01]); // TYPE PTR, CLASS IN
        return ms.ToArray();
    }

    public static byte[] BuildSshQueryPacket() => BuildQueryPacket(SshFullServiceName);
    public static byte[] BuildSftpSshQueryPacket() => BuildQueryPacket(SftpSshFullServiceName);
    public static byte[] BuildWorkstationQueryPacket() => BuildQueryPacket(WorkstationFullServiceName);

    public static byte[] BuildAnnouncementPacket(string agentId, string hostname, string osKind, string fingerprintPrefix, int port)
    {
        string safeHost = SanitizeLabel(hostname);
        string instance = $"{safeHost}.{TesselWireConstants.MdnsFullServiceName}";
        string hostFqdn = $"{safeHost}.local.";

        using var ms = new MemoryStream(256);
        ms.Write([0x00, 0x00, 0x84, 0x00, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00, 0x00]);

        // PTR
        WriteDnsName(ms, TesselWireConstants.MdnsFullServiceName);
        ms.Write([0x00, 0x0C, 0x00, 0x01, 0x00, 0x00, 0x00, 0x78]);
        using (var r = new MemoryStream())
        {
            WriteDnsName(r, instance);
            byte[] b = r.ToArray();
            ms.Write([(byte)(b.Length >> 8), (byte)(b.Length & 0xFF)]);
            ms.Write(b);
        }

        // SRV
        WriteDnsName(ms, instance);
        ms.Write([0x00, 0x21, 0x80, 0x01, 0x00, 0x00, 0x00, 0x78]);
        using (var r = new MemoryStream())
        {
            r.Write([0x00, 0x00, 0x00, 0x00, (byte)(port >> 8), (byte)(port & 0xFF)]);
            WriteDnsName(r, hostFqdn);
            byte[] b = r.ToArray();
            ms.Write([(byte)(b.Length >> 8), (byte)(b.Length & 0xFF)]);
            ms.Write(b);
        }

        // TXT (strictly non-secret metadata only)
        WriteDnsName(ms, instance);
        ms.Write([0x00, 0x10, 0x80, 0x01, 0x00, 0x00, 0x00, 0x78]);
        string[] entries = [$"v=1", $"os={osKind}", $"id={agentId}", $"fp={fingerprintPrefix}", $"host={hostname}"];
        using (var r = new MemoryStream())
        {
            foreach (string item in entries)
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(item);
                int len = Math.Min(255, utf8.Length);
                r.WriteByte((byte)len);
                r.Write(utf8, 0, len);
            }
            byte[] b = r.ToArray();
            ms.Write([(byte)(b.Length >> 8), (byte)(b.Length & 0xFF)]);
            ms.Write(b);
        }

        return ms.ToArray();
    }

    public static DiscoveredAgent? TryParseAnnouncement(ReadOnlySpan<byte> packet, IPAddress sourceIp)
    {
        if (packet.Length < 12 || (packet[2] & 0x80) == 0) return null;
        int qd = (packet[4] << 8) | packet[5];
        int an = (packet[6] << 8) | packet[7];
        int ns = (packet[8] << 8) | packet[9];
        int ar = (packet[10] << 8) | packet[11];
        int totalRecords = an + ns + ar;
        if (totalRecords == 0) return null;

        int offset = 12;
        for (int i = 0; i < qd; i++)
        {
            if (!SkipDnsName(packet, ref offset) || offset + 4 > packet.Length) return null;
            offset += 4;
        }

        bool sawTessel = false;
        int port = TesselWireConstants.DefaultPort;
        var txt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < totalRecords; i++)
        {
            string? name = ReadDnsName(packet, ref offset, depth: 0);
            if (name is null || offset + 10 > packet.Length) break;
            ushort rtype = (ushort)((packet[offset] << 8) | packet[offset + 1]);
            ushort rdlen = (ushort)((packet[offset + 8] << 8) | packet[offset + 9]);
            offset += 10;
            if (offset + rdlen > packet.Length) break;

            if (name.Contains("_tessel._tcp", StringComparison.OrdinalIgnoreCase))
            {
                sawTessel = true;
            }

            if (rtype == 33 && rdlen >= 6 && name.Contains("_tessel._tcp", StringComparison.OrdinalIgnoreCase))
            {
                port = (packet[offset + 4] << 8) | packet[offset + 5];
            }
            else if (rtype == 16 && name.Contains("_tessel._tcp", StringComparison.OrdinalIgnoreCase))
            {
                int pos = offset;
                int end = offset + rdlen;
                while (pos < end)
                {
                    int len = packet[pos++];
                    if (pos + len > end) break;
                    string entry = Encoding.UTF8.GetString(packet.Slice(pos, len));
                    pos += len;
                    int eq = entry.IndexOf('=');
                    if (eq > 0)
                    {
                        txt[entry[..eq]] = entry[(eq + 1)..];
                    }
                }
            }

            offset += rdlen;
        }

        if (!sawTessel || !txt.TryGetValue("id", out string? id) || string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        string host = sourceIp.ToString();
        string display = txt.TryGetValue("host", out string? h) && !string.IsNullOrWhiteSpace(h) ? h : host;
        string os = txt.TryGetValue("os", out string? o) && !string.IsNullOrWhiteSpace(o) ? o : "unknown";
        string fp = txt.TryGetValue("fp", out string? f) ? f : string.Empty;
        return new DiscoveredAgent(id, display, host, port is >= 1 and <= 65535 ? port : TesselWireConstants.DefaultPort, os, fp);
    }

    /// <summary>
    /// Parses an RFC 6762 mDNS response advertising `_ssh._tcp.local.` or `_sftp-ssh._tcp.local.`
    /// into a bare LAN host eligible for one-click SSH agent installation.
    /// </summary>
    public static DiscoveredLanHost? TryParseSshAnnouncement(ReadOnlySpan<byte> packet, IPAddress sourceIp)
    {
        if (packet.Length < 12 || (packet[2] & 0x80) == 0) return null;
        int qd = (packet[4] << 8) | packet[5];
        int totalRecords = ((packet[6] << 8) | packet[7]) + ((packet[8] << 8) | packet[9]) + ((packet[10] << 8) | packet[11]);
        if (totalRecords == 0) return null;

        int offset = 12;
        for (int i = 0; i < qd; i++)
        {
            if (!SkipDnsName(packet, ref offset) || offset + 4 > packet.Length) return null;
            offset += 4;
        }

        bool sawSsh = false;
        int sshPort = 22;
        string? instanceName = null;

        for (int i = 0; i < totalRecords; i++)
        {
            string? name = ReadDnsName(packet, ref offset, depth: 0);
            if (name is null || offset + 10 > packet.Length) break;
            ushort rtype = (ushort)((packet[offset] << 8) | packet[offset + 1]);
            ushort rdlen = (ushort)((packet[offset + 8] << 8) | packet[offset + 9]);
            offset += 10;
            if (offset + rdlen > packet.Length) break;

            bool isSshRecord = name.Contains("_ssh._tcp", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("_sftp-ssh._tcp", StringComparison.OrdinalIgnoreCase);

            if (isSshRecord)
            {
                sawSsh = true;
                string? extracted = ExtractServiceInstance(name, "._ssh._tcp") ??
                                    ExtractServiceInstance(name, "._sftp-ssh._tcp");
                if (!string.IsNullOrWhiteSpace(extracted) && string.IsNullOrWhiteSpace(instanceName))
                {
                    instanceName = extracted;
                }
            }

            if (rtype == 33 && rdlen >= 6 && isSshRecord)
            {
                int parsedPort = (packet[offset + 4] << 8) | packet[offset + 5];
                if (parsedPort is >= 1 and <= 65535) sshPort = parsedPort;
            }
            else if (rtype == 12 &&
                     (name.Equals("_ssh._tcp.local", StringComparison.OrdinalIgnoreCase) ||
                      name.Equals("_sftp-ssh._tcp.local", StringComparison.OrdinalIgnoreCase)))
            {
                int ptrOffset = offset;
                string? target = ReadDnsName(packet, ref ptrOffset, depth: 0);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    sawSsh = true;
                    string? extracted = ExtractServiceInstance(target, "._ssh._tcp") ??
                                        ExtractServiceInstance(target, "._sftp-ssh._tcp");
                    if (!string.IsNullOrWhiteSpace(extracted)) instanceName = extracted;
                }
            }

            offset += rdlen;
        }

        if (!sawSsh) return null;

        string ipStr = sourceIp.ToString();
        string display = string.IsNullOrWhiteSpace(instanceName) ? ipStr : instanceName.Trim();
        return new DiscoveredLanHost(display, ipStr, sshPort, "SSH", SshUsername: null, Source: "mDNS");
    }

    /// <summary>
    /// Parses an RFC 6762 mDNS response advertising `_workstation._tcp.local.` (Linux Avahi default)
    /// into a candidate `(Hostname, Host)` pair verified on TCP port 22 during on-demand probing.
    /// </summary>
    public static (string Hostname, string Host)? TryParseWorkstationAnnouncement(ReadOnlySpan<byte> packet, IPAddress sourceIp)
    {
        if (packet.Length < 12 || (packet[2] & 0x80) == 0) return null;
        int qd = (packet[4] << 8) | packet[5];
        int totalRecords = ((packet[6] << 8) | packet[7]) + ((packet[8] << 8) | packet[9]) + ((packet[10] << 8) | packet[11]);
        if (totalRecords == 0) return null;

        int offset = 12;
        for (int i = 0; i < qd; i++)
        {
            if (!SkipDnsName(packet, ref offset) || offset + 4 > packet.Length) return null;
            offset += 4;
        }

        bool sawWorkstation = false;
        string? rawName = null;

        for (int i = 0; i < totalRecords; i++)
        {
            string? name = ReadDnsName(packet, ref offset, depth: 0);
            if (name is null || offset + 10 > packet.Length) break;
            ushort rtype = (ushort)((packet[offset] << 8) | packet[offset + 1]);
            ushort rdlen = (ushort)((packet[offset + 8] << 8) | packet[offset + 9]);
            offset += 10;
            if (offset + rdlen > packet.Length) break;

            if (name.Contains("_workstation._tcp", StringComparison.OrdinalIgnoreCase))
            {
                sawWorkstation = true;
                string? extracted = ExtractServiceInstance(name, "._workstation._tcp");
                if (!string.IsNullOrWhiteSpace(extracted) && string.IsNullOrWhiteSpace(rawName))
                {
                    rawName = extracted;
                }
            }

            if (rtype == 12 && name.Equals("_workstation._tcp.local", StringComparison.OrdinalIgnoreCase))
            {
                int ptrOffset = offset;
                string? target = ReadDnsName(packet, ref ptrOffset, depth: 0);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    sawWorkstation = true;
                    string? extracted = ExtractServiceInstance(target, "._workstation._tcp");
                    if (!string.IsNullOrWhiteSpace(extracted)) rawName = extracted;
                }
            }

            offset += rdlen;
        }

        if (!sawWorkstation) return null;

        string ipStr = sourceIp.ToString();
        string cleaned = NetworkDiscoveryHelpers.CleanWorkstationName(rawName);
        return (string.IsNullOrWhiteSpace(cleaned) ? ipStr : cleaned, ipStr);
    }

    private static string? ExtractServiceInstance(string dnsName, string serviceSuffix)
    {
        int dotIdx = dnsName.IndexOf(serviceSuffix, StringComparison.OrdinalIgnoreCase);
        return dotIdx > 0 ? dnsName[..dotIdx] : null;
    }

    private static void WriteDnsName(Stream ms, string fqdn)
    {
        foreach (string label in fqdn.TrimEnd('.').Split('.'))
        {
            if (label.Length == 0) continue;
            byte[] b = Encoding.UTF8.GetBytes(label);
            int len = Math.Min(63, b.Length);
            ms.WriteByte((byte)len);
            ms.Write(b, 0, len);
        }
        ms.WriteByte(0);
    }

    private static string SanitizeLabel(string raw)
    {
        string clean = new string(raw.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').Take(48).ToArray());
        return clean.Length > 0 ? clean : "tessel-node";
    }

    private static bool SkipDnsName(ReadOnlySpan<byte> pkt, ref int offset)
    {
        while (offset < pkt.Length)
        {
            byte len = pkt[offset++];
            if (len == 0) return true;
            if ((len & 0xC0) == 0xC0)
            {
                if (offset >= pkt.Length) return false;
                offset++;
                return true;
            }
            offset += len;
        }
        return false;
    }

    private static string? ReadDnsName(ReadOnlySpan<byte> pkt, ref int offset, int depth)
    {
        if (depth > 8) return null;
        var sb = new StringBuilder();
        while (offset < pkt.Length)
        {
            byte len = pkt[offset++];
            if (len == 0) return sb.ToString();
            if ((len & 0xC0) == 0xC0)
            {
                if (offset >= pkt.Length) return null;
                int ptr = ((len & 0x3F) << 8) | pkt[offset++];
                if (ptr >= pkt.Length) return null;
                string? suffix = ReadDnsName(pkt, ref ptr, depth + 1);
                if (suffix is null) return null;
                if (sb.Length > 0 && suffix.Length > 0) sb.Append('.');
                sb.Append(suffix);
                return sb.ToString();
            }
            if (offset + len > pkt.Length) return null;
            if (sb.Length > 0) sb.Append('.');
            sb.Append(Encoding.UTF8.GetString(pkt.Slice(offset, len)));
            offset += len;
        }
        return null;
    }
}

/// <summary>
/// Layered network discovery service combining:
/// 1) Local `~/.ssh/config` non-wildcard host ingestion,
/// 2) Multi-interface UDP multicast mDNS (`_tessel._tcp`, `_ssh._tcp`, `_sftp-ssh._tcp`, `_workstation._tcp`), and
/// 3) On-demand bounded TCP `22` (1-line SSH banner OS hint) and `7483` (TLS CN check) probing of ARP/mDNS candidates
///    or explicit user-triggered `/24` LAN sweeps.
/// </summary>
public sealed class UdpMdnsDiscoveryService : IDeviceDiscoveryService
{
    private const int MaxProbeConcurrency = 48;
    private const int ConnectTimeoutMs = 350;
    private const int BannerReadTimeoutMs = 300;
    private const int TlsProbeTimeoutMs = 1500;

    private readonly string _sshConfigPath;
    private readonly bool _enableArpLookup;
    private readonly Func<CancellationToken, Task<IReadOnlyList<(string Host, int SshPort, int AgentPort, string? NameHint)>>>? _extraCandidatesProvider;

    private readonly ConcurrentDictionary<string, (DiscoveredAgent Agent, DateTimeOffset LastSeenUtc)> _mdnsAgents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (DiscoveredAgent Agent, DateTimeOffset LastSeenUtc)> _probedAgents = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (DiscoveredLanHost Host, DateTimeOffset LastSeenUtc)> _mdnsLanHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (string Hostname, DateTimeOffset LastSeenUtc)> _workstationCandidates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (DiscoveredLanHost Host, DateTimeOffset LastSeenUtc)> _probedLanHosts = new(StringComparer.OrdinalIgnoreCase);

    private volatile IReadOnlyList<DiscoveredLanHost> _sshConfigHosts = Array.Empty<DiscoveredLanHost>();
    private readonly object _scanLock = new();
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _activeScanCts;
    private Task? _listenTask;
    private int _queryNowRequested;
    private long _scanGeneration;
    private volatile bool _isScanning;
    private volatile string? _scanStatusText;

    public UdpMdnsDiscoveryService()
        : this(sshConfigPath: null, enableArpLookup: true, extraCandidatesProvider: null)
    {
    }

    public UdpMdnsDiscoveryService(
        string? sshConfigPath,
        bool enableArpLookup = true,
        Func<CancellationToken, Task<IReadOnlyList<(string Host, int SshPort, int AgentPort, string? NameHint)>>>? extraCandidatesProvider = null)
    {
        _sshConfigPath = !string.IsNullOrWhiteSpace(sshConfigPath)
            ? sshConfigPath
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");
        _enableArpLookup = enableArpLookup;
        _extraCandidatesProvider = extraCandidatesProvider;
    }

    public IReadOnlyList<DiscoveredAgent> DiscoveredAgents
    {
        get
        {
            DateTimeOffset cutoff = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(3);
            var activeMdns = _mdnsAgents.Values
                .Where(v => v.LastSeenUtc >= cutoff)
                .Select(v => v.Agent)
                .ToList();

            var mdnsEndpoints = new HashSet<string>(
                activeMdns.Select(a => $"{a.Host}:{a.Port}"),
                StringComparer.OrdinalIgnoreCase);
            var mdnsFingerprints = new HashSet<string>(
                activeMdns.Where(a => !string.IsNullOrWhiteSpace(a.FingerprintPrefix)).Select(a => a.FingerprintPrefix),
                StringComparer.OrdinalIgnoreCase);

            foreach (var entry in _probedAgents.Values)
            {
                if (entry.LastSeenUtc < cutoff) continue;
                DiscoveredAgent agent = entry.Agent;
                if (mdnsEndpoints.Contains($"{agent.Host}:{agent.Port}")) continue;
                if (!string.IsNullOrWhiteSpace(agent.FingerprintPrefix) && mdnsFingerprints.Contains(agent.FingerprintPrefix)) continue;
                activeMdns.Add(agent);
            }

            return activeMdns
                .OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.Host, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public IReadOnlyList<DiscoveredLanHost> DiscoveredLanHosts
    {
        get
        {
            DateTimeOffset cutoff = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(5);
            var all = new List<DiscoveredLanHost>(_sshConfigHosts);
            all.AddRange(_mdnsLanHosts.Values.Where(v => v.LastSeenUtc >= cutoff).Select(v => v.Host));
            all.AddRange(_probedLanHosts.Values.Where(v => v.LastSeenUtc >= cutoff).Select(v => v.Host));
            return LanHostMerger.Merge(all);
        }
    }

    public bool IsScanning => _isScanning;
    public string? ScanStatusText => _scanStatusText;

    public event EventHandler? DiscoveredAgentsChanged;

    public void Start()
    {
        ReloadSshConfig();
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        _listenTask = Task.Run(() => BrowseLoopAsync(_cts.Token), CancellationToken.None);
    }

    public void Stop()
    {
        CancellationTokenSource? cts = _cts;
        _cts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }

        lock (_scanLock)
        {
            if (_activeScanCts is not null)
            {
                try { _activeScanCts.Cancel(); } catch { /* ignore */ }
                _activeScanCts = null;
            }
            Interlocked.Increment(ref _scanGeneration);
            _isScanning = false;
            _scanStatusText = null;
        }
    }

    public void Dispose() => Stop();

    /// <summary>
    /// Reloads `~/.ssh/config`, triggers an immediate mDNS query burst, and runs bounded on-demand TCP `22`/`7483`
    /// probing across ARP/mDNS candidates (and local `/24` subnets only when <paramref name="fullSubnetScan"/> is true).
    /// </summary>
    public async Task RefreshDiscoveryAsync(bool fullSubnetScan = false, CancellationToken ct = default)
    {
        long myGen;
        CancellationTokenSource? priorCts;
        CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        lock (_scanLock)
        {
            priorCts = _activeScanCts;
            _activeScanCts = linkedCts;
            myGen = Interlocked.Increment(ref _scanGeneration);
            _isScanning = true;
            _scanStatusText = fullSubnetScan ? "Scanning local network..." : "Checking nearby devices...";
        }

        // Cancel any prior in-flight scan without disposing it; each call disposes its own CTS after its workers settle
        if (priorCts is not null)
        {
            try { priorCts.Cancel(); } catch { /* ignore */ }
        }

        CancellationToken scanCt = linkedCts.Token;
        List<Task>? probeTasks = null;

        try
        {
            // Layer 1: Reload ~/.ssh/config immediately (0ms, zero network traffic)
            ReloadSshConfig();
            Interlocked.Exchange(ref _queryNowRequested, 1);
            RaiseChanged();

            // Layer 3: Build deduplicated probe targets
            var localIps = GetLocalIpv4AddressSet();
            var targets = new Dictionary<string, (string Host, int SshPort, int AgentPort, string? NameHint)>(StringComparer.OrdinalIgnoreCase);

            void AddTarget(string host, int sshPort, int agentPort, string? nameHint)
            {
                if (string.IsNullOrWhiteSpace(host)) return;
                string trimmed = host.Trim();
                if (localIps.Contains(trimmed)) return;
                string key = $"{trimmed}:{sshPort}:{agentPort}";
                if (!targets.TryGetValue(key, out var existing))
                {
                    targets[key] = (trimmed, sshPort, agentPort, nameHint);
                }
                else if (string.IsNullOrWhiteSpace(existing.NameHint) && !string.IsNullOrWhiteSpace(nameHint))
                {
                    targets[key] = (trimmed, sshPort, agentPort, nameHint);
                }
            }

            foreach (DiscoveredLanHost cfgHost in _sshConfigHosts)
            {
                AddTarget(cfgHost.Host, cfgHost.SshPort, TesselWireConstants.DefaultPort, cfgHost.Hostname);
            }

            DateTimeOffset wsCutoff = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(5);
            foreach (var ws in _workstationCandidates)
            {
                if (ws.Value.LastSeenUtc >= wsCutoff)
                {
                    AddTarget(ws.Key, 22, TesselWireConstants.DefaultPort, ws.Value.Hostname);
                }
            }

            if (_enableArpLookup)
            {
                IReadOnlyList<string> arpIps = await ReadArpNeighborsAsync(scanCt).ConfigureAwait(false);
                foreach (string ip in arpIps)
                {
                    string? wsName = _workstationCandidates.TryGetValue(ip, out var ws) ? ws.Hostname : null;
                    AddTarget(ip, 22, TesselWireConstants.DefaultPort, wsName);
                }
            }

            if (fullSubnetScan)
            {
                foreach ((IPAddress Address, IPAddress Mask) nic in GetActiveLanIpv4Interfaces())
                {
                    foreach (string ip in LanSubnetEnumerator.EnumerateScanTargets(nic.Address.ToString(), nic.Mask.ToString(), maxHosts: 254))
                    {
                        string? wsName = _workstationCandidates.TryGetValue(ip, out var ws) ? ws.Hostname : null;
                        AddTarget(ip, 22, TesselWireConstants.DefaultPort, wsName);
                    }
                }
            }

            if (_extraCandidatesProvider is not null)
            {
                IReadOnlyList<(string Host, int SshPort, int AgentPort, string? NameHint)> extras =
                    await _extraCandidatesProvider(scanCt).ConfigureAwait(false);
                foreach (var ex in extras)
                {
                    if (!string.IsNullOrWhiteSpace(ex.Host))
                    {
                        string key = $"{ex.Host.Trim()}:{ex.SshPort}:{ex.AgentPort}";
                        targets[key] = (ex.Host.Trim(), ex.SshPort, ex.AgentPort, ex.NameHint);
                    }
                }
            }

            if (targets.Count == 0 || scanCt.IsCancellationRequested)
            {
                return;
            }

            // Probe all candidates concurrently with strict concurrency cap
            using var sem = new SemaphoreSlim(MaxProbeConcurrency, MaxProbeConcurrency);
            probeTasks = new List<Task>(targets.Count);
            foreach (var target in targets.Values)
            {
                probeTasks.Add(Task.Run(async () =>
                {
                    bool acquired = false;
                    try
                    {
                        await sem.WaitAsync(scanCt).ConfigureAwait(false);
                        acquired = true;
                        await ProbeCandidateAsync(target.Host, target.SshPort, target.AgentPort, target.NameHint, scanCt).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Cancelled cleanly by a newer scan or shutdown
                    }
                    finally
                    {
                        if (acquired) sem.Release();
                    }
                }, CancellationToken.None));
            }

            await Task.WhenAll(probeTasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled cleanly by a newer scan or shutdown
        }
        catch
        {
            // Non-fatal: degrade silently if OS network probing is restricted
        }
        finally
        {
            if (probeTasks is not null)
            {
                try { await Task.WhenAll(probeTasks).ConfigureAwait(false); } catch { /* ignore */ }
            }

            bool shouldNotify = false;
            lock (_scanLock)
            {
                if (ReferenceEquals(_activeScanCts, linkedCts))
                {
                    _activeScanCts = null;
                }
                if (Interlocked.Read(ref _scanGeneration) == myGen)
                {
                    _isScanning = false;
                    _scanStatusText = null;
                    shouldNotify = true;
                }
            }

            linkedCts.Dispose();

            if (shouldNotify)
            {
                RaiseChanged();
            }
        }
    }

    private void ReloadSshConfig()
    {
        try
        {
            if (!File.Exists(_sshConfigPath))
            {
                _sshConfigHosts = Array.Empty<DiscoveredLanHost>();
                return;
            }

            string content = File.ReadAllText(_sshConfigPath);
            IReadOnlyList<SshConfigEntry> parsed = SshConfigParser.Parse(content);
            _sshConfigHosts = parsed
                .Select(e => new DiscoveredLanHost(
                    Hostname: e.DisplayName,
                    Host: e.Host,
                    SshPort: e.Port,
                    OsHint: "SSH",
                    SshUsername: e.Username,
                    Source: "SSH Config",
                    Aliases: e.Aliases))
                .ToArray();
        }
        catch
        {
            // Missing or unreadable ~/.ssh/config is non-fatal
        }
    }

    private async Task ProbeCandidateAsync(string host, int sshPort, int agentPort, string? nameHint, CancellationToken ct)
    {
        bool changed = false;

        if (sshPort is >= 1 and <= 65535)
        {
            string? osHint = await ProbeSshBannerAsync(host, sshPort, ct).ConfigureAwait(false);
            if (osHint is not null)
            {
                string displayName = !string.IsNullOrWhiteSpace(nameHint) ? nameHint : host;
                var lanHost = new DiscoveredLanHost(
                    Hostname: displayName,
                    Host: host,
                    SshPort: sshPort,
                    OsHint: osHint,
                    SshUsername: null,
                    Source: "LAN",
                    Aliases: !string.IsNullOrWhiteSpace(nameHint) ? [nameHint] : null);
                _probedLanHosts[$"{host}:{sshPort}"] = (lanHost, DateTimeOffset.UtcNow);
                changed = true;
            }
        }

        if (agentPort is >= 1 and <= 65535 && !HasFreshMdnsAgent(host, agentPort))
        {
            DiscoveredAgent? agent = await ProbeTesselAgentAsync(host, agentPort, ct).ConfigureAwait(false);
            if (agent is not null)
            {
                _probedAgents[$"{host}:{agentPort}"] = (agent, DateTimeOffset.UtcNow);
                changed = true;
            }
        }

        if (changed)
        {
            RaiseChanged();
        }
    }

    private bool HasFreshMdnsAgent(string host, int port)
    {
        DateTimeOffset cutoff = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(3);
        foreach (var entry in _mdnsAgents.Values)
        {
            if (entry.LastSeenUtc >= cutoff &&
                entry.Agent.Port == port &&
                string.Equals(entry.Agent.Host, host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Opens a read-only TCP connection to the SSH port, reads at most 256 bytes of the initial unauthenticated
    /// `SSH-2.0-...` banner, closes immediately, and returns the inferred OS hint (`null` if unreachable or non-SSH).
    /// </summary>
    private static async Task<string?> ProbeSshBannerAsync(string host, int port, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return null;

        using var tcp = new TcpClient();
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(ConnectTimeoutMs);
            await tcp.ConnectAsync(host, port, connectCts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }

        // Read the 1-line unauthenticated server identification string (<= 256 bytes)
        try
        {
            NetworkStream stream = tcp.GetStream();
            byte[] buf = new byte[256];
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(BannerReadTimeoutMs);

            int total = 0;
            while (total < buf.Length)
            {
                int n = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total), readCts.Token).ConfigureAwait(false);
                if (n == 0) break;
                total += n;
                if (Array.IndexOf(buf, (byte)'\n', 0, total) >= 0) break;
            }

            if (total > 0)
            {
                string line = Encoding.ASCII.GetString(buf, 0, total).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                if (!line.StartsWith("SSH-", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
                return SshBannerClassifier.ClassifyOsHint(line);
            }

            // TCP connected cleanly on standard SSH port but banner timed out slowly -> surface as generic SSH
            return "SSH";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return "SSH";
        }
        catch
        {
            return "SSH";
        }
    }

    /// <summary>
    /// Performs a read-only TCP + unauthenticated TLS leaf inspection on port `7483` to detect running
    /// Tessel agents even when LAN mDNS is blocked, requiring `CN=Tessel Agent (&lt;hostname&gt;)` to prevent false positives.
    /// </summary>
    private static async Task<DiscoveredAgent?> ProbeTesselAgentAsync(string host, int port, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return null;

        using var tcp = new TcpClient();
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectCts.CancelAfter(ConnectTimeoutMs);
            await tcp.ConnectAsync(host, port, connectCts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }

        try
        {
            using var tlsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            tlsCts.CancelAfter(TlsProbeTimeoutMs);

            string? observedSubject = null;
            string? observedFpPrefix = null;

            await using var ssl = new SslStream(
                tcp.GetStream(),
                leaveInnerStreamOpen: false,
                (_, cert, _, _) =>
                {
                    if (cert is null) return false;
                    observedSubject = cert.Subject;
                    byte[] sha = SHA256.HashData(cert.GetRawCertData());
                    string fp = RemoteEndpointHelpers.FormatFingerprintSha256(sha);
                    observedFpPrefix = new string(fp.Where(c => c != ':').Take(16).ToArray());
                    return true;
                });

            var opts = new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            };
            await ssl.AuthenticateAsClientAsync(opts, tlsCts.Token).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(observedFpPrefix) ||
                !NetworkDiscoveryHelpers.TryExtractTesselAgentSubjectHostname(observedSubject, out string agentHost))
            {
                return null;
            }

            return new DiscoveredAgent(
                AgentId: $"probed-{observedFpPrefix.ToLowerInvariant()}",
                DisplayName: agentHost,
                Host: host,
                Port: port,
                OsKind: "remote",
                FingerprintPrefix: observedFpPrefix);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<string>> ReadArpNeighborsAsync(CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = OperatingSystem.IsWindows() ? "arp" : "/usr/sbin/arp",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(OperatingSystem.IsWindows() ? "-a" : "-an");

            using var proc = new Process { StartInfo = psi };
            proc.Start();
            Task<string> outTask = proc.StandardOutput.ReadToEndAsync(ct);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            string output = await outTask.ConfigureAwait(false);
            return ArpTableParser.ParseIpv4Neighbors(output);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static List<(IPAddress Address, IPAddress Mask)> GetActiveLanIpv4Interfaces()
    {
        var results = new List<(IPAddress, IPAddress)>();
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                IPInterfaceProperties props = nic.GetIPProperties();
                foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork || uni.IPv4Mask is null)
                    {
                        continue;
                    }

                    byte[] b = uni.Address.GetAddressBytes();
                    if (b.Length == 4 && NetworkDiscoveryHelpers.IsRoutableLanUnicastIpv4(b[0], b[1], b[3]))
                    {
                        results.Add((uni.Address, uni.IPv4Mask));
                    }
                }
            }
        }
        catch
        {
            // Ignore interface enumeration failures
        }
        return results;
    }

    private static HashSet<string> GetLocalIpv4AddressSet()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "127.0.0.1", "localhost" };
        foreach ((IPAddress Address, _) in GetActiveLanIpv4Interfaces())
        {
            set.Add(Address.ToString());
        }
        return set;
    }

    private async Task BrowseLoopAsync(CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, MdnsPacketHelper.MulticastPort));

            // Join multicast on every active LAN IPv4 interface so multi-homed hosts don't miss LAN traffic
            var activeNics = GetActiveLanIpv4Interfaces();
            int joinedCount = 0;
            foreach ((IPAddress addr, _) in activeNics)
            {
                try
                {
                    udp.JoinMulticastGroup(MdnsPacketHelper.MulticastAddress, addr);
                    joinedCount++;
                }
                catch
                {
                    // Per-NIC multicast join may fail on virtual/VPN adapters; continue to remaining NICs
                }
            }

            if (joinedCount == 0)
            {
                udp.JoinMulticastGroup(MdnsPacketHelper.MulticastAddress);
            }

            byte[][] queries =
            [
                MdnsPacketHelper.BuildQueryPacket(),
                MdnsPacketHelper.BuildSshQueryPacket(),
                MdnsPacketHelper.BuildSftpSshQueryPacket(),
                MdnsPacketHelper.BuildWorkstationQueryPacket()
            ];
            var mcastEndpoint = new IPEndPoint(MdnsPacketHelper.MulticastAddress, MdnsPacketHelper.MulticastPort);

            await SendQueriesAcrossInterfacesAsync(udp, activeNics, queries, mcastEndpoint, ct).ConfigureAwait(false);
            DateTimeOffset lastQuery = DateTimeOffset.UtcNow;

            while (!ct.IsCancellationRequested)
            {
                // Re-query on decoupled wall-clock schedule or explicit refresh signal (never starved by chatty LANs)
                if (Interlocked.Exchange(ref _queryNowRequested, 0) != 0 ||
                    DateTimeOffset.UtcNow - lastQuery > TimeSpan.FromSeconds(20))
                {
                    activeNics = GetActiveLanIpv4Interfaces();
                    await SendQueriesAcrossInterfacesAsync(udp, activeNics, queries, mcastEndpoint, ct).ConfigureAwait(false);
                    lastQuery = DateTimeOffset.UtcNow;
                }

                using var recvCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                recvCts.CancelAfter(TimeSpan.FromSeconds(1));
                try
                {
                    UdpReceiveResult res = await udp.ReceiveAsync(recvCts.Token).ConfigureAwait(false);
                    DiscoveredAgent? agent = MdnsPacketHelper.TryParseAnnouncement(res.Buffer, res.RemoteEndPoint.Address);
                    if (agent is not null)
                    {
                        _mdnsAgents[agent.AgentId] = (agent, DateTimeOffset.UtcNow);
                        RaiseChanged();
                    }
                    else if (MdnsPacketHelper.TryParseSshAnnouncement(res.Buffer, res.RemoteEndPoint.Address) is DiscoveredLanHost lanHost)
                    {
                        _mdnsLanHosts[$"{lanHost.Host}:{lanHost.SshPort}"] = (lanHost, DateTimeOffset.UtcNow);
                        RaiseChanged();
                    }
                    else if (MdnsPacketHelper.TryParseWorkstationAnnouncement(res.Buffer, res.RemoteEndPoint.Address) is (string wsName, string wsIp))
                    {
                        _workstationCandidates[wsIp] = (wsName, DateTimeOffset.UtcNow);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Normal 1s poll interval for decoupled timer/signal check
                }
            }
        }
        catch
        {
            // Non-fatal: LAN mDNS may be blocked on corporate or virtualized networks
        }
    }

    private static async Task SendQueriesAcrossInterfacesAsync(
        UdpClient udp,
        IReadOnlyList<(IPAddress Address, IPAddress Mask)> activeNics,
        byte[][] queries,
        IPEndPoint mcastEndpoint,
        CancellationToken ct)
    {
        if (activeNics.Count == 0)
        {
            foreach (byte[] q in queries)
            {
                try { await udp.SendAsync(q, mcastEndpoint, ct).ConfigureAwait(false); } catch { /* ignore */ }
            }
            return;
        }

        foreach ((IPAddress addr, _) in activeNics)
        {
            try
            {
                udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, addr.GetAddressBytes());
                foreach (byte[] q in queries)
                {
                    await udp.SendAsync(q, mcastEndpoint, ct).ConfigureAwait(false);
                }
            }
            catch
            {
                // Per-NIC send failure is non-fatal
            }
        }
    }

    private void RaiseChanged() => DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Lightweight UDP multicast mDNS responder used by `Tessel.Agent` to advertise `_tessel._tcp.local.`.
/// </summary>
public sealed class UdpMdnsResponder : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _task;

    public UdpMdnsResponder(string agentId, string hostname, string osKind, string fingerprintPrefix, int port)
    {
        byte[] announcement = MdnsPacketHelper.BuildAnnouncementPacket(agentId, hostname, osKind, fingerprintPrefix, port);
        _task = Task.Run(() => ServeLoopAsync(announcement, _cts.Token), CancellationToken.None);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { /* ignore */ }
        _cts.Dispose();
    }

    private static async Task ServeLoopAsync(byte[] announcement, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, MdnsPacketHelper.MulticastPort));
            udp.JoinMulticastGroup(MdnsPacketHelper.MulticastAddress);

            var mcastEndpoint = new IPEndPoint(MdnsPacketHelper.MulticastAddress, MdnsPacketHelper.MulticastPort);
            await udp.SendAsync(announcement, mcastEndpoint, ct).ConfigureAwait(false);

            while (!ct.IsCancellationRequested)
            {
                using var recvCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                recvCts.CancelAfter(TimeSpan.FromSeconds(30));
                try
                {
                    UdpReceiveResult res = await udp.ReceiveAsync(recvCts.Token).ConfigureAwait(false);
                    bool isQuery = res.Buffer.Length >= 12 && (res.Buffer[2] & 0x80) == 0;
                    if (isQuery && Encoding.ASCII.GetString(res.Buffer).Contains("_tessel", StringComparison.OrdinalIgnoreCase))
                    {
                        await udp.SendAsync(announcement, mcastEndpoint, ct).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    await udp.SendAsync(announcement, mcastEndpoint, ct).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // Multicast unavailable; fail softly
        }
    }
}
