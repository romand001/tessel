import Foundation

/// Shared per-IP authentication failure throttling policy enforced identically across Windows,
/// Linux, and macOS headless agents.
public enum AuthThrottlePolicy {
    public static let windowSeconds: TimeInterval = 60.0
    public static let delayThreshold: Int = 5
    public static let rateLimitThreshold: Int = 10
    public static let stepDelayMs: Int = 500
    public static let maxDelayMs: Int = 5000

    public static func evaluate(failureCount: Int) -> (delayMs: Int, isRateLimited: Bool) {
        if failureCount < delayThreshold {
            return (0, false)
        }
        let delayMs = min(maxDelayMs, failureCount * stepDelayMs)
        let rateLimited = failureCount >= rateLimitThreshold
        return (delayMs, rateLimited)
    }
}

/// Semantic version comparison helper determining whether a connected remote agent is older than
/// the desktop application version.
public enum AgentVersionComparer {
    public static func isUpdateAvailable(agentVersion: String?, appVersion: String?) -> Bool {
        guard let agent = parse(agentVersion), let app = parse(appVersion) else {
            return false
        }
        if agent.major != app.major { return agent.major < app.major }
        if agent.minor != app.minor { return agent.minor < app.minor }
        if agent.patch != app.patch { return agent.patch < app.patch }

        let agentHasPre = !agent.prerelease.isEmpty
        let appHasPre = !app.prerelease.isEmpty
        if agentHasPre && !appHasPre { return true }
        if !agentHasPre && appHasPre { return false }
        if !agentHasPre { return false }
        return agent.prerelease < app.prerelease
    }

    private static func parse(_ raw: String?) -> (major: Int, minor: Int, patch: Int, prerelease: String)? {
        guard var trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return nil
        }
        if trimmed.hasPrefix("v") || trimmed.hasPrefix("V") {
            trimmed.removeFirst()
        }
        // Strip optional build metadata (+...)
        if let plusIdx = trimmed.firstIndex(of: "+") {
            trimmed = String(trimmed[..<plusIdx])
        }
        let parts = trimmed.split(separator: "-", maxSplits: 1, omittingEmptySubsequences: false)
        let core = String(parts[0])
        let prerelease = parts.count > 1 ? String(parts[1]) : ""
        let nums = core.split(separator: ".")
        guard nums.count == 3,
              let major = Int(nums[0]),
              let minor = Int(nums[1]),
              let patch = Int(nums[2]),
              major >= 0, minor >= 0, patch >= 0 else {
            return nil
        }
        return (major, minor, patch, prerelease)
    }
}

/// Parsed output of `tessel-agent status` used to auto-pair immediately after an SSH install/update.
public struct ParsedAgentStatus: Equatable, Sendable {
    public let hostname: String
    public let agentId: String
    public let port: Int
    public let fingerprintSha256: String
    public let token: String

    public init(hostname: String, agentId: String, port: Int, fingerprintSha256: String, token: String) {
        self.hostname = hostname
        self.agentId = agentId
        self.port = port
        self.fingerprintSha256 = fingerprintSha256
        self.token = token
    }
}

/// Bare network host discovered via `~/.ssh/config`, Bonjour/mDNS, or on-demand LAN probing
/// eligible for one-click SSH agent installation.
public struct DiscoveredLanHost: Equatable, Hashable, Sendable {
    public let hostname: String
    public let host: String
    public let sshPort: Int
    public let osHint: String
    public let sshUsername: String?
    public let source: String
    public let aliases: [String]

    public init(
        hostname: String,
        host: String,
        sshPort: Int = 22,
        osHint: String = "SSH",
        sshUsername: String? = nil,
        source: String = "mDNS",
        aliases: [String] = []
    ) {
        self.hostname = hostname
        self.host = host
        self.sshPort = sshPort
        self.osHint = osHint
        self.sshUsername = sshUsername
        self.source = source
        self.aliases = aliases
    }
}

/// Request payload for installing or updating `tessel-agent` on a remote host via SSH.
public struct RemoteDeployRequest: Equatable, Sendable {
    public let host: String
    public let username: String
    public let sshPort: Int
    public let agentPort: Int
    public let targetVersion: String
    public let localArchivePath: String?
    public let releaseRepo: String?

