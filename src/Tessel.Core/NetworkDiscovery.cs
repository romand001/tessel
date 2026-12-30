using System.Globalization;
using System.Text;

namespace Tessel.Core;

/// <summary>
/// Concrete non-wildcard host block parsed from OpenSSH `~/.ssh/config`.
/// </summary>
public sealed record SshConfigEntry(
    string DisplayName,
    string Host,
    string? Username,
    int Port,
    IReadOnlyList<string> Aliases);

/// <summary>
/// Parsed manual SSH install target entered in the Device Selector (supporting bare aliases and `user@host[:port]`).
/// </summary>
public sealed record ManualSshTarget(
    string Host,
    string? Username,
    int SshPort);

/// <summary>
/// Pure, zero-dependency OpenSSH `~/.ssh/config` parser shared across platforms via `network-discovery.json`.
/// </summary>
public static class SshConfigParser
{
    /// <summary>
    /// Parses concrete non-wildcard `Host` blocks from OpenSSH config text, preserving aliases, `HostName`,
    /// `User`, and `Port` with first-match-wins semantics.
    /// </summary>
    public static IReadOnlyList<SshConfigEntry> Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return Array.Empty<SshConfigEntry>();
        }

        var entries = new List<SshConfigEntry>();
        var seenHostPorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        List<string>? currentAliases = null;
        string? currentHostName = null;
        string? currentUser = null;
        int? currentPort = null;
        bool inMatchBlock = false;

        void FlushCurrent()
        {
            if (currentAliases is null || currentAliases.Count == 0)
            {
                return;
            }

            string host = !string.IsNullOrWhiteSpace(currentHostName) ? currentHostName : currentAliases[0];
            string display = currentAliases.FirstOrDefault(a => !NetworkDiscoveryHelpers.IsIpLiteral(a)) ?? currentAliases[0];
            int port = currentPort ?? 22;
            string dedupeKey = $"{host}:{port}";

            if (seenHostPorts.Add(dedupeKey))
            {
                entries.Add(new SshConfigEntry(
                    display,
                    host,
                    currentUser,
                    port,
                    currentAliases.ToArray()));
            }

            currentAliases = null;
            currentHostName = null;
            currentUser = null;
            currentPort = null;
        }

        foreach (string rawLine in content.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (!TrySplitDirective(line, out string keyword, out string value))
            {
                continue;
            }

            if (keyword.Equals("match", StringComparison.OrdinalIgnoreCase))
            {
                FlushCurrent();
                inMatchBlock = true;
                continue;
            }

            if (keyword.Equals("host", StringComparison.OrdinalIgnoreCase))
            {
                FlushCurrent();
                inMatchBlock = false;

                List<string> tokens = TokenizeValue(value);
                var concrete = new List<string>();
                var seenAlias = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string token in tokens)
                {
                    if (token.Length == 0 ||
                        token.Contains('*', StringComparison.Ordinal) ||
                        token.Contains('?', StringComparison.Ordinal) ||
                        token.StartsWith('!'))
                    {
                        continue;
                    }

                    if (seenAlias.Add(token))
                    {
                        concrete.Add(token);
                    }
                }

                currentAliases = concrete.Count > 0 ? concrete : null;
                continue;
            }

            if (inMatchBlock || currentAliases is null)
            {
                continue;
            }

            if (keyword.Equals("hostname", StringComparison.OrdinalIgnoreCase))
            {
                if (currentHostName is null)
                {
                    string first = FirstToken(value);
                    if (!string.IsNullOrWhiteSpace(first))
                    {
                        currentHostName = first;
                    }
                }
            }
            else if (keyword.Equals("user", StringComparison.OrdinalIgnoreCase))
            {
                if (currentUser is null)
                {
                    string first = FirstToken(value);
                    if (!string.IsNullOrWhiteSpace(first))
                    {
                        currentUser = first;
                    }
                }
            }
            else if (keyword.Equals("port", StringComparison.OrdinalIgnoreCase))
            {
                if (currentPort is null)
                {
                    string first = FirstToken(value);
                    if (int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) &&
                        parsed is >= 1 and <= 65535)
                    {
                        currentPort = parsed;
                    }
                }
            }
        }

        FlushCurrent();
        return entries;
    }

    private static bool TrySplitDirective(string line, out string keyword, out string value)
    {
        keyword = string.Empty;
        value = string.Empty;

        int i = 0;
        while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] != '=')
        {
            i++;
        }

        if (i == 0)
        {
            return false;
        }

        keyword = line[..i];
        while (i < line.Length && (char.IsWhiteSpace(line[i]) || line[i] == '='))
        {
            i++;
        }

        if (i >= line.Length)
        {
            return false;
        }

        value = line[i..].Trim();
        return value.Length > 0;
    }

    private static string FirstToken(string value)
    {
        List<string> tokens = TokenizeValue(value);
        return tokens.Count > 0 ? tokens[0] : string.Empty;
    }

    private static List<string> TokenizeValue(string value)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        foreach (char c in value)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (!inQuotes && char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }
}

