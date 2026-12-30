using System.Net;
using Tessel.Core;
using Xunit;

namespace Tessel.Core.Tests;

public sealed class RemoteLoopbackTests
{
    private sealed class CountingTelemetryProvider : ITelemetryProvider
    {
        public int SampleCount;
        public SystemTelemetrySnapshot Snapshot { get; set; } = CreateSampleSnapshot();

        public Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref SampleCount);
            return Task.FromResult(Snapshot);
        }

        public void Dispose() { }
    }

    private sealed class CountingProcessProvider : IProcessTelemetryProvider
    {
        public int ListCount;
        public int SingleCount;

        public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref ListCount);
            IReadOnlyList<ProcessMetricsSnapshot> list =
            [
                new ProcessMetricsSnapshot(4242, 1, "worker-svc", 8.5, 64_000_000, 32_000_000, 1024, null, 6, 40, TimeSpan.FromMinutes(10))
            ];
            return Task.FromResult(list);
        }

        public Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(int pid, ProcessMetricsSnapshot? lastKnown, CancellationToken ct = default)
        {
            Interlocked.Increment(ref SingleCount);
            return Task.FromResult<ProcessMetricsSnapshot?>(
                new ProcessMetricsSnapshot(pid, 1, "worker-svc", 8.5, 64_000_000, 32_000_000, 1024, null, 6, 40, TimeSpan.FromMinutes(10)));
        }

        public void Dispose() { }
    }

    [Fact]
    public async Task TlsLoopback_ProbePinningAuthTelemetryProcessesAndZeroIdlePolling()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"tessel-cs-agent-test-{Guid.NewGuid():N}");
        try
        {
            using TesselAgentIdentity id1 = TesselAgentIdentity.LoadOrCreate(tempDir);
            using TesselAgentIdentity id2 = TesselAgentIdentity.LoadOrCreate(tempDir);
            Assert.Equal(id1.AgentId, id2.AgentId);
            Assert.Equal(id1.Token, id2.Token);
            Assert.Equal(id1.FingerprintSha256, id2.FingerprintSha256);

            var tel = new CountingTelemetryProvider();
            var proc = new CountingProcessProvider();
            await using var server = new TesselAgentServer(id1, tel, proc);
            server.Start(IPAddress.Loopback, 0);
            int port = server.LocalEndPoint!.Port;

            // Zero idle polling while zero clients connected
            await Task.Delay(120);
            Assert.Equal(0, Volatile.Read(ref tel.SampleCount));
            Assert.Equal(0, Volatile.Read(ref proc.ListCount));

            await using var client = new RemoteAgentClient();

            // 1. TOFU probe observes exact SHA-256 fingerprint without authenticating
            TlsProbeResult probe = await client.ProbeCertificateAsync("127.0.0.1", port);
            Assert.Equal(id1.FingerprintSha256, probe.CertificateFingerprintSha256);
            Assert.Equal(0, Volatile.Read(ref tel.SampleCount));

            // 2. Mismatched pinned fingerprint aborts TLS handshake before sending token
            var badPinDevice = new SavedRemoteDevice
            {
                DeviceId = $"remote:{id1.AgentId}",
                DisplayName = "loopback",
                Host = "127.0.0.1",
                Port = port,
                CertificateFingerprintSha256 = string.Join(':', Enumerable.Repeat("00", 32))
            };
            await Assert.ThrowsAsync<CertificatePinMismatchException>(() =>
                client.ConnectAsync(badPinDevice, id1.Token, 500));
            Assert.Equal(RemoteConnectionState.CertificateMismatch, client.State);
            Assert.Equal(0, Volatile.Read(ref tel.SampleCount));

            // 3. Matching pin + wrong token -> RemoteAuthenticationException (AuthFailed)
            var goodDevice = new SavedRemoteDevice
            {
                DeviceId = $"remote:{id1.AgentId}",
                DisplayName = "loopback",
                Host = "127.0.0.1",
                Port = port,
                CertificateFingerprintSha256 = probe.CertificateFingerprintSha256
            };
            await Assert.ThrowsAsync<RemoteAuthenticationException>(() =>
                client.ConnectAsync(goodDevice, "WRONG-TOKEN", 500));
            Assert.Equal(RemoteConnectionState.AuthFailed, client.State);

            // 4. Matching pin + valid token -> ServerManifest + live TelemetryTick + demand-driven processes + RTT Ping/Pong
            var tickReceived = new TaskCompletionSource<SystemTelemetrySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            var procListReceived = new TaskCompletionSource<IReadOnlyList<ProcessMetricsSnapshot>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var singleProcReceived = new TaskCompletionSource<ProcessMetricsSnapshot?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var latencyReceived = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

            client.TelemetryReceived += (_, s) => tickReceived.TrySetResult(s);
            client.ProcessListReceived += (_, l) => procListReceived.TrySetResult(l);
            client.SingleProcessReceived += (_, p) => singleProcReceived.TrySetResult(p);
            client.LatencyUpdated += (_, ms) => { if (ms.HasValue) latencyReceived.TrySetResult(ms.Value); };

            ServerManifestMessage manifest = await client.ConnectAsync(goodDevice, id1.Token, 500);
            Assert.Equal(id1.AgentId, manifest.AgentId);
            Assert.Equal("Loopback CPU", manifest.CpuName);
            Assert.Equal(RemoteConnectionState.Connected, client.State);

            SystemTelemetrySnapshot snap = await tickReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Loopback CPU", snap.Cpu.Name);
            Assert.Equal(33.5, snap.Cpu.TotalLoadPercent, 3);
            Assert.Equal(0, Volatile.Read(ref proc.ListCount));

            await client.SubscribeProcessesAsync(ProcessSubscriptionMode.All);
            var plist = await procListReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Single(plist);
            Assert.Equal("worker-svc", plist[0].Name);

            await client.SubscribeProcessesAsync(ProcessSubscriptionMode.Single, 4242);
            var single = await singleProcReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotNull(single);
            Assert.Equal(4242, single!.Pid);

            await client.UnsubscribeProcessesAsync();
            await client.SetCadenceAsync(1000);

            int rtt = await latencyReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.InRange(rtt, 0, 5000);

            await client.DisconnectAsync();
            Assert.Equal(RemoteConnectionState.Disconnected, client.State);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void MdnsPacketHelper_RoundTripsAnnouncementWithoutLeakingToken()
    {
        byte[] pkt = MdnsPacketHelper.BuildAnnouncementPacket("win-abc123", "studio-pc", "windows", "AABBCCDDEEFF0011", 7483);
        string ascii = System.Text.Encoding.Latin1.GetString(pkt);
        Assert.DoesNotContain("TESL-", ascii);

        DiscoveredAgent? parsed = MdnsPacketHelper.TryParseAnnouncement(pkt, IPAddress.Parse("192.168.1.42"));
        Assert.NotNull(parsed);
        Assert.Equal("win-abc123", parsed!.AgentId);
        Assert.Equal("studio-pc", parsed.DisplayName);
        Assert.Equal("192.168.1.42", parsed.Host);
        Assert.Equal(7483, parsed.Port);
        Assert.Equal("windows", parsed.OsKind);
        Assert.Equal("AABBCCDDEEFF0011", parsed.FingerprintPrefix);
    }

    [Fact]
    public void MdnsPacketHelper_CustomPortAndSshDiscoveryAndDeployScriptsWork()
    {
        // Custom agent port is preserved cleanly in SRV record
        byte[] customPortPkt = MdnsPacketHelper.BuildAnnouncementPacket("linux-99", "pi-node", "linux", "11223344", 9483);
        DiscoveredAgent? customParsed = MdnsPacketHelper.TryParseAnnouncement(customPortPkt, IPAddress.Parse("10.0.0.9"));
        Assert.NotNull(customParsed);
        Assert.Equal(9483, customParsed!.Port);

        // SSH query packet contains _ssh._tcp.local
        byte[] sshQuery = MdnsPacketHelper.BuildSshQueryPacket();
        string queryAscii = System.Text.Encoding.Latin1.GetString(sshQuery);
        Assert.Contains("_ssh", queryAscii);

        // SSH install script includes SHA-256 verification, user-fallback marker, and status output
        string script = RemoteAgentDeployer.BuildPosixSshInstallScript("1.2.0", agentPort: 8483);
        Assert.Contains("SHA256SUMS.txt", script);
        Assert.Contains("tessel-agent-v1.2.0-Linux-x86_64.tar.gz", script);
        Assert.Contains("tessel-agent-v1.2.0-Linux-aarch64.tar.gz", script);
        Assert.Contains("tessel-agent-v1.2.0-macOS-arm64.tar.gz", script);
        Assert.Contains("TESSEL_DEPLOY_MODE=user-fallback", script);
        Assert.Contains("--port 8483", script);

        // Windows OpenSSH PowerShell script includes SHA-256 verification, scheduled task, fallback marker, and status output
        string winScript = RemoteAgentDeployer.BuildWindowsSshPowerShellScript("1.2.0", agentPort: 8483);
        Assert.Contains("SHA256SUMS.txt", winScript);
        Assert.Contains("Get-FileHash", winScript);
        Assert.Contains("TesselHeadlessAgent", winScript);
        Assert.Contains("TESSEL_DEPLOY_MODE=user-fallback", winScript);
        Assert.Contains("status --port 8483", winScript);

        // SavedRemoteDevice preserves optional SSH username & port through normalize/clone
        var normalized = AppSettings.NormalizeSavedRemoteDevices([
            new SavedRemoteDevice
            {
                DeviceId = "remote:srv-1",
                DisplayName = "srv-1",
                Host = "10.0.0.5",
                Port = 7483,
                CertificateFingerprintSha256 = string.Join(':', Enumerable.Repeat("AA", 32)),
                SshUsername = "  ops  ",
                SshPort = 2222
            }
        ]);
        Assert.Single(normalized);
        Assert.Equal("ops", normalized[0].SshUsername);
        Assert.Equal(2222, normalized[0].SshPort);
        Assert.Equal(2222, normalized[0].Clone().SshPort);

        // Copyable one-liners cover both POSIX and Windows
        string posixOneLiner = RemoteAgentDeployer.BuildCopyableOneLiner("linux", "1.2.0", 7483);
        string winOneLiner = RemoteAgentDeployer.BuildCopyableOneLiner("windows", "1.2.0", 7483);
        Assert.Contains("curl -fsSL", posixOneLiner);
        Assert.Contains("tessel-agent-v1.2.0-Windows-x64.zip", winOneLiner);
    }

    [Fact]
    public void SshDeployerArgumentsAndOsProbeClassificationAreHardened()
    {
        // OS probe uses -n so OpenSSH never reads stdin in GUI apps, plus keepalive timeouts
        string[] probeArgs = RemoteAgentDeployer.BuildSshProbeArguments(2222, "darie@compute.local");
        Assert.Equal("-n", probeArgs[0]);
        Assert.Contains("2222", probeArgs);
        Assert.Contains("BatchMode=yes", probeArgs);
        Assert.Contains("ConnectTimeout=10", probeArgs);
        Assert.Contains("ServerAliveInterval=5", probeArgs);
        Assert.Contains("ServerAliveCountMax=3", probeArgs);
        Assert.Equal("darie@compute.local", probeArgs[^2]);
        Assert.Equal("uname -s", probeArgs[^1]);

        // POSIX stdin-streamed install omits -n while Windows encoded PowerShell keeps -n
        string[] posixArgs = RemoteAgentDeployer.BuildSshCommandArguments(22, "darie@compute.local", disableStdin: false, "sh", "-s");
        Assert.DoesNotContain("-n", posixArgs);
        Assert.Equal("sh", posixArgs[^2]);
        Assert.Equal("-s", posixArgs[^1]);

        string[] winArgs = RemoteAgentDeployer.BuildSshCommandArguments(22, "admin@winbox", disableStdin: true, "powershell", "-EncodedCommand", "AAA");
        Assert.Equal("-n", winArgs[0]);

        string[] scpArgs = RemoteAgentDeployer.BuildScpUploadArguments(2222, "local.tar.gz", "darie@compute.local:/tmp/a.tar.gz");
        Assert.Equal("-P", scpArgs[0]);
        Assert.Equal("2222", scpArgs[1]);
        Assert.Contains("ServerAliveInterval=5", scpArgs);

        // Classify POSIX, Windows, and OpenSSH transport errors (255 / negative) accurately
        Assert.Equal(SshOsProbeOutcome.Posix, RemoteAgentDeployer.ClassifyOsProbeResult(0, "Linux\n", string.Empty));
        Assert.Equal(SshOsProbeOutcome.Posix, RemoteAgentDeployer.ClassifyOsProbeResult(0, "Darwin\n", string.Empty));
        Assert.Equal(SshOsProbeOutcome.Windows, RemoteAgentDeployer.ClassifyOsProbeResult(1, string.Empty, "'uname' is not recognized"));
        Assert.Equal(SshOsProbeOutcome.Windows, RemoteAgentDeployer.ClassifyOsProbeResult(9009, string.Empty, "'uname' is not recognized"));
        Assert.Equal(SshOsProbeOutcome.Windows, RemoteAgentDeployer.ClassifyOsProbeResult(0, "MINGW64_NT-10.0\n", string.Empty));
        Assert.Equal(SshOsProbeOutcome.TransportError, RemoteAgentDeployer.ClassifyOsProbeResult(255, string.Empty, "Permission denied (publickey)."));
        Assert.Equal(SshOsProbeOutcome.TransportError, RemoteAgentDeployer.ClassifyOsProbeResult(-1, string.Empty, "Failed to start 'ssh'"));
    }

    [Fact]
    public async Task SshDeployerRunProcessAsync_ClosesNullStdinAndEnforcesTimeoutAndCancellation()
    {
        bool isWindows = OperatingSystem.IsWindows();
        string shell = isWindows ? "cmd.exe" : "/bin/sh";

        // 1. Null stdin payload closes stdin immediately so a child reading stdin gets EOF instead of hanging
        string[] eofArgs = isWindows
            ? ["/c", "findstr .*"]
            : ["-c", "cat"];
        (int eofExit, string eofOut, _, bool eofTimedOut) = await SshRemoteAgentDeployerService.RunProcessAsync(
            shell,
            eofArgs,
            stdinPayload: null,
            timeout: TimeSpan.FromSeconds(5),
            ct: CancellationToken.None);
        Assert.False(eofTimedOut);
        Assert.Equal(string.Empty, eofOut.Trim());
        Assert.True(eofExit is 0 or 1);

        // 2. Non-null stdin payload streams cleanly and exits
        string[] echoArgs = isWindows
            ? ["/c", "findstr .*"]
            : ["-c", "cat"];
        (int echoExit, string echoOut, _, bool echoTimedOut) = await SshRemoteAgentDeployerService.RunProcessAsync(
            shell,
            echoArgs,
            stdinPayload: "hello-tessel\n",
            timeout: TimeSpan.FromSeconds(5),
            ct: CancellationToken.None);
        Assert.False(echoTimedOut);
        Assert.Equal(0, echoExit);
        Assert.Contains("hello-tessel", echoOut);

        // 3. Stalled child process hits step timeout promptly and is killed cleanly
        string[] sleepArgs = isWindows
            ? ["/c", "ping -n 10 127.0.0.1 >nul"]
            : ["-c", "sleep 10"];
        (int timeoutExit, _, string timeoutErr, bool timedOut) = await SshRemoteAgentDeployerService.RunProcessAsync(
            shell,
            sleepArgs,
            stdinPayload: null,
            timeout: TimeSpan.FromMilliseconds(250),
            ct: CancellationToken.None);
        Assert.True(timedOut);
        Assert.Equal(-2, timeoutExit);
        Assert.Contains("Timed out", timeoutErr);

        // 4. Caller CancellationToken cancels and terminates the child promptly
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshRemoteAgentDeployerService.RunProcessAsync(
                shell,
                sleepArgs,
                stdinPayload: null,
                timeout: TimeSpan.FromSeconds(10),
                ct: cts.Token));
    }

    private static SystemTelemetrySnapshot CreateSampleSnapshot() => new(
        TimestampUtc: DateTimeOffset.UtcNow,
        Uptime: TimeSpan.FromHours(2),
        ProcessCount: 120,
        ThreadCount: 900,
        IsElevated: false,
        HasHardwareSensors: true,
        Cpu: new CpuTelemetry("Loopback CPU", 33.5, 4200, 55, 45, 2, 2,
            [new CoreSample(0, "T0", 30, 4200, 54), new CoreSample(1, "T1", 37, 4200, 56)],
            [new CoreSample(0, "C0", 30, 4200, 54), new CoreSample(1, "C1", 37, 4200, 56)]),
        Gpu: new GpuTelemetry("Loopback GPU", 20, 1800, 50, 60, 40, 2048, 8192, 256),
        Memory: new MemoryTelemetry(12, 32, 20, 15, 40, 4, 37.5),
        Temperatures: [new TemperatureReading("CPU", "Package", 55)],
        PowerCooling: new PowerCoolingTelemetry(45, 40, 100, [new FanReading("Fan 1", 1200)], new BatteryTelemetry(false, null, null, null, null)),
        Storage: new StorageTelemetry(1024, 2048, 5, [new StorageDriveTelemetry("NVMe0", 38, 1024, 2048, 5)]),
        Network: new NetworkTelemetry("Ethernet", 5000, 1000, "1 Gbps", true),
        Npu: new NpuTelemetry(false, null, null));
}