    public init(
        host: String,
        username: String,
        sshPort: Int = 22,
        agentPort: Int = TesselWireConstants.defaultPort,
        targetVersion: String = RemoteAgentDeployer.defaultAppVersion,
        localArchivePath: String? = nil,
        releaseRepo: String? = nil
    ) {
        self.host = host
        self.username = username
        self.sshPort = sshPort
        self.agentPort = agentPort
        self.targetVersion = targetVersion
        self.localArchivePath = localArchivePath
        self.releaseRepo = releaseRepo
    }
}

/// Result of an SSH remote agent install or update run.
public struct RemoteDeployResult: Equatable, Sendable {
    public let success: Bool
    public let summary: String
    public let status: ParsedAgentStatus?
    public let rawOutput: String

    public init(success: Bool, summary: String, status: ParsedAgentStatus?, rawOutput: String) {
        self.success = success
        self.summary = summary
        self.status = status
        self.rawOutput = rawOutput
    }
}

/// Service abstraction executing remote SSH install/update workflows so ViewModels stay unit-testable.
public protocol RemoteAgentDeployerServing: AnyObject, Sendable {
    func deployViaSsh(
        request: RemoteDeployRequest,
        onProgress: (@Sendable (String) -> Void)?
    ) async -> RemoteDeployResult
}

/// Classified result of the initial `uname -s` SSH OS detection probe.
public enum SshOsProbeOutcome: String, Equatable, Sendable {
    case posix
    case windows
    case transportError
}

/// Pure helper building verified GitHub Release URLs, parsing `SHA256SUMS.txt` and `tessel-agent status`,
/// and generating POSIX SSH install/update scripts and copyable one-liners.
public enum RemoteAgentDeployer {
    public static let defaultReleaseRepo = "romand001/tessel"
    public static let defaultAppVersion = "0.7.1"

    /// Builds hardened OpenSSH arguments for the non-interactive `uname -s` OS detection probe.
    /// Includes `-n` so OpenSSH never attempts to read from stdin in GUI/background processes.
    public static func buildSshProbeArguments(sshPort: Int, userHost: String) -> [String] {
        buildSshCommandArguments(sshPort: sshPort, userHost: userHost, disableStdin: true, remoteArgs: ["uname -s"])
    }

    /// Builds hardened OpenSSH arguments for executing a remote command with optional `-n` stdin redirect
    /// and keepalive timeouts to prevent half-open hangs.
    public static func buildSshCommandArguments(
        sshPort: Int,
        userHost: String,
        disableStdin: Bool,
        remoteArgs: [String]
    ) -> [String] {
        let clampedPort = (1...65535).contains(sshPort) ? sshPort : 22
        var args: [String] = []
        if disableStdin {
            args.append("-n")
        }
        args.append(contentsOf: [
            "-p", "\(clampedPort)",
            "-o", "BatchMode=yes",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "ConnectTimeout=10",
            "-o", "ServerAliveInterval=5",
            "-o", "ServerAliveCountMax=3",
            userHost
        ])
        args.append(contentsOf: remoteArgs)
        return args
    }

    /// Builds hardened OpenSSH `scp` arguments for uploading a local agent archive.
    public static func buildScpUploadArguments(sshPort: Int, localArchivePath: String, remoteSpec: String) -> [String] {
        let clampedPort = (1...65535).contains(sshPort) ? sshPort : 22
        return [
            "-P", "\(clampedPort)",
            "-o", "BatchMode=yes",
            "-o", "StrictHostKeyChecking=accept-new",
            "-o", "ConnectTimeout=10",
            "-o", "ServerAliveInterval=5",
            "-o", "ServerAliveCountMax=3",
            localArchivePath,
            remoteSpec
        ]
    }

    /// Classifies the outcome of the `uname -s` SSH OS probe into POSIX, Windows, or SSH transport failure.
    public static func classifyOsProbeResult(exitCode: Int32, stdout: String, stderr _: String) -> SshOsProbeOutcome {
        if exitCode < 0 || exitCode == 255 {
            return .transportError
        }
        if exitCode == 0 && (
            stdout.localizedCaseInsensitiveContains("Linux") ||
            stdout.localizedCaseInsensitiveContains("Darwin")
        ) {
            return .posix
        }
        return .windows
    }