/// <summary>
/// Infers an OS badge (`LINUX`, `WINDOWS`, `MACOS`, or `SSH`) strictly from an unauthenticated
/// 1-line SSH server identification banner (`SSH-2.0-...`).
/// </summary>
public static class SshBannerClassifier
{
    private static readonly string[] LinuxTokens =
    [
        "ubuntu", "debian", "raspbian", "fedora", "centos", "rhel",
        "arch", "alpine", "nixos", "suse", "linux", "dropbear", "proxmox", "pve"
    ];

    private static readonly string[] MacTokens = ["darwin", "macos", "apple"];

    public static string ClassifyOsHint(string? banner)
    {
        if (string.IsNullOrWhiteSpace(banner))
        {
            return "SSH";
        }

        string trimmed = banner.Trim();
        if (!trimmed.StartsWith("SSH-", StringComparison.OrdinalIgnoreCase))
        {
            return "SSH";
        }

        string lower = trimmed.ToLowerInvariant();
        if (lower.Contains("windows", StringComparison.Ordinal) ||
            lower.Contains("win32", StringComparison.Ordinal))
        {
            return "WINDOWS";
        }

        foreach (string token in LinuxTokens)
        {
            if (lower.Contains(token, StringComparison.Ordinal))
            {
                return "LINUX";
            }
        }

        foreach (string token in MacTokens)
        {
            if (lower.Contains(token, StringComparison.Ordinal))
            {
                return "MACOS";
            }
        }

        return "SSH";
    }
}

/// <summary>
/// Parses Windows (`arp -a`) and macOS/BSD (`arp -an`) IPv4 neighbor cache outputs into sorted unique LAN IPs.
/// </summary>
public static class ArpTableParser
{
    public static IReadOnlyList<string> ParseIpv4Neighbors(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return Array.Empty<string>();
        }

        var unique = new Dictionary<uint, string>();

        foreach (string rawLine in output.Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 ||
                line.StartsWith("Interface:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Internet Address", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string lower = line.ToLowerInvariant();
            if (lower.Contains("(incomplete)", StringComparison.Ordinal) ||
                lower.Contains("ff-ff-ff-ff-ff-ff", StringComparison.Ordinal) ||
                lower.Contains("ff:ff:ff:ff:ff:ff", StringComparison.Ordinal) ||
                lower.Contains("00-00-00-00-00-00", StringComparison.Ordinal) ||
                lower.Contains("00:00:00:00:00:00", StringComparison.Ordinal))
            {
                continue;
            }

            string candidate;
            int openParen = line.IndexOf('(');
            int closeParen = openParen >= 0 ? line.IndexOf(')', openParen + 1) : -1;
            if (openParen >= 0 && closeParen > openParen + 1)
            {
                candidate = line.Substring(openParen + 1, closeParen - openParen - 1).Trim();
            }
            else
            {
                int sep = line.IndexOfAny([' ', '\t']);
                candidate = sep > 0 ? line[..sep] : line;
            }

            if (NetworkDiscoveryHelpers.TryParseIpv4UInt32(candidate, out uint value, out byte a, out byte b, out _, out byte d) &&
                NetworkDiscoveryHelpers.IsRoutableLanUnicastIpv4(a, b, d))
            {
                unique[value] = $"{a}.{b}.{(value >> 8) & 0xFF}.{d}";
            }
        }

        return unique
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .ToArray();
    }
}

