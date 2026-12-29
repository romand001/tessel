using System.Globalization;
using System.Net;
using System.Reflection;
using Tessel.App.Services;
using Tessel.Core;

namespace Tessel.Agent;

/// <summary>
/// Dedicated lightweight Windows headless telemetry agent speaking tessel-wire/1 over TLS 1.3,
/// reusing Tessel's native PawnIO/WMI/PDH hardware and process telemetry providers.
/// </summary>
internal static class Program
{
    private static readonly string AgentVersion = ResolveAgentVersion();

    private static string ResolveAgentVersion()
    {
        Assembly asm = typeof(Program).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            string clean = (plusIdx >= 0 ? infoVer[..plusIdx] : infoVer).Trim();
            if (!string.IsNullOrEmpty(clean))
            {
                return clean;
            }
        }

        Version? ver = asm.GetName().Version;
        if (ver is not null && (ver.Major > 0 || ver.Minor > 0 || ver.Build > 0))
        {
            return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
        }

        return RemoteAgentDeployer.DefaultAppVersion;
    }

    public static async Task<int> Main(string[] args)
    {
        string bindAddress = "0.0.0.0";
        int port = ParsePortEnv(Environment.GetEnvironmentVariable("TESSEL_AGENT_PORT")) ?? TesselWireConstants.DefaultPort;
        string? tokenOverride = Environment.GetEnvironmentVariable("TESSEL_AGENT_TOKEN");
        string configDir = Environment.GetEnvironmentVariable("TESSEL_AGENT_CONFIG_DIR") ?? GetDefaultConfigDir();
        bool noMdns = false;
        bool statusOnly = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "status":
                    statusOnly = true;
                    break;
                case "--bind" when i + 1 < args.Length:
                    bindAddress = args[++i];
                    break;
                case "--port" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
                    {
                        Console.Error.WriteLine("error: invalid --port value.");
                        return 2;
                    }
                    break;
                case "--token" when i + 1 < args.Length:
                    tokenOverride = args[++i];
                    break;
                case "--config-dir" when i + 1 < args.Length:
                    configDir = args[++i];
                    break;
                case "--no-mdns":
                    noMdns = true;
                    break;
                case "-h":
                case "--help":
                    Console.WriteLine($"tessel-agent {AgentVersion} (tessel-wire/1)");
                    Console.WriteLine("USAGE: tessel-agent [status] [--bind 0.0.0.0] [--port 7483] [--token <token>] [--config-dir <path>] [--no-mdns]");
                    return 0;
                default:
                    Console.Error.WriteLine($"error: unknown argument '{args[i]}'");
                    return 2;
            }
        }

        if (!IPAddress.TryParse(bindAddress, out IPAddress? ip))
        {
            Console.Error.WriteLine($"error: invalid bind IP '{bindAddress}'.");
            return 2;
        }

        using TesselAgentIdentity identity = TesselAgentIdentity.LoadOrCreate(configDir, tokenOverride);
        Console.WriteLine($"Tessel Agent {AgentVersion} (tessel-wire/1)");
        Console.WriteLine($"  Hostname:    {identity.Hostname}");
        Console.WriteLine($"  Agent ID:    {identity.AgentId}");
        Console.WriteLine($"  Listen:      {ip}:{port}");
        Console.WriteLine($"  Fingerprint: {identity.FingerprintSha256}");
        Console.WriteLine($"  Token:       {identity.Token}");

        if (statusOnly)
        {
            return 0;
        }

        using var telemetryProvider = new CompositeTelemetryProvider();
        using var processProvider = new ProcessTelemetryProvider();
        await using var server = new TesselAgentServer(
            identity,
            telemetryProvider,
            processProvider,
            osKind: "windows",
            osVersion: Environment.OSVersion.VersionString,
            agentVersion: AgentVersion);

        server.Start(ip, port);

        using UdpMdnsResponder? mdns = noMdns
            ? null
            : new UdpMdnsResponder(identity.AgentId, identity.Hostname, "windows", identity.FingerprintPrefix, port);

        using var shutdown = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            shutdown.Cancel();
        };

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown
        }

        await server.StopAsync().ConfigureAwait(false);
        return 0;
    }

    private static string GetDefaultConfigDir()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }
        return Path.Combine(root, "TesselAgent");
    }

    private static int? ParsePortEnv(string? raw) =>
        int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int p) && p is >= 1 and <= 65535
            ? p
            : null;
}