    public static func buildReleaseAssetName(osKind: String, arch: String, version: String) -> String? {
        var cleanVer = version.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleanVer.hasPrefix("v") || cleanVer.hasPrefix("V") { cleanVer.removeFirst() }
        guard !cleanVer.isEmpty else { return nil }

        let os = osKind.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let a = arch.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()

        switch os {
        case "linux":
            switch a {
            case "x86_64", "amd64", "x64": return "tessel-agent-v\(cleanVer)-Linux-x86_64.tar.gz"
            case "aarch64", "arm64": return "tessel-agent-v\(cleanVer)-Linux-aarch64.tar.gz"
            default: return nil
            }
        case "macos", "darwin":
            switch a {
            case "arm64", "aarch64": return "tessel-agent-v\(cleanVer)-macOS-arm64.tar.gz"
            default: return nil
            }
        case "windows", "win32", "win64":
            switch a {
            case "x64", "x86_64", "amd64": return "tessel-agent-v\(cleanVer)-Windows-x64.zip"
            default: return nil
            }
        default:
            return nil
        }
    }

    public static func buildReleaseBaseUrl(version: String, repo: String? = nil) -> String {
        var cleanVer = version.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleanVer.hasPrefix("v") || cleanVer.hasPrefix("V") { cleanVer.removeFirst() }
        if cleanVer.isEmpty { cleanVer = defaultAppVersion }
        let cleanRepo = (repo?.trimmingCharacters(in: .whitespacesAndNewlines)).flatMap { $0.isEmpty ? nil : $0 } ?? defaultReleaseRepo
        return "https://github.com/\(cleanRepo)/releases/download/v\(cleanVer)"
    }