/// <summary>
/// Enumerates bounded peer IPv4 targets within a local interface's subnet (clamped to `/24`)
/// for explicit user-triggered `Scan LAN` sweeps.
/// </summary>
public static class LanSubnetEnumerator
{
    public static IReadOnlyList<string> EnumerateScanTargets(string? localIpv4, string? subnetMask, int maxHosts = 254)
    {
        if (maxHosts <= 0 ||
            !NetworkDiscoveryHelpers.TryParseIpv4UInt32(localIpv4, out uint local, out byte la, out byte lb, out _, out byte ld) ||
            !NetworkDiscoveryHelpers.TryParseIpv4UInt32(subnetMask, out uint mask, out _, out _, out _, out _))
        {
            return Array.Empty<string>();
        }

        if (!NetworkDiscoveryHelpers.IsRoutableLanUnicastIpv4(la, lb, ld))
        {
            return Array.Empty<string>();
        }

        // Validate contiguous CIDR mask and reject /0, /31, and /32
        if (mask == 0)
        {
            return Array.Empty<string>();
        }

        uint inverted = ~mask;
        if ((inverted & (inverted + 1)) != 0)
        {
            return Array.Empty<string>();
        }

        int prefixLen = CountSetBits(mask);
        if (prefixLen >= 31)
        {
            return Array.Empty<string>();
        }

        // Clamp large subnets (/16, /20, etc.) to the local /24 window around localIpv4
        uint effectiveMask = prefixLen < 24 ? 0xFFFFFF00u : mask;
        uint scanNetwork = local & effectiveMask;
        uint scanBroadcast = scanNetwork | (~effectiveMask);

        uint trueNetwork = local & mask;
        uint trueBroadcast = trueNetwork | (~mask);

        var targets = new List<string>(Math.Min(maxHosts, 254));
        for (uint ip = scanNetwork + 1; ip < scanBroadcast && targets.Count < maxHosts; ip++)
        {
            if (ip == local || ip == trueNetwork || ip == trueBroadcast)
            {
                continue;
            }

            targets.Add($"{(ip >> 24) & 0xFF}.{(ip >> 16) & 0xFF}.{(ip >> 8) & 0xFF}.{ip & 0xFF}");
        }

        return targets;
    }

    private static int CountSetBits(uint value)
    {
        int count = 0;
        while (value != 0)
        {
            count += (int)(value & 1u);
            value >>= 1;
        }
        return count;
    }
}

