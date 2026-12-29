using System.Collections.Concurrent;
using System.Net;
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
    /// Parses an RFC 6762 mDNS response advertising `_ssh._tcp.local.` into a bare LAN host eligible
    /// for one-click SSH agent installation.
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

            if (name.Contains("_ssh._tcp", StringComparison.OrdinalIgnoreCase))
            {
                sawSsh = true;
                int dotIdx = name.IndexOf("._ssh._tcp", StringComparison.OrdinalIgnoreCase);
                if (dotIdx > 0 && string.IsNullOrWhiteSpace(instanceName))
                {
                    instanceName = name[..dotIdx];
                }
            }

            if (rtype == 33 && rdlen >= 6 && name.Contains("_ssh._tcp", StringComparison.OrdinalIgnoreCase))
            {
                int parsedPort = (packet[offset + 4] << 8) | packet[offset + 5];
                if (parsedPort is >= 1 and <= 65535) sshPort = parsedPort;
            }
            else if (rtype == 12 && name.Equals("_ssh._tcp.local", StringComparison.OrdinalIgnoreCase))
            {
                int ptrOffset = offset;
                string? target = ReadDnsName(packet, ref ptrOffset, depth: 0);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    sawSsh = true;
                    int dotIdx = target.IndexOf("._ssh._tcp", StringComparison.OrdinalIgnoreCase);
                    if (dotIdx > 0) instanceName = target[..dotIdx];
                }
            }

            offset += rdlen;
        }

        if (!sawSsh) return null;

        string ipStr = sourceIp.ToString();
        string display = string.IsNullOrWhiteSpace(instanceName) ? ipStr : instanceName.Trim();
        return new DiscoveredLanHost(display, ipStr, sshPort, "SSH");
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
/// Lightweight UDP multicast mDNS browser discovering `_tessel._tcp.local.` agents on the LAN.
/// Degrades cleanly to an empty list when multicast is blocked.
/// </summary>
public sealed class UdpMdnsDiscoveryService : IDeviceDiscoveryService
{
    private readonly ConcurrentDictionary<string, (DiscoveredAgent Agent, DateTimeOffset LastSeenUtc)> _agents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (DiscoveredLanHost Host, DateTimeOffset LastSeenUtc)> _lanHosts = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private Task? _listenTask;

    public IReadOnlyList<DiscoveredAgent> DiscoveredAgents =>
        _agents.Values
            .Where(v => DateTimeOffset.UtcNow - v.LastSeenUtc < TimeSpan.FromMinutes(3))
            .Select(v => v.Agent)
            .OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public IReadOnlyList<DiscoveredLanHost> DiscoveredLanHosts =>
        _lanHosts.Values
            .Where(v => DateTimeOffset.UtcNow - v.LastSeenUtc < TimeSpan.FromMinutes(3))
            .Select(v => v.Host)
            .OrderBy(h => h.Hostname, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public event EventHandler? DiscoveredAgentsChanged;

    public void Start()
    {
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
    }

    public void Dispose() => Stop();

    private async Task BrowseLoopAsync(CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, MdnsPacketHelper.MulticastPort));
            udp.JoinMulticastGroup(MdnsPacketHelper.MulticastAddress);

            byte[] tesselQuery = MdnsPacketHelper.BuildQueryPacket();
            byte[] sshQuery = MdnsPacketHelper.BuildSshQueryPacket();
            var mcastEndpoint = new IPEndPoint(MdnsPacketHelper.MulticastAddress, MdnsPacketHelper.MulticastPort);
            await udp.SendAsync(tesselQuery, mcastEndpoint, ct).ConfigureAwait(false);
            await udp.SendAsync(sshQuery, mcastEndpoint, ct).ConfigureAwait(false);

            DateTimeOffset lastQuery = DateTimeOffset.UtcNow;
            while (!ct.IsCancellationRequested)
            {
                using var recvCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                recvCts.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    UdpReceiveResult res = await udp.ReceiveAsync(recvCts.Token).ConfigureAwait(false);
                    DiscoveredAgent? agent = MdnsPacketHelper.TryParseAnnouncement(res.Buffer, res.RemoteEndPoint.Address);
                    if (agent is not null)
                    {
                        _agents[agent.AgentId] = (agent, DateTimeOffset.UtcNow);
                        DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
                    }
                    else if (MdnsPacketHelper.TryParseSshAnnouncement(res.Buffer, res.RemoteEndPoint.Address) is DiscoveredLanHost lanHost)
                    {
                        _lanHosts[$"{lanHost.Host}:{lanHost.SshPort}"] = (lanHost, DateTimeOffset.UtcNow);
                        DiscoveredAgentsChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    if (DateTimeOffset.UtcNow - lastQuery > TimeSpan.FromSeconds(20))
                    {
                        await udp.SendAsync(tesselQuery, mcastEndpoint, ct).ConfigureAwait(false);
                        await udp.SendAsync(sshQuery, mcastEndpoint, ct).ConfigureAwait(false);
                        lastQuery = DateTimeOffset.UtcNow;
                    }
                }
            }
        }
        catch
        {
            // Non-fatal: LAN mDNS may be blocked on corporate or virtualized networks
        }
    }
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
