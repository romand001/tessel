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

    [Fact]
    public void InstallScripts_EnforceLfOnlyOrderingPrivilegeAndFirewallInvariants()
    {
        string posixRelease = RemoteAgentDeployer.BuildPosixSshInstallScript("0.2.0", agentPort: 8483);
        string posixUploaded = RemoteAgentDeployer.BuildPosixSshInstallScript("0.2.0", agentPort: 8483, uploadedArchivePath: "/tmp/tessel-agent.tar.gz");

        // Strict LF-only line endings on all host OSes (Windows CRLF breaks dash `set -eu`)
        Assert.DoesNotContain("\r", posixRelease);
        Assert.DoesNotContain("\r", posixUploaded);
        Assert.EndsWith("\n", posixRelease);
        Assert.EndsWith("\n", posixUploaded);

        // Uses private scratch var instead of clobbering exported TMPDIR
        Assert.Contains("WORK_DIR=$(mktemp -d)", posixRelease);
        Assert.DoesNotContain("TMPDIR=", posixRelease);

        // Hardened Linux systemd privilege, PID 1, group, root/sudo status, and firewall checks
        Assert.Contains("[ -d /run/systemd/system ]", posixRelease);
        Assert.Contains("CAN_ELEVATE=1", posixRelease);
        Assert.Contains("groupadd --system tessel-agent", posixRelease);
        Assert.Contains("su -s /bin/sh tessel-agent -c", posixRelease);
        Assert.Contains("TESSEL_FIREWALL_BLOCKED=", posixRelease);

        // Race-free ordering: Linux systemd runs status BEFORE daemon-reload/enable/restart
        int systemdStatusIdx = posixRelease.IndexOf("/usr/local/bin/tessel-agent status --port 8483 --config-dir /var/lib/tessel-agent", StringComparison.Ordinal);
        int systemdRestartIdx = posixRelease.IndexOf("systemctl restart tessel-agent", StringComparison.Ordinal);
        Assert.True(systemdStatusIdx > 0 && systemdRestartIdx > systemdStatusIdx,
            "Linux systemd branch must bootstrap via `tessel-agent status` before restarting the service.");

        // Race-free ordering: Linux user-fallback stops old process, installs, runs status BEFORE nohup launch
        int userPkillIdx = posixRelease.IndexOf("pkill -x tessel-agent", StringComparison.Ordinal);
        int userInstallIdx = posixRelease.IndexOf("install -m 0755 \"$BIN\" \"$HOME/.local/bin/tessel-agent\"", StringComparison.Ordinal);
        int userStatusIdx = posixRelease.IndexOf("\"$HOME/.local/bin/tessel-agent\" status --port 8483", StringComparison.Ordinal);
        int userNohupIdx = posixRelease.IndexOf("nohup \"$HOME/.local/bin/tessel-agent\" --port 8483", StringComparison.Ordinal);
        Assert.True(userPkillIdx > 0 && userInstallIdx > userPkillIdx && userStatusIdx > userInstallIdx && userNohupIdx > userStatusIdx,
            "Linux user-fallback branch must stop old binary, install, run status, then launch background daemon.");

        // Race-free ordering: macOS LaunchAgent unloads, installs, runs status BEFORE launchctl load
        int macUnloadIdx = posixRelease.IndexOf("launchctl unload \"$PLIST\"", StringComparison.Ordinal);
        int macStatusIdx = posixRelease.LastIndexOf("\"$HOME/.local/bin/tessel-agent\" status --port 8483", StringComparison.Ordinal);
        int macLoadIdx = posixRelease.IndexOf("launchctl load -w \"$PLIST\"", StringComparison.Ordinal);
        Assert.True(macUnloadIdx > 0 && macStatusIdx > macUnloadIdx && macLoadIdx > macStatusIdx,
            "macOS branch must unload, run status, then load the LaunchAgent.");

        // Race-free ordering: Windows PowerShell runs status BEFORE starting scheduled task / background process
        string winScript = RemoteAgentDeployer.BuildWindowsSshPowerShellScript("0.2.0", agentPort: 8483);
        int winStatusIdx = winScript.IndexOf("& $exe status --port 8483 --config-dir $configDir", StringComparison.Ordinal);
        int winTaskStartIdx = winScript.IndexOf("Start-ScheduledTask -TaskName 'TesselHeadlessAgent'", StringComparison.Ordinal);
        int winProcStartIdx = winScript.IndexOf("Start-Process -FilePath $exe", StringComparison.Ordinal);
        Assert.True(winStatusIdx > 0 && winTaskStartIdx > winStatusIdx && winProcStartIdx > winStatusIdx,
            "Windows PowerShell branch must run status before starting the scheduled task or background process.");

        // Firewall warning parser extracts active firewall names cleanly
        Assert.Equal("ufw", RemoteAgentDeployer.ParseFirewallWarning("ok\nTESSEL_FIREWALL_BLOCKED=ufw\n"));
        Assert.Equal("firewalld", RemoteAgentDeployer.ParseFirewallWarning("TESSEL_FIREWALL_BLOCKED=firewalld\r\n"));
        Assert.Null(RemoteAgentDeployer.ParseFirewallWarning("Hostname: box\nAgent ID: linux-1\n"));
    }

    [Fact]
    public async Task PosixInstallScript_PassesShellSyntaxCheckAndSandboxedExecutionOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // 1. Validate both release-download and uploaded-archive scripts pass `/bin/sh -n` syntax check
        foreach (string script in new[]
        {
            RemoteAgentDeployer.BuildPosixSshInstallScript("0.2.0", agentPort: 8483),
            RemoteAgentDeployer.BuildPosixSshInstallScript("0.2.0", agentPort: 8483, uploadedArchivePath: "/tmp/example.tar.gz")
        })
        {
            (int synExit, _, string synErr, bool synTimedOut) = await SshRemoteAgentDeployerService.RunProcessAsync(
                "/bin/sh",
                ["-n"],
                stdinPayload: script,
                timeout: TimeSpan.FromSeconds(5),
                ct: CancellationToken.None);
            Assert.False(synTimedOut);
            Assert.Equal(0, synExit);
            Assert.Equal(string.Empty, synErr.Trim());
        }

        string tempRoot = Path.Combine(Path.GetTempPath(), $"tessel-deploy-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            // 2. On non-root Linux, execute the full user-fallback + ufw detection branch in a sandboxed HOME/PATH
            if (OperatingSystem.IsLinux() && !string.Equals(Environment.UserName, "root", StringComparison.Ordinal))
            {
                string fakeHome = Path.Combine(tempRoot, "home");
                string stageDir = Path.Combine(tempRoot, "stage");
                string stubBin = Path.Combine(tempRoot, "bin");
                string logFile = Path.Combine(tempRoot, "invocations.log");
                string archivePath = Path.Combine(tempRoot, "tessel-agent.tar.gz");

                Directory.CreateDirectory(fakeHome);
                Directory.CreateDirectory(stageDir);
                Directory.CreateDirectory(stubBin);

                // Build a mock `tessel-agent` executable that logs invocation order and emits valid `status` output
                string fakeAgentPath = Path.Combine(stageDir, "tessel-agent");
                string fp = string.Join(':', Enumerable.Repeat("AB", 32));
                string fakeAgentScript = string.Join("\n",
                [
                    "#!/bin/sh",
                    "if [ \"${1:-}\" = \"status\" ]; then",
                    $"  echo status >> '{logFile}'",
                    "  echo 'Tessel Agent 0.2.0 (tessel-wire/1)'",
                    "  echo '  Hostname:    sandbox-node'",
                    "  echo '  Agent ID:    linux-deadbeef01'",
                    "  echo '  Listen:      0.0.0.0:8483'",
                    $"  echo '  Fingerprint: {fp}'",
                    "  echo '  Token:       TESL-ABCD-EFGH-JKLM-NPQR'",
                    "  exit 0",
                    "fi",
                    $"echo daemon >> '{logFile}'",
                    "exit 0"
                ]) + "\n";
                await File.WriteAllTextAsync(fakeAgentPath, fakeAgentScript);

                // Stub `sudo` (no passwordless sudo), `pkill` (no-op), and `ufw` (active, port 8483 not allowed)
                await File.WriteAllTextAsync(Path.Combine(stubBin, "sudo"), "#!/bin/sh\nexit 1\n");
                await File.WriteAllTextAsync(Path.Combine(stubBin, "pkill"), "#!/bin/sh\nexit 0\n");
                await File.WriteAllTextAsync(Path.Combine(stubBin, "ufw"),
                    "#!/bin/sh\necho 'Status: active'\necho 'To Action From'\necho '22/tcp ALLOW Anywhere'\n");

                (int prepExit, _, string prepErr, _) = await SshRemoteAgentDeployerService.RunProcessAsync(
                    "/bin/sh",
                    ["-c", $"chmod 0755 '{fakeAgentPath}' '{stubBin}/sudo' '{stubBin}/pkill' '{stubBin}/ufw' && tar -czf '{archivePath}' -C '{stageDir}' tessel-agent"],
                    stdinPayload: null,
                    timeout: TimeSpan.FromSeconds(10),
                    ct: CancellationToken.None);
                Assert.True(prepExit == 0, $"Failed to prepare sandbox archive: {prepErr}");

                // Execute the generated POSIX script via `/bin/sh -s` with sandboxed HOME and PATH
                string deployScript = RemoteAgentDeployer.BuildPosixSshInstallScript("0.2.0", agentPort: 8483, uploadedArchivePath: archivePath);
                string basePath = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
                string envPrefix = $"HOME='{fakeHome}' PATH='{stubBin}:{basePath}'";

                (int runExit, string runOut, string runErr, bool runTimedOut) = await SshRemoteAgentDeployerService.RunProcessAsync(
                    "/bin/sh",
                    ["-c", $"{envPrefix} /bin/sh -s"],
                    stdinPayload: deployScript,
                    timeout: TimeSpan.FromSeconds(15),
                    ct: CancellationToken.None);

                Assert.False(runTimedOut);
                Assert.True(runExit == 0, $"Sandboxed POSIX deploy script failed (exit {runExit}): {runErr}\nSTDOUT:\n{runOut}");
                Assert.Contains("TESSEL_DEPLOY_MODE=user-fallback", runOut);

                ParsedAgentStatus? parsed = RemoteAgentDeployer.ParseAgentStatusOutput(runOut);
                Assert.NotNull(parsed);
                Assert.Equal("sandbox-node", parsed!.Hostname);
                Assert.Equal("linux-deadbeef01", parsed.AgentId);
                Assert.Equal(8483, parsed.Port);
                Assert.Equal(fp, parsed.FingerprintSha256);
                Assert.Equal("TESL-ABCD-EFGH-JKLM-NPQR", parsed.Token);
                Assert.Equal("ufw", RemoteAgentDeployer.ParseFirewallWarning(runOut));

                // Wait briefly for the backgrounded mock daemon line to flush and confirm status ran strictly first
                for (int i = 0; i < 20 && (!File.Exists(logFile) || File.ReadAllLines(logFile).Length < 2); i++)
                {
                    await Task.Delay(50);
                }

                string[] calls = File.ReadAllLines(logFile);
                Assert.True(calls.Length >= 2, $"Expected both status and daemon invocations, got: {string.Join(", ", calls)}");
                Assert.Equal("status", calls[0]);
                Assert.Equal("daemon", calls[1]);
            }

            // 3. Verify portable POSIX awk checksum matching against CRLF + `*filename` + uppercase hex on all Unix hosts
            string sumsFile = Path.Combine(tempRoot, "SHA256SUMS.txt");
            await File.WriteAllTextAsync(sumsFile,
                "1111111111111111111111111111111111111111111111111111111111111111  tessel-agent-v0.2.0-Linux-x86_64.tar.gz.sig\r\n" +
                "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789 *tessel-agent-v0.2.0-Linux-x86_64.tar.gz\r\n");

            (int awkExit, string awkOut, string awkErr, _) = await SshRemoteAgentDeployerService.RunProcessAsync(
                "/bin/sh",
                ["-c", $"awk -v asset='tessel-agent-v0.2.0-Linux-x86_64.tar.gz' '{{ sub(/\\r$/, \"\"); f=$2; sub(/^\\*/, \"\", f); if (f == asset) {{ print tolower($1); exit }} }}' '{sumsFile}'"],
                stdinPayload: null,
                timeout: TimeSpan.FromSeconds(5),
                ct: CancellationToken.None);
            Assert.True(awkExit == 0, $"awk checksum parse failed: {awkErr}");
            Assert.Equal("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", awkOut.Trim());
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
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