/// <summary>
/// Pure discovery utilities: manual SSH target parsing (bare aliases + `user@host[:port]`),
/// Avahi workstation label cleanup, and IPv4 validation.
/// </summary>
public static class NetworkDiscoveryHelpers
{
    /// <summary>
    /// Parses a manual SSH install target entered in the Device Selector, supporting bare aliases (`pve`),
    /// `user@host`, `host:port`, and `user@host:port` without altering `RemoteEndpointHelpers.TryParseEndpoint`.
    /// </summary>
    public static bool TryParseManualSshTarget(string? input, out ManualSshTarget target)
    {
        target = new ManualSshTarget(string.Empty, null, 22);
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        foreach (char c in trimmed)
        {
            if (char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        string? username = null;
        string hostPart = trimmed;

        int atIdx = trimmed.IndexOf('@');
        if (atIdx >= 0)
        {
            if (atIdx == 0 || atIdx == trimmed.Length - 1 || trimmed.IndexOf('@', atIdx + 1) >= 0)
            {
                return false;
            }

            string rawUser = trimmed[..atIdx];
            if (!IsValidUsername(rawUser))
            {
                return false;
            }

            username = rawUser;
            hostPart = trimmed[(atIdx + 1)..];
        }

        int sshPort = 22;
        bool hasExplicitPort = false;
        string host;

        if (hostPart.StartsWith('['))
        {
            int close = hostPart.IndexOf(']');
            if (close <= 1)
            {
                return false;
            }

            host = hostPart.Substring(1, close - 1);
            if (!IsValidIpv6Token(host))
            {
                return false;
            }

            if (close < hostPart.Length - 1)
            {
                if (hostPart[close + 1] != ':')
                {
                    return false;
                }

                if (!int.TryParse(hostPart[(close + 2)..], NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPort) ||
                    parsedPort is < 1 or > 65535)
                {
                    return false;
                }

                sshPort = parsedPort;
                hasExplicitPort = true;
            }
        }
        else
        {
            int colonIdx = hostPart.LastIndexOf(':');
            if (colonIdx >= 0)
            {
                if (colonIdx == 0 || hostPart.IndexOf(':') != colonIdx)
                {
                    return false;
                }

                string portStr = hostPart[(colonIdx + 1)..];
                if (!int.TryParse(portStr, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPort) ||
                    parsedPort is < 1 or > 65535)
                {
                    return false;
                }

                host = hostPart[..colonIdx];
                sshPort = parsedPort;
                hasExplicitPort = true;
            }
            else
            {
                host = hostPart;
            }

            if (!IsValidSshHostToken(host))
            {
                return false;
            }

            // Require at least 2 characters for bare host tokens and skip bare "local" filter queries
            if (username is null && !hasExplicitPort)
            {
                if (host.Length < 2 || host.Equals("local", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        target = new ManualSshTarget(host, username, sshPort);
        return true;
    }

    /// <summary>
    /// Strips Avahi MAC address suffixes (`host [aa:bb:cc:dd:ee:ff]`) and trailing `.local` from workstation names.
    /// </summary>
    public static string CleanWorkstationName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        string s = rawName.Trim();
        int bracketOpen = s.LastIndexOf('[');
        if (bracketOpen > 0 && s.EndsWith(']'))
        {
            string inside = s.Substring(bracketOpen + 1, s.Length - bracketOpen - 2).Trim();
            if (LooksLikeMacAddress(inside))
            {
                s = s[..bracketOpen].Trim();
            }
        }

        s = s.TrimEnd('.');
        if (s.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && s.Length > 6)
        {
            s = s[..^6];
        }

        return s.Trim();
    }

    /// <summary>
    /// Extracts the hostname from a Tessel agent leaf certificate Subject (`CN=Tessel Agent (&lt;host&gt;)`).
    /// </summary>
    public static bool TryExtractTesselAgentSubjectHostname(string? subject, out string hostname)
    {
        hostname = string.Empty;
        if (string.IsNullOrWhiteSpace(subject))
        {
            return false;
        }

        const string marker = "Tessel Agent (";
        int idx = subject.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return false;
        }

        int start = idx + marker.Length;
        int end = subject.IndexOf(')', start);
        if (end <= start)
        {
            return false;
        }

        hostname = subject.Substring(start, end - start).Trim();
        return hostname.Length > 0;
    }

    public static bool IsIpLiteral(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string s = value.Trim();
        return TryParseIpv4UInt32(s, out _, out _, out _, out _, out _) || s.Contains(':', StringComparison.Ordinal);
    }

    public static bool TryParseIpv4UInt32(string? raw, out uint value, out byte a, out byte b, out byte c, out byte d)
    {
        value = 0;
        a = b = c = d = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string[] parts = raw.Trim().Split('.');
        if (parts.Length != 4)
        {
            return false;
        }

        if (!byte.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out a) ||
            !byte.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out b) ||
            !byte.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out c) ||
            !byte.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out d))
        {
            return false;
        }

        value = ((uint)a << 24) | ((uint)b << 16) | ((uint)c << 8) | d;
        return true;
    }

    public static bool IsRoutableLanUnicastIpv4(byte a, byte b, byte d)
    {
        if (a == 0 || a == 127 || a >= 224)
        {
            return false;
        }

        if (a == 169 && b == 254)
        {
            return false;
        }

        if (d == 0 || d == 255)
        {
            return false;
        }

        return true;
    }