    public static func parseSha256Sums(_ content: String) -> [String: String] {
        var result: [String: String] = [:]
        for rawLine in content.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
            if line.isEmpty || line.hasPrefix("#") { continue }
            guard let sepIdx = line.firstIndex(where: { $0 == " " || $0 == "\t" }) else { continue }
            let hash = String(line[..<sepIdx]).trimmingCharacters(in: .whitespaces).lowercased()
            var file = String(line[line.index(after: sepIdx)...]).trimmingCharacters(in: .whitespaces)
            if file.hasPrefix("*") { file.removeFirst() }
            if hash.count == 64 && hash.allSatisfy({ $0.isHexDigit }) && !file.isEmpty {
                result[file] = hash
            }
        }
        return result
    }

    public static func parseAgentStatusOutput(_ stdout: String) -> ParsedAgentStatus? {
        var hostname: String?
        var agentId: String?
        var port = TesselWireConstants.defaultPort
        var fingerprint: String?
        var token: String?

        for rawLine in stdout.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
            if let v = readField(line, prefix: "Hostname:") { hostname = v }
            else if let v = readField(line, prefix: "Agent ID:") { agentId = v }
            else if let v = readField(line, prefix: "Fingerprint:") { fingerprint = RemoteEndpointHelpers.normalizeFingerprint(v) }
            else if let v = readField(line, prefix: "Token:") { token = v }
            else if let v = readField(line, prefix: "Listen:") {
                if let colon = v.lastIndex(of: ":"),
                   let p = Int(v[v.index(after: colon)...]),
                   (1...65535).contains(p) {
                    port = p
                }
            }
        }

        guard let id = agentId, !id.isEmpty,
              let fp = fingerprint, !fp.isEmpty,
              let tok = token, !tok.isEmpty else {
            return nil
        }

        return ParsedAgentStatus(
            hostname: (hostname?.isEmpty == false) ? hostname! : id,
            agentId: id,
            port: port,
            fingerprintSha256: fp,
            token: tok
        )
    }

    /// Extracts the active Linux firewall name (e.g. `ufw` or `firewalld`) when the POSIX deploy
    /// script detects that the configured agent TCP port is not allowed through the host firewall.
    public static func parseFirewallWarning(_ stdout: String) -> String? {
        for rawLine in stdout.components(separatedBy: .newlines) {
            let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
            if let fw = readField(line, prefix: "TESSEL_FIREWALL_BLOCKED=") {
                return fw
            }
        }
        return nil
    }

    public static func buildPosixSshInstallScript(
        version: String,
        agentPort: Int = TesselWireConstants.defaultPort,
        repo: String? = nil,
        uploadedArchivePath: String? = nil
    ) -> String {
        var cleanVer = version.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleanVer.hasPrefix("v") || cleanVer.hasPrefix("V") { cleanVer.removeFirst() }
        if cleanVer.isEmpty { cleanVer = defaultAppVersion }
        let port = (1...65535).contains(agentPort) ? agentPort : TesselWireConstants.defaultPort
        let baseUrl = buildReleaseBaseUrl(version: cleanVer, repo: repo)

        var lines: [String] = [
            "set -eu",
            "OS=$(uname -s)",
            "ARCH=$(uname -m)",
            "WORK_DIR=$(mktemp -d)",
            "trap 'rm -rf \"$WORK_DIR\"' EXIT"
        ]

        if let uploaded = uploadedArchivePath, !uploaded.trimmingCharacters(in: .whitespaces).isEmpty {
            let escaped = uploaded.replacingOccurrences(of: "'", with: "'\"'\"'")
            lines.append("ARCHIVE='\(escaped)'")
        } else {
            lines.append(contentsOf: [
                "case \"$OS:$ARCH\" in",
                "  Linux:x86_64|Linux:amd64) ASSET=\"tessel-agent-v\(cleanVer)-Linux-x86_64.tar.gz\" ;;",
                "  Linux:aarch64|Linux:arm64) ASSET=\"tessel-agent-v\(cleanVer)-Linux-aarch64.tar.gz\" ;;",
                "  Darwin:arm64|Darwin:aarch64) ASSET=\"tessel-agent-v\(cleanVer)-macOS-arm64.tar.gz\" ;;",
                "  *) echo \"Unsupported OS/arch: $OS/$ARCH\" >&2; exit 1 ;;",
                "esac",
                "BASE_URL=\"\(baseUrl)\"",
                "ARCHIVE=\"$WORK_DIR/$ASSET\"",
                "SUMS=\"$WORK_DIR/SHA256SUMS.txt\"",
                "curl -fsSL \"$BASE_URL/$ASSET\" -o \"$ARCHIVE\"",
                "curl -fsSL \"$BASE_URL/SHA256SUMS.txt\" -o \"$SUMS\"",
                "EXPECTED=$(awk -v asset=\"$ASSET\" '{ sub(/\\r$/, \"\"); f=$2; sub(/^\\*/, \"\", f); if (f == asset) { print tolower($1); exit } }' \"$SUMS\")",
                "if [ -z \"$EXPECTED\" ]; then echo \"Checksum missing for $ASSET\" >&2; exit 1; fi",
                "if command -v sha256sum >/dev/null 2>&1; then ACTUAL=$(sha256sum \"$ARCHIVE\" | awk '{print tolower($1)}'); else ACTUAL=$(shasum -a 256 \"$ARCHIVE\" | awk '{print tolower($1)}'); fi",
                "if [ \"$EXPECTED\" != \"$ACTUAL\" ]; then echo \"SHA-256 mismatch for $ASSET\" >&2; exit 1; fi"
            ])
        }

        lines.append(contentsOf: [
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
            "ExecStart=/usr/local/bin/tessel-agent --bind 0.0.0.0 --port \(port) --config-dir /var/lib/tessel-agent",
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
            "      su -s /bin/sh tessel-agent -c \"/usr/local/bin/tessel-agent status --port \(port) --config-dir /var/lib/tessel-agent\"",
            "    elif sudo -n -u tessel-agent true 2>/dev/null; then",
            "      sudo -n -u tessel-agent /usr/local/bin/tessel-agent status --port \(port) --config-dir /var/lib/tessel-agent",
            "    else",
            "      $SUDO su -s /bin/sh tessel-agent -c \"/usr/local/bin/tessel-agent status --port \(port) --config-dir /var/lib/tessel-agent\"",
            "    fi",
            "    $SUDO systemctl daemon-reload",
            "    $SUDO systemctl enable tessel-agent",
            "    $SUDO systemctl restart tessel-agent",
            "  else",
            "    echo \"TESSEL_DEPLOY_MODE=user-fallback\"",
            "    mkdir -p \"$HOME/.local/bin\"",
            "    pkill -x tessel-agent 2>/dev/null || true",
            "    install -m 0755 \"$BIN\" \"$HOME/.local/bin/tessel-agent\"",
            "    \"$HOME/.local/bin/tessel-agent\" status --port \(port)",
            "    nohup \"$HOME/.local/bin/tessel-agent\" --port \(port) >/tmp/tessel-agent.log 2>&1 </dev/null &",
            "  fi",
            "  FW_BLOCKED=\"\"",
            "  if command -v ufw >/dev/null 2>&1; then",
            "    UFW_OUT=$($SUDO ufw status 2>/dev/null || true)",
            "    if printf '%s\\n' \"$UFW_OUT\" | grep -qi '^Status: active'; then",
            "      if ! printf '%s\\n' \"$UFW_OUT\" | grep -Eq \"(^|[[:space:]])\(port)(/tcp)?([[:space:]]|$).*ALLOW\"; then",
            "        FW_BLOCKED=\"ufw\"",
            "      fi",
            "    fi",
            "  fi",
            "  if [ -z \"$FW_BLOCKED\" ] && command -v firewall-cmd >/dev/null 2>&1; then",
            "    if $SUDO firewall-cmd --state >/dev/null 2>&1; then",
            "      if ! $SUDO firewall-cmd --query-port=\(port)/tcp >/dev/null 2>&1; then",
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
            "  <key>ProgramArguments</key><array><string>$HOME/.local/bin/tessel-agent</string><string>--port</string><string>\(port)</string></array>",
            "  <key>RunAtLoad</key><true/><key>KeepAlive</key><true/>",
            "</dict></plist>",
            "PLIST",
            "  \"$HOME/.local/bin/tessel-agent\" status --port \(port)",
            "  launchctl load -w \"$PLIST\"",
            "fi"
        ])
        return lines.joined(separator: "\n") + "\n"
    }

    public static func buildWindowsSshPowerShellScript(
        version: String,
        agentPort: Int = TesselWireConstants.defaultPort,
        repo: String? = nil,
        uploadedArchivePath: String? = nil
    ) -> String {
        var cleanVer = version.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleanVer.hasPrefix("v") || cleanVer.hasPrefix("V") { cleanVer.removeFirst() }
        if cleanVer.isEmpty { cleanVer = defaultAppVersion }
        let port = (1...65535).contains(agentPort) ? agentPort : TesselWireConstants.defaultPort
        let baseUrl = buildReleaseBaseUrl(version: cleanVer, repo: repo)
        let asset = "tessel-agent-v\(cleanVer)-Windows-x64.zip"

        var lines: [String] = [
            "$ErrorActionPreference = 'Stop'",
            "$tmp = Join-Path $env:TEMP ('tessel-deploy-' + [Guid]::NewGuid().ToString('N'))",
            "New-Item -ItemType Directory -Force $tmp | Out-Null",
            "try {"
        ]

        if let uploaded = uploadedArchivePath, !uploaded.trimmingCharacters(in: .whitespaces).isEmpty {
            let escaped = uploaded.replacingOccurrences(of: "'", with: "''")
            lines.append("  $zip = '\(escaped)'")
        } else {
            let escapedAsset = NSRegularExpression.escapedPattern(for: asset)
            lines.append(contentsOf: [
                "  $zip = Join-Path $tmp '\(asset)'",
                "  $sums = Join-Path $tmp 'SHA256SUMS.txt'",
                "  Invoke-WebRequest '\(baseUrl)/\(asset)' -OutFile $zip -UseBasicParsing",
                "  Invoke-WebRequest '\(baseUrl)/SHA256SUMS.txt' -OutFile $sums -UseBasicParsing",
                "  $line = Get-Content $sums | Where-Object { $_ -match ' \(escapedAsset)$' } | Select-Object -First 1",
                "  if (-not $line) { throw 'Checksum missing in SHA256SUMS.txt' }",
                "  $expected = ($line -split '\\s+')[0].ToLowerInvariant()",
                "  $actual = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()",
                "  if ($expected -ne $actual) { throw 'SHA-256 mismatch for Windows agent archive' }"
            ])
        }

        lines.append(contentsOf: [
            "  $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)",
            "  $installDir = if ($isAdmin) { Join-Path $env:ProgramFiles 'TesselAgent' } else { Join-Path $env:LOCALAPPDATA 'TesselAgent' }",
            "  $configDir = if ($isAdmin) { Join-Path $env:ProgramData 'TesselAgent' } else { Join-Path $env:LOCALAPPDATA 'TesselAgent\\config' }",
            "  Stop-Process -Name 'tessel-agent' -Force -ErrorAction SilentlyContinue",
            "  New-Item -ItemType Directory -Force $installDir | Out-Null",
            "  Expand-Archive $zip -DestinationPath $installDir -Force",
            "  $exe = Join-Path $installDir 'tessel-agent.exe'",
            "  & $exe status --port \(port) --config-dir $configDir",
            "  if ($isAdmin) {",
            "    $act = New-ScheduledTaskAction -Execute $exe -Argument \"--bind 0.0.0.0 --port \(port) --config-dir `\"$configDir`\"\"",
            "    $trg = New-ScheduledTaskTrigger -AtStartup",
            "    $prn = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest",
            "    Register-ScheduledTask -TaskName 'TesselHeadlessAgent' -Action $act -Trigger $trg -Principal $prn -Force | Out-Null",
            "    Start-ScheduledTask -TaskName 'TesselHeadlessAgent'",
            "  } else {",
            "    Write-Output 'TESSEL_DEPLOY_MODE=user-fallback'",
            "    Start-Process -FilePath $exe -ArgumentList '--bind','0.0.0.0','--port','\(port)','--config-dir',$configDir -WindowStyle Hidden",
            "  }",
            "} finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }"
        ])
        return lines.joined(separator: "\n") + "\n"
    }

    public static func buildCopyableOneLiner(
        osKind: String,
        version: String = defaultAppVersion,
        agentPort: Int = TesselWireConstants.defaultPort,
        repo: String? = nil
    ) -> String {
        var cleanVer = version.trimmingCharacters(in: .whitespacesAndNewlines)
        if cleanVer.hasPrefix("v") || cleanVer.hasPrefix("V") { cleanVer.removeFirst() }
        if cleanVer.isEmpty { cleanVer = defaultAppVersion }
        let port = (1...65535).contains(agentPort) ? agentPort : TesselWireConstants.defaultPort
        let baseUrl = buildReleaseBaseUrl(version: cleanVer, repo: repo)

        if osKind.lowercased() == "windows" {
            let asset = "tessel-agent-v\(cleanVer)-Windows-x64.zip"
            return "$d=\"$env:ProgramFiles\\TesselAgent\"; New-Item -ItemType Directory -Force $d | Out-Null; $z=\"$env:TEMP\\\(asset)\"; Invoke-WebRequest \"\(baseUrl)/\(asset)\" -OutFile $z; Expand-Archive $z -DestinationPath $d -Force; & \"$d\\tessel-agent.exe\" status --port \(port)"
        }

        return "curl -fsSL \"\(baseUrl)/SHA256SUMS.txt\" >/dev/null && sh -c 'OS=$(uname -s); ARCH=$(uname -m); case \"$OS:$ARCH\" in Linux:x86_64) A=tessel-agent-v\(cleanVer)-Linux-x86_64.tar.gz;; Linux:aarch64) A=tessel-agent-v\(cleanVer)-Linux-aarch64.tar.gz;; Darwin:arm64) A=tessel-agent-v\(cleanVer)-macOS-arm64.tar.gz;; *) echo Unsupported; exit 1;; esac; T=$(mktemp -d); curl -fsSL \"\(baseUrl)/$A\" -o \"$T/$A\" && tar -xzf \"$T/$A\" -C \"$T\" && mkdir -p \"$HOME/.local/bin\" && install -m 0755 \"$T/tessel-agent\" \"$HOME/.local/bin/tessel-agent\" && \"$HOME/.local/bin/tessel-agent\" status --port \(port)'"
    }

    private static func readField(_ line: String, prefix: String) -> String? {
        guard line.lowercased().hasPrefix(prefix.lowercased()) else { return nil }
        let val = String(line.dropFirst(prefix.count)).trimmingCharacters(in: .whitespacesAndNewlines)
        return val.isEmpty ? nil : val
    }
}
