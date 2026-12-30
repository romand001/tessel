using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tessel.Core;

/// <summary>
/// Shared per-IP authentication failure throttling policy enforced identically across Windows,
/// Linux, and macOS headless agents.
/// </summary>
public static class AuthThrottlePolicy
{
    public const int WindowSeconds = 60;
    public const int DelayThreshold = 5;
    public const int RateLimitThreshold = 10;
    public const int StepDelayMs = 500;
    public const int MaxDelayMs = 5000;

    /// <summary>
    /// Evaluates the required backoff delay (ms) and whether the peer has hit the hard rate limit
    /// for the given recent failure count within <see cref="WindowSeconds"/>.
    /// </summary>
    public static (int DelayMs, bool IsRateLimited) Evaluate(int failureCount)
    {
        if (failureCount < DelayThreshold)
        {
            return (0, false);
        }

        int delayMs = Math.Min(MaxDelayMs, failureCount * StepDelayMs);
        bool rateLimited = failureCount >= RateLimitThreshold;
        return (delayMs, rateLimited);
    }
}

/// <summary>
/// Semantic version comparison helper determining whether a connected remote agent is older than
/// the desktop application version.
/// </summary>
public static class AgentVersionComparer
{
    private static readonly Regex SemVerRegex = new(
        @"^v?(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)(?:-(?<pre>[0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Returns true when both versions parse as SemVer and <paramref name="agentVersion"/> is strictly
    /// older than <paramref name="appVersion"/>.
    /// </summary>
    public static bool IsUpdateAvailable(string? agentVersion, string? appVersion)
    {
        if (!TryParse(agentVersion, out var agent) || !TryParse(appVersion, out var app))
        {
            return false;
        }

        if (agent.Major != app.Major) return agent.Major < app.Major;
        if (agent.Minor != app.Minor) return agent.Minor < app.Minor;
        if (agent.Patch != app.Patch) return agent.Patch < app.Patch;

        // A prerelease (e.g. 1.0.0-rc.1) is older than the final release (1.0.0)
        bool agentHasPre = !string.IsNullOrEmpty(agent.Prerelease);
        bool appHasPre = !string.IsNullOrEmpty(app.Prerelease);
        if (agentHasPre && !appHasPre) return true;
        if (!agentHasPre && appHasPre) return false;
        if (!agentHasPre) return false;

        return string.CompareOrdinal(agent.Prerelease, app.Prerelease) < 0;
    }

    private static bool TryParse(string? raw, out (int Major, int Minor, int Patch, string Prerelease) parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        Match m = SemVerRegex.Match(raw.Trim());
        if (!m.Success) return false;

        if (!int.TryParse(m.Groups["major"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int major) ||
            !int.TryParse(m.Groups["minor"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minor) ||
            !int.TryParse(m.Groups["patch"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int patch))
        {
            return false;
        }

        parsed = (major, minor, patch, m.Groups["pre"].Value);
        return true;
    }
}

/// <summary>
/// Parsed output of `tessel-agent status` used to auto-pair immediately after an SSH install/update.
/// </summary>
public sealed record ParsedAgentStatus(
    string Hostname,
    string AgentId,
    int Port,
    string FingerprintSha256,
    string Token);

/// <summary>
/// Request payload for installing or updating `tessel-agent` on a remote host via SSH.
/// </summary>
public sealed record RemoteDeployRequest(
    string Host,
    string Username,
    int SshPort = 22,
    int AgentPort = TesselWireConstants.DefaultPort,
    string TargetVersion = RemoteAgentDeployer.DefaultAppVersion,
    string? LocalArchivePath = null,
    string? ReleaseRepo = null);

/// <summary>
/// Result of an SSH remote agent install or update run.
/// </summary>
public sealed record RemoteDeployResult(
    bool Success,
    string Summary,
    ParsedAgentStatus? Status,
    string RawOutput);

/// <summary>
/// Service abstraction executing remote SSH install/update workflows so ViewModels stay unit-testable.
/// </summary>
public interface IRemoteAgentDeployerService
{
    Task<RemoteDeployResult> DeployViaSshAsync(
        RemoteDeployRequest request,
        IProgress<string>? progress = null,
        CancellationToken ct = default);
}

/// <summary>
/// Classified result of the initial `uname -s` SSH OS detection probe.
/// </summary>
public enum SshOsProbeOutcome
{
    Posix,
    Windows,
    TransportError
}

/// <summary>
/// Pure helper building verified GitHub Release URLs, parsing `SHA256SUMS.txt` and `tessel-agent status`,
/// and generating POSIX SSH install/update scripts and copyable one-liners.
/// </summary>
public static class RemoteAgentDeployer
{
    public const string DefaultReleaseRepo = "romand001/tessel";
    public const string DefaultAppVersion = "0.7.0";

    /// <summary>
    /// Builds hardened OpenSSH arguments for the non-interactive `uname -s` OS detection probe.
    /// Includes `-n` so OpenSSH never attempts to read from stdin in headless/GUI processes.
    /// </summary>
    public static string[] BuildSshProbeArguments(int sshPort, string userHost) =>
        BuildSshCommandArguments(sshPort, userHost, disableStdin: true, "uname -s");

    /// <summary>
    /// Builds hardened OpenSSH arguments for executing a remote command with optional `-n` stdin redirect
    /// and keepalive timeouts to prevent half-open hangs.
    /// </summary>
    public static string[] BuildSshCommandArguments(
        int sshPort,
        string userHost,
        bool disableStdin,
        params string[] remoteArgs)
    {
        int clampedPort = sshPort is >= 1 and <= 65535 ? sshPort : 22;
        var args = new List<string>(13 + remoteArgs.Length);
        if (disableStdin)
        {
            args.Add("-n");
        }
        args.Add("-p");
        args.Add(clampedPort.ToString(CultureInfo.InvariantCulture));
        args.Add("-o");
        args.Add("BatchMode=yes");
        args.Add("-o");
        args.Add("StrictHostKeyChecking=accept-new");
        args.Add("-o");
        args.Add("ConnectTimeout=10");
        args.Add("-o");
        args.Add("ServerAliveInterval=5");
        args.Add("-o");
        args.Add("ServerAliveCountMax=3");
        args.Add(userHost);
        foreach (string remoteArg in remoteArgs)
        {
            args.Add(remoteArg);
        }
        return args.ToArray();
    }

    /// <summary>
    /// Builds hardened OpenSSH `scp` arguments for uploading a local agent archive.
    /// </summary>
    public static string[] BuildScpUploadArguments(int sshPort, string localArchivePath, string remoteSpec)
    {
        int clampedPort = sshPort is >= 1 and <= 65535 ? sshPort : 22;
        return
        [
            "-P", clampedPort.ToString(CultureInfo.InvariantCulture),
            "-o", "BatchMode=yes",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "ConnectTimeout=10",
            "-o", "ServerAliveInterval=5",
            "-o", "ServerAliveCountMax=3",
            localArchivePath,
            remoteSpec
        ];
    }

    /// <summary>
    /// Classifies the outcome of the `uname -s` SSH OS probe into POSIX, Windows, or SSH transport failure.
    /// OpenSSH exits with code 255 (and local launch failures return negative codes) on transport/auth errors,
    /// whereas Windows shells reject `uname` with non-255 exit codes (e.g., 1 or 9009) or MSYS/Cygwin output.
    /// </summary>
    public static SshOsProbeOutcome ClassifyOsProbeResult(int exitCode, string? stdout, string? stderr)
    {
        if (exitCode < 0 || exitCode == 255)
        {
            return SshOsProbeOutcome.TransportError;
        }

        string output = stdout ?? string.Empty;
        if (exitCode == 0 &&
            (output.Contains("Linux", StringComparison.OrdinalIgnoreCase) ||
             output.Contains("Darwin", StringComparison.OrdinalIgnoreCase)))
        {
            return SshOsProbeOutcome.Posix;
        }

        return SshOsProbeOutcome.Windows;
    }

    /// <summary>
    /// Resolves the canonical GitHub Release filename for a standalone headless `tessel-agent` binary.
    /// </summary>
    public static string? BuildReleaseAssetName(string osKind, string arch, string version)
    {
        string cleanVer = (version ?? string.Empty).Trim().TrimStart('v', 'V');
        if (string.IsNullOrWhiteSpace(cleanVer)) return null;

        string os = (osKind ?? string.Empty).Trim().ToLowerInvariant();
        string a = (arch ?? string.Empty).Trim().ToLowerInvariant();

        return os switch
        {
            "linux" => a switch
            {
                "x86_64" or "amd64" or "x64" => $"tessel-agent-v{cleanVer}-Linux-x86_64.tar.gz",
                "aarch64" or "arm64" => $"tessel-agent-v{cleanVer}-Linux-aarch64.tar.gz",
                _ => null
            },
            "macos" or "darwin" => a switch
            {
                "arm64" or "aarch64" => $"tessel-agent-v{cleanVer}-macOS-arm64.tar.gz",
                _ => null
            },
            "windows" or "win32" or "win64" => a switch
            {
                "x64" or "x86_64" or "amd64" => $"tessel-agent-v{cleanVer}-Windows-x64.zip",
                _ => null
            },
            _ => null
        };
    }

    public static string BuildReleaseBaseUrl(string version, string? repo = null)
    {
        string cleanVer = (version ?? DefaultAppVersion).Trim().TrimStart('v', 'V');
        string cleanRepo = string.IsNullOrWhiteSpace(repo) ? DefaultReleaseRepo : repo.Trim();
        return $"https://github.com/{cleanRepo}/releases/download/v{cleanVer}";
    }

    /// <summary>
    /// Parses a GNU `sha256sum`-format `SHA256SUMS.txt` file into filename -> lowercase hex SHA-256.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string content)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(content)) return result;

        foreach (string rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            int sep = line.IndexOfAny([' ', '\t']);
            if (sep <= 0) continue;

            string hash = line[..sep].Trim().ToLowerInvariant();
            string file = line[(sep + 1)..].Trim().TrimStart('*');
            if (hash.Length == 64 && hash.All(Uri.IsHexDigit) && !string.IsNullOrWhiteSpace(file))
            {
                result[file] = hash;
            }
        }

        return result;
    }

    /// <summary>
    /// Parses the stdout emitted by `tessel-agent status` into structured auto-pairing fields.
    /// </summary>
    public static ParsedAgentStatus? ParseAgentStatusOutput(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return null;

        string? hostname = null;
        string? agentId = null;
        int port = TesselWireConstants.DefaultPort;
        string? fingerprint = null;
        string? token = null;

        foreach (string rawLine in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (TryReadField(line, "Hostname:", out string val)) hostname = val;
            else if (TryReadField(line, "Agent ID:", out val)) agentId = val;
            else if (TryReadField(line, "Fingerprint:", out val)) fingerprint = RemoteEndpointHelpers.NormalizeFingerprint(val);
            else if (TryReadField(line, "Token:", out val)) token = val;
            else if (TryReadField(line, "Listen:", out val))
            {
                int colon = val.LastIndexOf(':');
                if (colon > 0 && int.TryParse(val[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPort) &&
                    parsedPort is >= 1 and <= 65535)
                {
                    port = parsedPort;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(agentId) ||
            string.IsNullOrWhiteSpace(fingerprint) ||
            string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        return new ParsedAgentStatus(
            string.IsNullOrWhiteSpace(hostname) ? agentId : hostname,
            agentId,
            port,
            fingerprint,
            token);
    }

    /// <summary>
    /// Extracts the active Linux firewall name (e.g., `ufw` or `firewalld`) when the POSIX deploy
    /// script detects that the configured agent TCP port is not allowed through the host firewall.
    /// </summary>
    public static string? ParseFirewallWarning(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return null;

        foreach (string rawLine in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (TryReadField(line, "TESSEL_FIREWALL_BLOCKED=", out string fw))
            {
                return fw;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds a self-contained POSIX shell install/update script executed on Linux or macOS over SSH.
    /// Always emits strictly LF (`\n`) line endings so Windows hosts never break POSIX `/bin/sh`,
    /// verifies SHA-256 against `SHA256SUMS.txt` (or extracts an uploaded local archive), bootstraps
    /// identity via `tessel-agent status` before starting the service, and checks host firewalls read-only.
    /// </summary>
    public static string BuildPosixSshInstallScript(
        string version,
        int agentPort = TesselWireConstants.DefaultPort,
        string? repo = null,
        string? uploadedArchivePath = null)
    {
        string cleanVer = (version ?? DefaultAppVersion).Trim().TrimStart('v', 'V');
        int port = agentPort is >= 1 and <= 65535 ? agentPort : TesselWireConstants.DefaultPort;
        string baseUrl = BuildReleaseBaseUrl(cleanVer, repo);

        // Use explicit LF line endings so streaming from Windows into POSIX `sh -s` never fails on CR
        var lines = new List<string>
        {
            "set -eu",
            "OS=$(uname -s)",
            "ARCH=$(uname -m)",
            "WORK_DIR=$(mktemp -d)",
            "trap 'rm -rf \"$WORK_DIR\"' EXIT"
        };

        if (!string.IsNullOrWhiteSpace(uploadedArchivePath))
        {
            string escaped = uploadedArchivePath.Replace("'", "'\"'\"'");
            lines.Add($"ARCHIVE='{escaped}'");
        }
        else
        {
            lines.AddRange([
                "case \"$OS:$ARCH\" in",
                $"  Linux:x86_64|Linux:amd64) ASSET=\"tessel-agent-v{cleanVer}-Linux-x86_64.tar.gz\" ;;",
                $"  Linux:aarch64|Linux:arm64) ASSET=\"tessel-agent-v{cleanVer}-Linux-aarch64.tar.gz\" ;;",
                $"  Darwin:arm64|Darwin:aarch64) ASSET=\"tessel-agent-v{cleanVer}-macOS-arm64.tar.gz\" ;;",
                "  *) echo \"Unsupported OS/arch: $OS/$ARCH\" >&2; exit 1 ;;",
                "esac",
                $"BASE_URL=\"{baseUrl}\"",
                "ARCHIVE=\"$WORK_DIR/$ASSET\"",
                "SUMS=\"$WORK_DIR/SHA256SUMS.txt\"",
                "curl -fsSL \"$BASE_URL/$ASSET\" -o \"$ARCHIVE\"",
                "curl -fsSL \"$BASE_URL/SHA256SUMS.txt\" -o \"$SUMS\"",
                "EXPECTED=$(awk -v asset=\"$ASSET\" '{ sub(/\\r$/, \"\"); f=$2; sub(/^\\*/, \"\", f); if (f == asset) { print tolower($1); exit } }' \"$SUMS\")",
                "if [ -z \"$EXPECTED\" ]; then echo \"Checksum missing for $ASSET\" >&2; exit 1; fi",
                "if command -v sha256sum >/dev/null 2>&1; then ACTUAL=$(sha256sum \"$ARCHIVE\" | awk '{print tolower($1)}'); else ACTUAL=$(shasum -a 256 \"$ARCHIVE\" | awk '{print tolower($1)}'); fi",
                "if [ \"$EXPECTED\" != \"$ACTUAL\" ]; then echo \"SHA-256 mismatch for $ASSET\" >&2; exit 1; fi"
            ]);
        }

        lines.AddRange([
            "tar -xzf \"$ARCHIVE\" -C \"$WORK_DIR\"",
            "BIN=$(find \"$WORK_DIR\" -type f -name tessel-agent | head -n 1)",
            "if [ -z \"$BIN\" ]; then echo \"tessel-agent binary not found in archive\" >&2; exit 1; fi",
            "chmod 0755 \"$BIN\"",
            "if [ \"$OS\" = \"Linux\" ]; then",
            "  SUDO=\"\"",
            "  CAN_ELEVATE=0",
            "  if [ \"$(id -u)\" -eq 0 ]; then",
            "    CAN_ELEVATE=1",
            "  elif command -v sudo >/dev/null 2>&1 && sudo -n true 2>/dev/null; then",
            "    SUDO=\"sudo -n\"",
            "    CAN_ELEVATE=1",
            "  fi",
            "  if [ \"$CAN_ELEVATE\" -eq 1 ] && command -v systemctl >/dev/null 2>&1 && [ -d /run/systemd/system ] && $SUDO install -m 0755 \"$BIN\" /usr/local/bin/tessel-agent 2>/dev/null; then",
            "    $SUDO groupadd --system tessel-agent 2>/dev/null || true",
            "    $SUDO useradd --system --gid tessel-agent --no-create-home --shell /usr/sbin/nologin tessel-agent 2>/dev/null || true",
            "    $SUDO install -d -m 0700 -o tessel-agent -g tessel-agent /var/lib/tessel-agent",
            "    cat <<'UNIT' | $SUDO tee /etc/systemd/system/tessel-agent.service >/dev/null",
            "[Unit]",
            "Description=Tessel Headless Telemetry Agent (tessel-wire/1)",
            "After=network-online.target",
            "Wants=network-online.target",
            "[Service]",
            "Type=simple",
            $"ExecStart=/usr/local/bin/tessel-agent --bind 0.0.0.0 --port {port} --config-dir /var/lib/tessel-agent",
            "Restart=on-failure",
            "RestartSec=3",
            "User=tessel-agent",
            "Group=tessel-agent",
            "StateDirectory=tessel-agent",
            "StateDirectoryMode=0700",
            "NoNewPrivileges=true",
            "ProtectSystem=strict",
            "ProtectHome=true",
            "PrivateTmp=true",
            "[Install]",
            "WantedBy=multi-user.target",
            "UNIT",
            "    if [ \"$(id -u)\" -eq 0 ]; then",
            $"      su -s /bin/sh tessel-agent -c \"/usr/local/bin/tessel-agent status --port {port} --config-dir /var/lib/tessel-agent\"",
            "    elif sudo -n -u tessel-agent true 2>/dev/null; then",
            $"      sudo -n -u tessel-agent /usr/local/bin/tessel-agent status --port {port} --config-dir /var/lib/tessel-agent",
            "    else",
            $"      $SUDO su -s /bin/sh tessel-agent -c \"/usr/local/bin/tessel-agent status --port {port} --config-dir /var/lib/tessel-agent\"",
            "    fi",
            "    $SUDO systemctl daemon-reload",
            "    $SUDO systemctl enable tessel-agent",
            "    $SUDO systemctl restart tessel-agent",
            "  else",
            "    echo \"TESSEL_DEPLOY_MODE=user-fallback\"",
            "    mkdir -p \"$HOME/.local/bin\"",
            "    pkill -x tessel-agent 2>/dev/null || true",
            "    install -m 0755 \"$BIN\" \"$HOME/.local/bin/tessel-agent\"",
            $"    \"$HOME/.local/bin/tessel-agent\" status --port {port}",
            $"    nohup \"$HOME/.local/bin/tessel-agent\" --port {port} >/tmp/tessel-agent.log 2>&1 </dev/null &",
            "  fi",
            "  FW_BLOCKED=\"\"",
            "  if command -v ufw >/dev/null 2>&1; then",
            "    UFW_OUT=$($SUDO ufw status 2>/dev/null || true)",
            "    if printf '%s\\n' \"$UFW_OUT\" | grep -qi '^Status: active'; then",
            $"      if ! printf '%s\\n' \"$UFW_OUT\" | grep -Eq \"(^|[[:space:]]){port}(/tcp)?([[:space:]]|$).*ALLOW\"; then",
            "        FW_BLOCKED=\"ufw\"",
            "      fi",
            "    fi",
            "  fi",
            "  if [ -z \"$FW_BLOCKED\" ] && command -v firewall-cmd >/dev/null 2>&1; then",
            "    if $SUDO firewall-cmd --state >/dev/null 2>&1; then",
            $"      if ! $SUDO firewall-cmd --query-port={port}/tcp >/dev/null 2>&1; then",
            "        FW_BLOCKED=\"firewalld\"",
            "      fi",
            "    fi",
            "  fi",
            "  if [ -n \"$FW_BLOCKED\" ]; then",
            "    echo \"TESSEL_FIREWALL_BLOCKED=$FW_BLOCKED\"",
            "  fi",
            "elif [ \"$OS\" = \"Darwin\" ]; then",
            "  mkdir -p \"$HOME/.local/bin\" \"$HOME/Library/LaunchAgents\"",
            "  PLIST=\"$HOME/Library/LaunchAgents/com.tessel.agent.plist\"",
            "  launchctl unload \"$PLIST\" 2>/dev/null || true",
            "  install -m 0755 \"$BIN\" \"$HOME/.local/bin/tessel-agent\"",
            "  cat <<PLIST > \"$PLIST\"",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
            "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">",
            "<plist version=\"1.0\"><dict>",
            "  <key>Label</key><string>com.tessel.agent</string>",
            $"  <key>ProgramArguments</key><array><string>$HOME/.local/bin/tessel-agent</string><string>--port</string><string>{port}</string></array>",
            "  <key>RunAtLoad</key><true/><key>KeepAlive</key><true/>",
            "</dict></plist>",
            "PLIST",
            $"  \"$HOME/.local/bin/tessel-agent\" status --port {port}",
            "  launchctl load -w \"$PLIST\"",
            "fi"
        ]);

        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// Builds a self-contained PowerShell install/update script for Windows OpenSSH targets.
    /// Downloads the Windows x64 `tessel-agent` zip, verifies SHA-256 against `SHA256SUMS.txt`
    /// (or uses an uploaded zip), restarts the scheduled task/background process, and prints `tessel-agent status`.
    /// </summary>
    public static string BuildWindowsSshPowerShellScript(
        string version,
        int agentPort = TesselWireConstants.DefaultPort,
        string? repo = null,
        string? uploadedArchivePath = null)
    {
        string cleanVer = (version ?? DefaultAppVersion).Trim().TrimStart('v', 'V');
        int port = agentPort is >= 1 and <= 65535 ? agentPort : TesselWireConstants.DefaultPort;
        string baseUrl = BuildReleaseBaseUrl(cleanVer, repo);
        string asset = $"tessel-agent-v{cleanVer}-Windows-x64.zip";

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine("$tmp = Join-Path $env:TEMP ('tessel-deploy-' + [Guid]::NewGuid().ToString('N'))");
        sb.AppendLine("New-Item -ItemType Directory -Force $tmp | Out-Null");
        sb.AppendLine("try {");
        if (!string.IsNullOrWhiteSpace(uploadedArchivePath))
        {
            string escaped = uploadedArchivePath.Replace("'", "''");
            sb.AppendLine($"  $zip = '{escaped}'");
        }
        else
        {
            sb.AppendLine($"  $zip = Join-Path $tmp '{asset}'");
            sb.AppendLine($"  $sums = Join-Path $tmp 'SHA256SUMS.txt'");
            sb.AppendLine($"  Invoke-WebRequest '{baseUrl}/{asset}' -OutFile $zip -UseBasicParsing");
            sb.AppendLine($"  Invoke-WebRequest '{baseUrl}/SHA256SUMS.txt' -OutFile $sums -UseBasicParsing");
            sb.AppendLine($"  $line = Get-Content $sums | Where-Object {{ $_ -match ' {Regex.Escape(asset)}$' }} | Select-Object -First 1");
            sb.AppendLine("  if (-not $line) { throw 'Checksum missing in SHA256SUMS.txt' }");
            sb.AppendLine("  $expected = ($line -split '\\s+')[0].ToLowerInvariant()");
            sb.AppendLine("  $actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()");
            sb.AppendLine("  if ($expected -ne $actual) { throw 'SHA-256 mismatch for Windows agent archive' }");
        }
        sb.AppendLine("  $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)");
        sb.AppendLine("  $installDir = if ($isAdmin) { Join-Path $env:ProgramFiles 'TesselAgent' } else { Join-Path $env:LOCALAPPDATA 'TesselAgent' }");
        sb.AppendLine("  $configDir = if ($isAdmin) { Join-Path $env:ProgramData 'TesselAgent' } else { Join-Path $env:LOCALAPPDATA 'TesselAgent\\config' }");
        sb.AppendLine("  Stop-Process -Name 'tessel-agent' -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("  New-Item -ItemType Directory -Force $installDir | Out-Null");
        sb.AppendLine("  Expand-Archive $zip -DestinationPath $installDir -Force");
        sb.AppendLine("  $exe = Join-Path $installDir 'tessel-agent.exe'");
        sb.AppendLine($"  & $exe status --port {port} --config-dir $configDir");
        sb.AppendLine("  if ($isAdmin) {");
        sb.AppendLine($"    $act = New-ScheduledTaskAction -Execute $exe -Argument \"--bind 0.0.0.0 --port {port} --config-dir `\"$configDir`\"\"");
        sb.AppendLine("    $trg = New-ScheduledTaskTrigger -AtStartup");
        sb.AppendLine("    $prn = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest");
        sb.AppendLine("    Register-ScheduledTask -TaskName 'TesselHeadlessAgent' -Action $act -Trigger $trg -Principal $prn -Force | Out-Null");
        sb.AppendLine("    Start-ScheduledTask -TaskName 'TesselHeadlessAgent'");
        sb.AppendLine("  } else {");
        sb.AppendLine("    Write-Output 'TESSEL_DEPLOY_MODE=user-fallback'");
        sb.AppendLine($"    Start-Process -FilePath $exe -ArgumentList '--bind','0.0.0.0','--port','{port}','--config-dir',$configDir -WindowStyle Hidden");
        sb.AppendLine("  }");
        sb.AppendLine("} finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }");
        return sb.ToString();
    }

    /// <summary>
    /// Builds a copyable one-line install/update command for targets without SSH access.
    /// </summary>
    public static string BuildCopyableOneLiner(
        string osKind,
        string version = DefaultAppVersion,
        int agentPort = TesselWireConstants.DefaultPort,
        string? repo = null)
    {
        string cleanVer = (version ?? DefaultAppVersion).Trim().TrimStart('v', 'V');
        int port = agentPort is >= 1 and <= 65535 ? agentPort : TesselWireConstants.DefaultPort;
        string baseUrl = BuildReleaseBaseUrl(cleanVer, repo);

        if (string.Equals(osKind, "windows", StringComparison.OrdinalIgnoreCase))
        {
            string asset = $"tessel-agent-v{cleanVer}-Windows-x64.zip";
            return $"$d=\"$env:ProgramFiles\\TesselAgent\"; New-Item -ItemType Directory -Force $d | Out-Null; " +
                   $"$z=\"$env:TEMP\\{asset}\"; Invoke-WebRequest \"{baseUrl}/{asset}\" -OutFile $z; " +
                   $"Expand-Archive $z -DestinationPath $d -Force; & \"$d\\tessel-agent.exe\" status --port {port}";
        }

        return $"curl -fsSL \"{baseUrl}/SHA256SUMS.txt\" >/dev/null && " +
               $"sh -c 'OS=$(uname -s); ARCH=$(uname -m); " +
               $"case \"$OS:$ARCH\" in Linux:x86_64) A=tessel-agent-v{cleanVer}-Linux-x86_64.tar.gz;; Linux:aarch64) A=tessel-agent-v{cleanVer}-Linux-aarch64.tar.gz;; Darwin:arm64) A=tessel-agent-v{cleanVer}-macOS-arm64.tar.gz;; *) echo Unsupported; exit 1;; esac; " +
               $"T=$(mktemp -d); curl -fsSL \"{baseUrl}/$A\" -o \"$T/$A\" && tar -xzf \"$T/$A\" -C \"$T\" && mkdir -p \"$HOME/.local/bin\" && install -m 0755 \"$T/tessel-agent\" \"$HOME/.local/bin/tessel-agent\" && \"$HOME/.local/bin/tessel-agent\" status --port {port}'";
    }

    private static bool TryReadField(string line, string prefix, out string value)
    {
        if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = line[prefix.Length..].Trim();
            return value.Length > 0;
        }
        value = string.Empty;
        return false;
    }
}

/// <summary>
/// Live SSH/SCP deployer invoking the OS native OpenSSH client (`ssh` / `scp`) with strict
/// argument-list separation and stdin script streaming (zero local shell quoting hazards).
/// </summary>
public sealed class SshRemoteAgentDeployerService : IRemoteAgentDeployerService
{
    public static readonly TimeSpan DefaultProbeTimeout = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(120);

    public async Task<RemoteDeployResult> DeployViaSshAsync(
        RemoteDeployRequest request,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Host))
        {
            return new RemoteDeployResult(false, "Target host is required.", null, string.Empty);
        }

        string userHost = string.IsNullOrWhiteSpace(request.Username)
            ? request.Host.Trim()
            : $"{request.Username.Trim()}@{request.Host.Trim()}";
        int sshPort = request.SshPort is >= 1 and <= 65535 ? request.SshPort : 22;

        // Probe whether the remote SSH host is POSIX (Linux/macOS) or Windows OpenSSH
        progress?.Report($"Detecting target OS on {userHost} via SSH...");
        (int probeExit, string probeOut, string probeErr, bool probeTimedOut) = await RunProcessAsync(
            "ssh",
            RemoteAgentDeployer.BuildSshProbeArguments(sshPort, userHost),
            stdinPayload: null,
            DefaultProbeTimeout,
            ct).ConfigureAwait(false);

        if (probeTimedOut)
        {
            return new RemoteDeployResult(
                false,
                $"Timed out detecting target OS on {userHost} via SSH after {(int)DefaultProbeTimeout.TotalSeconds}s.",
                null,
                probeErr);
        }

        SshOsProbeOutcome probeOutcome = RemoteAgentDeployer.ClassifyOsProbeResult(probeExit, probeOut, probeErr);
        if (probeOutcome == SshOsProbeOutcome.TransportError)
        {
            string reason = string.IsNullOrWhiteSpace(probeErr)
                ? $"SSH exited with code {probeExit}."
                : probeErr.Trim();
            string raw = string.IsNullOrWhiteSpace(probeErr) ? probeOut : probeErr;
            return new RemoteDeployResult(
                false,
                $"SSH connection failed while detecting target OS on {userHost}: {reason}",
                null,
                raw);
        }

        bool isWindowsTarget = probeOutcome == SshOsProbeOutcome.Windows;

        string? uploadedRemotePath = null;
        if (!string.IsNullOrWhiteSpace(request.LocalArchivePath))
        {
            if (!File.Exists(request.LocalArchivePath))
            {
                return new RemoteDeployResult(false, $"Local archive not found: {request.LocalArchivePath}", null, string.Empty);
            }

            string ext = isWindowsTarget ? "zip" : "tar.gz";
            uploadedRemotePath = isWindowsTarget
                ? $"tessel-agent-upload-{Guid.NewGuid():N}.{ext}"
                : $"/tmp/tessel-agent-upload-{Guid.NewGuid():N}.{ext}";
            progress?.Report($"Uploading local archive to {userHost}...");
            (int scpExit, string scpOut, string scpErr, bool scpTimedOut) = await RunProcessAsync(
                "scp",
                RemoteAgentDeployer.BuildScpUploadArguments(sshPort, request.LocalArchivePath, $"{userHost}:{uploadedRemotePath}"),
                stdinPayload: null,
                DefaultCommandTimeout,
                ct).ConfigureAwait(false);
            if (scpTimedOut)
            {
                return new RemoteDeployResult(
                    false,
                    $"SCP upload to {userHost} timed out after {(int)DefaultCommandTimeout.TotalSeconds}s.",
                    null,
                    scpErr);
            }
            if (scpExit != 0)
            {
                string msg = string.IsNullOrWhiteSpace(scpErr) ? scpOut : scpErr;
                return new RemoteDeployResult(false, $"SCP upload failed (exit {scpExit}): {msg.Trim()}", null, msg);
            }
        }

        progress?.Report($"Installing/updating tessel-agent v{request.TargetVersion} on {userHost} via SSH...");
        int exitCode;
        string stdout;
        string stderr;
        bool installTimedOut;

        if (isWindowsTarget)
        {
            string psScript = RemoteAgentDeployer.BuildWindowsSshPowerShellScript(
                request.TargetVersion,
                request.AgentPort,
                request.ReleaseRepo,
                uploadedRemotePath);
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
            (exitCode, stdout, stderr, installTimedOut) = await RunProcessAsync(
                "ssh",
                RemoteAgentDeployer.BuildSshCommandArguments(
                    sshPort,
                    userHost,
                    disableStdin: true,
                    "powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded),
                stdinPayload: null,
                DefaultCommandTimeout,
                ct).ConfigureAwait(false);
        }
        else
        {
            string script = RemoteAgentDeployer.BuildPosixSshInstallScript(
                    request.TargetVersion,
                    request.AgentPort,
                    request.ReleaseRepo,
                    uploadedRemotePath)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace("\r", "\n", StringComparison.Ordinal);
            (exitCode, stdout, stderr, installTimedOut) = await RunProcessAsync(
                "ssh",
                RemoteAgentDeployer.BuildSshCommandArguments(sshPort, userHost, disableStdin: false, "sh", "-s"),
                stdinPayload: script,
                DefaultCommandTimeout,
                ct).ConfigureAwait(false);
        }

        string combined = string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n{stderr}".Trim();
        if (installTimedOut)
        {
            return new RemoteDeployResult(
                false,
                $"SSH install/update on {userHost} timed out after {(int)DefaultCommandTimeout.TotalSeconds}s.",
                null,
                combined);
        }
        if (exitCode != 0)
        {
            string reason = string.IsNullOrWhiteSpace(stderr) ? $"SSH exited with code {exitCode}." : stderr.Trim();
            return new RemoteDeployResult(false, $"SSH install/update failed: {reason}", null, combined);
        }

        bool userFallback = stdout.Contains("TESSEL_DEPLOY_MODE=user-fallback", StringComparison.Ordinal);
        string fallbackNote = userFallback
            ? " (User-mode install: no passwordless sudo/admin, so boot-time service was skipped.)"
            : string.Empty;

        ParsedAgentStatus? status = RemoteAgentDeployer.ParseAgentStatusOutput(stdout);
        string? blockedFirewall = RemoteAgentDeployer.ParseFirewallWarning(stdout);
        int effectivePort = status?.Port ?? (request.AgentPort is >= 1 and <= 65535 ? request.AgentPort : TesselWireConstants.DefaultPort);
        string firewallNote = !string.IsNullOrWhiteSpace(blockedFirewall)
            ? $" (Warning: host firewall '{blockedFirewall}' appears to block TCP port {effectivePort}.)"
            : string.Empty;

        return status is not null
            ? new RemoteDeployResult(true, $"Deployed tessel-agent on {status.Hostname} ({status.AgentId}).{fallbackNote}{firewallNote}", status, combined)
            : new RemoteDeployResult(true, $"Deployment completed, but could not parse `tessel-agent status` output for auto-pairing.{fallbackNote}{firewallNote}", null, combined);
    }

    /// <summary>
    /// Runs an external process with redirected stdin/stdout/stderr, bounded timeout, and full
    /// process-tree cleanup on timeout or cancellation. Always redirects stdin (closing immediately
    /// when <paramref name="stdinPayload"/> is null) so GUI apps without a console never hand OpenSSH
    /// a null <c>STD_INPUT_HANDLE</c>.
    /// </summary>
    public static async Task<(int ExitCode, string Stdout, string Stderr, bool TimedOut)> RunProcessAsync(
        string fileName,
        string[] args,
        string? stdinPayload,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            CreateNoWindow = true
        };
        foreach (string arg in args) psi.ArgumentList.Add(arg);

        using var proc = new Process { StartInfo = psi };
        try
        {
            proc.Start();
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, $"Failed to start '{fileName}': {ex.Message}", false);
        }

        using var stepCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stepCts.CancelAfter(timeout);
        CancellationToken stepCt = stepCts.Token;

        // Start draining stdout/stderr before writing stdin to avoid pipe-buffer deadlocks
        Task<string> outTask = proc.StandardOutput.ReadToEndAsync(stepCt);
        Task<string> errTask = proc.StandardError.ReadToEndAsync(stepCt);

        try
        {
            // Stream stdin payload or close immediately so non-interactive ssh/scp receives EOF
            if (stdinPayload is not null)
            {
                try
                {
                    await proc.StandardInput.WriteAsync(stdinPayload.AsMemory(), stepCt).ConfigureAwait(false);
                    await proc.StandardInput.FlushAsync(stepCt).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // Child exited early before reading all stdin; continue to read exit code and stderr
                }
            }
            proc.StandardInput.Close();

            await proc.WaitForExitAsync(stepCt).ConfigureAwait(false);
            return (proc.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false), false);
        }
        catch (OperationCanceledException)
        {
            // Kill the entire child tree so timed-out or canceled ssh/scp processes are never orphaned
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Process already exited before Kill ran
            }

            _ = outTask.ContinueWith(_ => { }, TaskScheduler.Default);
            _ = errTask.ContinueWith(_ => { }, TaskScheduler.Default);

            if (ct.IsCancellationRequested)
            {
                throw;
            }

            return (-2, string.Empty, $"Timed out after {(int)Math.Ceiling(timeout.TotalSeconds)}s waiting for '{fileName}'.", true);
        }
    }
}