    private static bool LooksLikeMacAddress(string s)
    {
        string[] parts = s.Split([':', '-']);
        if (parts.Length != 6)
        {
            return false;
        }

        foreach (string part in parts)
        {
            if (part.Length is < 1 or > 2)
            {
                return false;
            }
            foreach (char ch in part)
            {
                if (!Uri.IsHexDigit(ch))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static bool IsValidUsername(string user)
    {
        if (user.Length == 0 || user.Length > 64)
        {
            return false;
        }

        foreach (char c in user)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsValidSshHostToken(string host)
    {
        if (host.Length == 0 || host.Length > 253)
        {
            return false;
        }

        if (host[0] is '-' or '.' || host[^1] is '-' or '.' || host.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in host)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsValidIpv6Token(string host)
    {
        if (host.Length < 2 || !host.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in host)
        {
            if (!(Uri.IsHexDigit(c) || c == ':'))
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>
/// Deterministically deduplicates and enriches discovered SSH-installable hosts across
/// `SSH Config`, `mDNS`, and on-demand `LAN` probes.
/// </summary>
public static class LanHostMerger
{
    private sealed class HostGroup
    {
        public string Hostname = string.Empty;
        public string Host = string.Empty;
        public int SshPort = 22;
        public string OsHint = "SSH";
        public string? SshUsername;
        public bool HasSshConfig;
        public bool HasMdns;
        public bool HasLan;
        public readonly List<string> Aliases = new();
        public readonly HashSet<string> AliasSet = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> MatchKeys = new(StringComparer.OrdinalIgnoreCase);

        public void AddAlias(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            string clean = value.Trim();
            if (AliasSet.Add(clean))
            {
                Aliases.Add(clean);
            }
            AddMatchKey(clean);
        }

        public void AddMatchKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            string clean = value.Trim().TrimEnd('.');
            if (clean.Length == 0) return;
            MatchKeys.Add(clean);
            if (clean.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && clean.Length > 6)
            {
                MatchKeys.Add(clean[..^6]);
            }
        }

        public string BuildSourceLabel()
        {
            var parts = new List<string>(3);
            if (HasSshConfig) parts.Add("SSH Config");
            if (HasMdns) parts.Add("mDNS");
            if (HasLan) parts.Add("LAN");
            return parts.Count > 0 ? string.Join(" • ", parts) : "LAN";
        }
    }

    public static IReadOnlyList<DiscoveredLanHost> Merge(IEnumerable<DiscoveredLanHost>? hosts)
    {
        if (hosts is null)
        {
            return Array.Empty<DiscoveredLanHost>();
        }

        // Order incoming entries deterministically by source priority: SSH Config -> mDNS -> LAN
        var ordered = hosts
            .Where(h => h is not null && !string.IsNullOrWhiteSpace(h.Host))
            .OrderBy(h => SourcePriority(h.Source))
            .ThenBy(h => h.Hostname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.Host, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.SshPort)
            .ToArray();

        var groups = new List<HostGroup>();

        foreach (DiscoveredLanHost item in ordered)
        {
            int port = item.SshPort is >= 1 and <= 65535 ? item.SshPort : 22;
            var itemKeys = ExtractKeys(item);

            HostGroup? target = groups.FirstOrDefault(g =>
                g.SshPort == port &&
                itemKeys.Any(k => g.MatchKeys.Contains(k)));

            if (target is null)
            {
                target = new HostGroup
                {
                    Hostname = string.IsNullOrWhiteSpace(item.Hostname) ? item.Host.Trim() : item.Hostname.Trim(),
                    Host = item.Host.Trim(),
                    SshPort = port,
                    OsHint = NormalizeOsHint(item.OsHint),
                    SshUsername = string.IsNullOrWhiteSpace(item.SshUsername) ? null : item.SshUsername.Trim()
                };
                groups.Add(target);
            }
            else
            {
                // Prefer friendly non-IP display names; keep higher-priority SSH Config display names
                string incomingName = string.IsNullOrWhiteSpace(item.Hostname) ? item.Host.Trim() : item.Hostname.Trim();
                if (NetworkDiscoveryHelpers.IsIpLiteral(target.Hostname) && !NetworkDiscoveryHelpers.IsIpLiteral(incomingName))
                {
                    target.Hostname = incomingName;
                }

                // Prefer concrete IP address if current host is not an IP and incoming is an IP
                string incomingHost = item.Host.Trim();
                if (!NetworkDiscoveryHelpers.IsIpLiteral(target.Host) && NetworkDiscoveryHelpers.IsIpLiteral(incomingHost))
                {
                    target.Host = incomingHost;
                }

                // Upgrade generic SSH tag to specific OS hint (LINUX / WINDOWS / MACOS)
                string incomingOs = NormalizeOsHint(item.OsHint);
                if (target.OsHint == "SSH" && incomingOs != "SSH")
                {
                    target.OsHint = incomingOs;
                }

                if (string.IsNullOrWhiteSpace(target.SshUsername) && !string.IsNullOrWhiteSpace(item.SshUsername))
                {
                    target.SshUsername = item.SshUsername.Trim();
                }
            }

            ApplySourceFlags(target, item.Source);
            target.AddMatchKey(item.Host);
            target.AddMatchKey(item.Hostname);
            if (item.Aliases is not null)
            {
                foreach (string alias in item.Aliases)
                {
                    target.AddAlias(alias);
                }
            }
            if (!NetworkDiscoveryHelpers.IsIpLiteral(item.Hostname))
            {
                target.AddAlias(item.Hostname);
            }
        }

        return groups
            .Select(g => new DiscoveredLanHost(
                Hostname: g.Hostname,
                Host: g.Host,
                SshPort: g.SshPort,
                OsHint: g.OsHint,
                SshUsername: g.SshUsername,
                Source: g.BuildSourceLabel(),
                Aliases: g.Aliases.Count > 0 ? g.Aliases.ToArray() : null))
            .OrderBy(h => h.Hostname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.Host, StringComparer.OrdinalIgnoreCase)
            .ThenBy(h => h.SshPort)
            .ToArray();
    }

    private static int SourcePriority(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return 2;
        if (source.Contains("SSH Config", StringComparison.OrdinalIgnoreCase)) return 0;
        if (source.Contains("mDNS", StringComparison.OrdinalIgnoreCase) ||
            source.Contains("Bonjour", StringComparison.OrdinalIgnoreCase)) return 1;
        return 2;
    }

    private static void ApplySourceFlags(HostGroup group, string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            group.HasLan = true;
            return;
        }

        bool matchedAny = false;
        if (source.Contains("SSH Config", StringComparison.OrdinalIgnoreCase))
        {
            group.HasSshConfig = true;
            matchedAny = true;
        }
        if (source.Contains("mDNS", StringComparison.OrdinalIgnoreCase) ||
            source.Contains("Bonjour", StringComparison.OrdinalIgnoreCase))
        {
            group.HasMdns = true;
            matchedAny = true;
        }
        if (source.Contains("LAN", StringComparison.OrdinalIgnoreCase))
        {
            group.HasLan = true;
            matchedAny = true;
        }
        if (!matchedAny)
        {
            group.HasLan = true;
        }
    }

    private static string NormalizeOsHint(string? hint)
    {
        if (string.IsNullOrWhiteSpace(hint)) return "SSH";
        return hint.Trim().ToUpperInvariant() switch
        {
            "LINUX" => "LINUX",
            "WINDOWS" => "WINDOWS",
            "MACOS" or "DARWIN" => "MACOS",
            _ => "SSH"
        };
    }

    private static HashSet<string> ExtractKeys(DiscoveredLanHost host)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddKey(keys, host.Host);
        AddKey(keys, host.Hostname);
        if (host.Aliases is not null)
        {
            foreach (string alias in host.Aliases)
            {
                AddKey(keys, alias);
            }
        }
        return keys;
    }

    private static void AddKey(HashSet<string> keys, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        string clean = value.Trim().TrimEnd('.');
        if (clean.Length == 0) return;
        keys.Add(clean);
        if (clean.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && clean.Length > 6)
        {
            keys.Add(clean[..^6]);
        }
    }
}
