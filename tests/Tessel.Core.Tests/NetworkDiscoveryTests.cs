using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Tessel.Core;
using Xunit;

namespace Tessel.Core.Tests;

/// <summary>
/// Cross-platform conformance and loopback networking tests for layered network discovery
/// (`~/.ssh/config` ingestion, broadened mDNS parsing, SSH banner classification, ARP parsing,
/// `/24` subnet enumeration, manual SSH targets, host merging, and live loopback probing).
/// </summary>
public sealed class NetworkDiscoveryTests
{
    private static string ResolveSharedPath(params string[] relativeParts)
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, "shared", "design-tokens.json");
            if (File.Exists(candidate))
            {
                return Path.Combine([dir, "shared", .. relativeParts]);
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate repository shared/ directory.");
    }

    [Fact]
    public void SharedConformance_NetworkDiscoveryVectorsMatchCore()
    {
        string path = ResolveSharedPath("conformance-tests", "network-discovery.json");
        Assert.True(File.Exists(path), $"Missing shared fixture: {path}");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = doc.RootElement;

        // 1. ~/.ssh/config parser cases
        foreach (JsonElement tc in root.GetProperty("sshConfigCases").EnumerateArray())
        {
            string content = tc.GetProperty("content").GetString()!;
            IReadOnlyList<SshConfigEntry> actual = SshConfigParser.Parse(content);
            JsonElement expectedArr = tc.GetProperty("expected");
            Assert.Equal(expectedArr.GetArrayLength(), actual.Count);

            for (int i = 0; i < actual.Count; i++)
            {
                JsonElement exp = expectedArr[i];
                Assert.Equal(exp.GetProperty("displayName").GetString(), actual[i].DisplayName);
                Assert.Equal(exp.GetProperty("host").GetString(), actual[i].Host);
                Assert.Equal(exp.GetProperty("username").GetString(), actual[i].Username);
                Assert.Equal(exp.GetProperty("port").GetInt32(), actual[i].Port);
                string[] expAliases = exp.GetProperty("aliases").EnumerateArray().Select(e => e.GetString()!).ToArray();
                Assert.Equal(expAliases, actual[i].Aliases);
            }
        }

        // 2. SSH banner OS classification cases
        foreach (JsonElement tc in root.GetProperty("sshBannerCases").EnumerateArray())
        {
            string banner = tc.GetProperty("banner").GetString()!;
            string expectedOs = tc.GetProperty("expectedOsHint").GetString()!;
            Assert.Equal(expectedOs, SshBannerClassifier.ClassifyOsHint(banner));
        }

        // 3. Windows & macOS ARP table parsing cases
        foreach (JsonElement tc in root.GetProperty("arpTableCases").EnumerateArray())
        {
            string output = tc.GetProperty("output").GetString()!;
            string[] expectedIps = tc.GetProperty("expectedIps").EnumerateArray().Select(e => e.GetString()!).ToArray();
            Assert.Equal(expectedIps, ArpTableParser.ParseIpv4Neighbors(output));
        }

        // 4. Subnet target enumeration cases (/29, /24, /16 clamp, /31, /32, loopback, APIPA)
        foreach (JsonElement tc in root.GetProperty("subnetEnumerationCases").EnumerateArray())
        {
            string localIp = tc.GetProperty("localIp").GetString()!;
            string mask = tc.GetProperty("subnetMask").GetString()!;
            int maxHosts = tc.GetProperty("maxHosts").GetInt32();
            int expectedCount = tc.GetProperty("expectedCount").GetInt32();

            IReadOnlyList<string> targets = LanSubnetEnumerator.EnumerateScanTargets(localIp, mask, maxHosts);
            Assert.Equal(expectedCount, targets.Count);

            if (expectedCount > 0)
            {
                Assert.Equal(tc.GetProperty("expectedFirst").GetString(), targets[0]);
                Assert.Equal(tc.GetProperty("expectedLast").GetString(), targets[^1]);
                foreach (JsonElement excluded in tc.GetProperty("mustNotContain").EnumerateArray())
                {
                    Assert.DoesNotContain(excluded.GetString()!, targets);
                }
            }
        }

        // 5. Manual SSH target parser cases (bare aliases & user@host[:port])
        foreach (JsonElement tc in root.GetProperty("manualSshTargetCases").EnumerateArray())
        {
            string input = tc.GetProperty("input").GetString()!;
            bool expectedValid = tc.GetProperty("valid").GetBoolean();
            bool actualValid = NetworkDiscoveryHelpers.TryParseManualSshTarget(input, out ManualSshTarget parsed);
            Assert.Equal(expectedValid, actualValid);
            if (expectedValid)
            {
                Assert.Equal(tc.GetProperty("host").GetString(), parsed.Host);
                Assert.Equal(tc.GetProperty("username").GetString(), parsed.Username);
                Assert.Equal(tc.GetProperty("sshPort").GetInt32(), parsed.SshPort);
            }
        }

        // 6. Avahi workstation name cleanup cases
        foreach (JsonElement tc in root.GetProperty("workstationNameCases").EnumerateArray())
        {
            Assert.Equal(
                tc.GetProperty("expected").GetString(),
                NetworkDiscoveryHelpers.CleanWorkstationName(tc.GetProperty("input").GetString()));
        }

        // 7. Multi-source LAN host merge cases
        foreach (JsonElement tc in root.GetProperty("hostMergeCases").EnumerateArray())
        {
            var inputs = new List<DiscoveredLanHost>();
            foreach (JsonElement el in tc.GetProperty("inputs").EnumerateArray())
            {
                string[] aliases = el.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()!).ToArray();
                inputs.Add(new DiscoveredLanHost(
                    Hostname: el.GetProperty("hostname").GetString()!,
                    Host: el.GetProperty("host").GetString()!,
                    SshPort: el.GetProperty("sshPort").GetInt32(),
                    OsHint: el.GetProperty("osHint").GetString()!,
                    SshUsername: el.GetProperty("sshUsername").GetString(),
                    Source: el.GetProperty("source").GetString()!,
                    Aliases: aliases));
            }

            IReadOnlyList<DiscoveredLanHost> merged = LanHostMerger.Merge(inputs);
            JsonElement expectedArr = tc.GetProperty("expected");
            Assert.Equal(expectedArr.GetArrayLength(), merged.Count);

            for (int i = 0; i < merged.Count; i++)
            {
                JsonElement exp = expectedArr[i];
                Assert.Equal(exp.GetProperty("hostname").GetString(), merged[i].Hostname);
                Assert.Equal(exp.GetProperty("host").GetString(), merged[i].Host);
                Assert.Equal(exp.GetProperty("sshPort").GetInt32(), merged[i].SshPort);
                Assert.Equal(exp.GetProperty("osHint").GetString(), merged[i].OsHint);
                Assert.Equal(exp.GetProperty("sshUsername").GetString(), merged[i].SshUsername);
                Assert.Equal(exp.GetProperty("source").GetString(), merged[i].Source);
                string[] expAliases = exp.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()!).ToArray();
                Assert.Equal(expAliases, merged[i].Aliases ?? Array.Empty<string>());
            }
        }
    }

    [Fact]
    public void MdnsPacketHelper_ParsesSftpSshAndWorkstationAnnouncements()
    {
        byte[] sftpPkt = BuildPtrSrvResponse("_sftp-ssh._tcp.local.", "build-box._sftp-ssh._tcp.local.", 2222);
        DiscoveredLanHost? sftpHost = MdnsPacketHelper.TryParseSshAnnouncement(sftpPkt, IPAddress.Parse("192.168.2.44"));
        Assert.NotNull(sftpHost);
        Assert.Equal("build-box", sftpHost!.Hostname);
        Assert.Equal("192.168.2.44", sftpHost.Host);
        Assert.Equal(2222, sftpHost.SshPort);
        Assert.Equal("mDNS", sftpHost.Source);

        byte[] wsPkt = BuildPtrSrvResponse("_workstation._tcp.local.", "raspberrypi [dc:a6:32:9c:9e:6f]._workstation._tcp.local.", 9);
        var ws = MdnsPacketHelper.TryParseWorkstationAnnouncement(wsPkt, IPAddress.Parse("192.168.2.165"));
        Assert.NotNull(ws);
        Assert.Equal("raspberrypi", ws!.Value.Hostname);
        Assert.Equal("192.168.2.165", ws.Value.Host);
    }

    [Fact]
    public async Task UdpMdnsDiscoveryService_ProbesLoopbackSshBannerAndTesselAgentAndMergesSshConfig()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"tessel-disc-loopback-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        // Start a fake loopback SSH banner server emitting a Debian/Ubuntu OpenSSH greeting
        using var sshListener = new TcpListener(IPAddress.Loopback, 0);
        sshListener.Start();
        int sshPort = ((IPEndPoint)sshListener.LocalEndpoint).Port;
        using var sshCts = new CancellationTokenSource();
        Task sshServerTask = Task.Run(async () =>
        {
            while (!sshCts.IsCancellationRequested)
            {
                try
                {
                    using TcpClient client = await sshListener.AcceptTcpClientAsync(sshCts.Token);
                    byte[] banner = Encoding.ASCII.GetBytes("SSH-2.0-OpenSSH_9.6p1 Ubuntu-3ubuntu13.5\r\n");
                    await client.GetStream().WriteAsync(banner, sshCts.Token);
                    await client.GetStream().FlushAsync(sshCts.Token);
                }
                catch
                {
                    break;
                }
            }
        });

        // Start a real loopback TesselAgentServer (with no mDNS responder) to verify port-probed agent discovery
        using TesselAgentIdentity identity = TesselAgentIdentity.LoadOrCreate(tempDir);
        var dummyTel = new StubCoreTelemetryProvider();
        var dummyProc = new StubCoreProcessProvider();
        await using var agentServer = new TesselAgentServer(identity, dummyTel, dummyProc, osKind: "linux");
        agentServer.Start(IPAddress.Loopback, 0);
        int agentPort = agentServer.LocalEndPoint!.Port;

        try
        {
            string sshConfigPath = Path.Combine(tempDir, "config");
            File.WriteAllText(sshConfigPath, $"Host dev-box compute\n    HostName 127.0.0.1\n    User darie\n    Port {sshPort}\n");

            using var discovery = new UdpMdnsDiscoveryService(
                sshConfigPath: sshConfigPath,
                enableArpLookup: false,
                extraCandidatesProvider: _ => Task.FromResult<IReadOnlyList<(string, int, int, string?)>>([
                    ("127.0.0.1", sshPort, agentPort, null)
                ]));

            await discovery.RefreshDiscoveryAsync(fullSubnetScan: false);

            // SSH Config + loopback banner probe merged into a single enriched LINUX host with User=darie
            DiscoveredLanHost lanHost = Assert.Single(discovery.DiscoveredLanHosts);
            Assert.Equal("dev-box", lanHost.Hostname);
            Assert.Equal("127.0.0.1", lanHost.Host);
            Assert.Equal(sshPort, lanHost.SshPort);
            Assert.Equal("LINUX", lanHost.OsHint);
            Assert.Equal("darie", lanHost.SshUsername);
            Assert.Equal("SSH Config • LAN", lanHost.Source);

            // Running TesselAgentServer discovered via unauthenticated TLS CN inspection without mDNS
            DiscoveredAgent probedAgent = Assert.Single(discovery.DiscoveredAgents);
            Assert.Equal("127.0.0.1", probedAgent.Host);
            Assert.Equal(agentPort, probedAgent.Port);
            Assert.Equal(identity.FingerprintPrefix, probedAgent.FingerprintPrefix);
            Assert.Equal(identity.Hostname, probedAgent.DisplayName);
            Assert.False(discovery.IsScanning);
            Assert.Null(discovery.ScanStatusText);

            // Overlapping concurrent refreshes settle cleanly without ObjectDisposedException
            Task scan1 = discovery.RefreshDiscoveryAsync(fullSubnetScan: false);
            Task scan2 = discovery.RefreshDiscoveryAsync(fullSubnetScan: false);
            await Task.WhenAll(scan1, scan2);
            Assert.False(discovery.IsScanning);
            Assert.Null(discovery.ScanStatusText);
        }
        finally
        {
            await sshCts.CancelAsync();
            sshListener.Stop();
            try { await sshServerTask; } catch { /* expected */ }
            await agentServer.StopAsync();
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static byte[] BuildPtrSrvResponse(string serviceFqdn, string instanceFqdn, int port)
    {
        using var ms = new MemoryStream(256);
        // Response header: QR=1, AA=1, AN=2
        ms.Write([0x00, 0x00, 0x84, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00]);

        // PTR record
        WriteDnsName(ms, serviceFqdn);
        ms.Write([0x00, 0x0C, 0x00, 0x01, 0x00, 0x00, 0x00, 0x78]);
        using (var r = new MemoryStream())
        {
            WriteDnsName(r, instanceFqdn);
            byte[] b = r.ToArray();
            ms.Write([(byte)(b.Length >> 8), (byte)(b.Length & 0xFF)]);
            ms.Write(b);
        }

        // SRV record
        WriteDnsName(ms, instanceFqdn);
        ms.Write([0x00, 0x21, 0x80, 0x01, 0x00, 0x00, 0x00, 0x78]);
        using (var r = new MemoryStream())
        {
            r.Write([0x00, 0x00, 0x00, 0x00, (byte)(port >> 8), (byte)(port & 0xFF)]);
            WriteDnsName(r, "target.local.");
            byte[] b = r.ToArray();
            ms.Write([(byte)(b.Length >> 8), (byte)(b.Length & 0xFF)]);
            ms.Write(b);
        }

        return ms.ToArray();
    }

    private static void WriteDnsName(Stream ms, string fqdn)
    {
        foreach (string label in fqdn.TrimEnd('.').Split('.'))
        {
            if (label.Length == 0) continue;
            byte[] b = Encoding.UTF8.GetBytes(label);
            ms.WriteByte((byte)b.Length);
            ms.Write(b, 0, b.Length);
        }
        ms.WriteByte(0);
    }

    private sealed class StubCoreTelemetryProvider : ITelemetryProvider
    {
        public Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default) =>
            Task.FromResult(new SystemTelemetrySnapshot(
                DateTimeOffset.UtcNow, TimeSpan.FromMinutes(10), 100, 500, false, true,
                new CpuTelemetry("Test CPU", 10, 3500, 45, 15, 1, 1, [new CoreSample(0, "T0", 10, 3500, 45)], [new CoreSample(0, "C0", 10, 3500, 45)]),
                new GpuTelemetry("GPU", null, null, null, null, null, null, null, null),
                new MemoryTelemetry(4, 16, 12, null, null, null, 25),
                [],
                new PowerCoolingTelemetry(15, null, 15, [], new BatteryTelemetry(false, null, null, null, null)),
                new StorageTelemetry(0, 0, 0, []),
                new NetworkTelemetry("eth0", 0, 0, null, true),
                new NpuTelemetry(false, null, null)));

        public void Dispose() { }
    }

    private sealed class StubCoreProcessProvider : IProcessTelemetryProvider
    {
        public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProcessMetricsSnapshot>>(Array.Empty<ProcessMetricsSnapshot>());

        public Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(int pid, ProcessMetricsSnapshot? lastKnown, CancellationToken ct = default) =>
            Task.FromResult(lastKnown);

        public void Dispose() { }
    }
}
