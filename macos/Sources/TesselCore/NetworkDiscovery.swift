import Foundation

/// Concrete non-wildcard host block parsed from OpenSSH `~/.ssh/config`.
public struct SshConfigEntry: Equatable, Hashable, Sendable {
    public let displayName: String
    public let host: String
    public let username: String?
    public let port: Int
    public let aliases: [String]

    public init(displayName: String, host: String, username: String?, port: Int, aliases: [String]) {
        self.displayName = displayName
        self.host = host
        self.username = username
        self.port = port
        self.aliases = aliases
    }
}

/// Parsed manual SSH install target entered in the Device Selector (supporting bare aliases and `user@host[:port]`).
public struct ManualSshTarget: Equatable, Hashable, Sendable {
    public let host: String
    public let username: String?
    public let sshPort: Int

    public init(host: String, username: String?, sshPort: Int) {
        self.host = host
        self.username = username
        self.sshPort = sshPort
    }
}

/// Pure, zero-dependency OpenSSH `~/.ssh/config` parser matching C# `SshConfigParser`.
public enum SshConfigParser {
    public static func parse(_ content: String?) -> [SshConfigEntry] {
        guard let content, !content.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return []
        }

        var entries: [SshConfigEntry] = []
        var seenHostPorts = Set<String>()

        var currentAliases: [String]? = nil
        var currentHostName: String? = nil
        var currentUser: String? = nil
        var currentPort: Int? = nil
        var inMatchBlock = false

        func flushCurrent() {
            guard let aliases = currentAliases, !aliases.isEmpty else { return }
            let host = (currentHostName?.isEmpty == false) ? currentHostName! : aliases[0]
            let display = aliases.first(where: { !NetworkDiscoveryHelpers.isIpLiteral($0) }) ?? aliases[0]
            let port = currentPort ?? 22
            let dedupeKey = "\(host.lowercased()):\(port)"
            if seenHostPorts.insert(dedupeKey).inserted {
                entries.append(SshConfigEntry(
                    displayName: display,
                    host: host,
                    username: currentUser,
                    port: port,
                    aliases: aliases
                ))
            }
            currentAliases = nil
            currentHostName = nil
            currentUser = nil
            currentPort = nil
        }

        let normalized = content.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")
        for rawLine in normalized.components(separatedBy: "\n") {
            let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
            if line.isEmpty || line.hasPrefix("#") { continue }
            guard let (keyword, value) = splitDirective(line) else { continue }
            let kw = keyword.lowercased()

            if kw == "match" {
                flushCurrent()
                inMatchBlock = true
                continue
            }

            if kw == "host" {
                flushCurrent()
                inMatchBlock = false

                var concrete: [String] = []
                var seenAlias = Set<String>()
                for token in tokenizeValue(value) {
                    if token.isEmpty || token.contains("*") || token.contains("?") || token.hasPrefix("!") {
                        continue
                    }
                    if seenAlias.insert(token.lowercased()).inserted {
                        concrete.append(token)
                    }
                }
                currentAliases = concrete.isEmpty ? nil : concrete
                continue
            }

            if inMatchBlock || currentAliases == nil { continue }

            if kw == "hostname" {
                if currentHostName == nil {
                    let first = tokenizeValue(value).first ?? ""
                    if !first.isEmpty { currentHostName = first }
                }
            } else if kw == "user" {
                if currentUser == nil {
                    let first = tokenizeValue(value).first ?? ""
                    if !first.isEmpty { currentUser = first }
                }
            } else if kw == "port" {
                if currentPort == nil {
                    let first = tokenizeValue(value).first ?? ""
                    if let parsed = Int(first), (1...65535).contains(parsed) {
                        currentPort = parsed
                    }
                }
            }
        }

        flushCurrent()
        return entries
    }

    private static func splitDirective(_ line: String) -> (String, String)? {
        let chars = Array(line)
        var i = 0
        while i < chars.count && !chars[i].isWhitespace && chars[i] != "=" {
            i += 1
        }
        guard i > 0 else { return nil }
        let keyword = String(chars[0..<i])
        while i < chars.count && (chars[i].isWhitespace || chars[i] == "=") {
            i += 1
        }
        guard i < chars.count else { return nil }
        let value = String(chars[i...]).trimmingCharacters(in: .whitespacesAndNewlines)
        return value.isEmpty ? nil : (keyword, value)
    }

    private static func tokenizeValue(_ value: String) -> [String] {
        var result: [String] = []
        var current = ""
        var inQuotes = false

        for c in value {
            if c == "\"" {
                inQuotes.toggle()
                continue
            }
            if !inQuotes && c.isWhitespace {
                if !current.isEmpty {
                    result.append(current)
                    current = ""
                }
                continue
            }
            current.append(c)
        }
        if !current.isEmpty { result.append(current) }
        return result
    }
}

/// Infers an OS badge (`LINUX`, `WINDOWS`, `MACOS`, or `SSH`) strictly from an unauthenticated
/// 1-line SSH server identification banner (`SSH-2.0-...`).
public enum SshBannerClassifier {
    private static let linuxTokens = [
        "ubuntu", "debian", "raspbian", "fedora", "centos", "rhel",
        "arch", "alpine", "nixos", "suse", "linux", "dropbear", "proxmox", "pve"
    ]
    private static let macTokens = ["darwin", "macos", "apple"]

    public static func classifyOsHint(_ banner: String?) -> String {
        guard let trimmed = banner?.trimmingCharacters(in: .whitespacesAndNewlines),
              !trimmed.isEmpty,
              trimmed.lowercased().hasPrefix("ssh-") else {
            return "SSH"
        }

        let lower = trimmed.lowercased()
        if lower.contains("windows") || lower.contains("win32") {
            return "WINDOWS"
        }
        for token in linuxTokens where lower.contains(token) {
            return "LINUX"
        }
        for token in macTokens where lower.contains(token) {
            return "MACOS"
        }
        return "SSH"
    }
}

/// Parses Windows (`arp -a`) and macOS/BSD (`arp -an`) IPv4 neighbor outputs into sorted unique LAN IPs.
public enum ArpTableParser {
    public static func parseIpv4Neighbors(_ output: String?) -> [String] {
        guard let output, !output.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
            return []
        }

        var unique: [UInt32: String] = [:]
        let normalized = output.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n")

        for rawLine in normalized.components(separatedBy: "\n") {
            let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
            if line.isEmpty { continue }
            let lower = line.lowercased()
            if lower.hasPrefix("interface:") || lower.hasPrefix("internet address") { continue }
            if lower.contains("(incomplete)")
                || lower.contains("ff-ff-ff-ff-ff-ff")
                || lower.contains("ff:ff:ff:ff:ff:ff")
                || lower.contains("00-00-00-00-00-00")
                || lower.contains("00:00:00:00:00:00") {
                continue
            }

            let candidate: String
            if let openIdx = line.firstIndex(of: "("),
               let closeIdx = line[line.index(after: openIdx)...].firstIndex(of: ")") {
                candidate = String(line[line.index(after: openIdx)..<closeIdx]).trimmingCharacters(in: .whitespaces)
            } else {
                candidate = String(line.split(whereSeparator: { $0 == " " || $0 == "\t" }).first ?? "")
            }

            if let parsed = NetworkDiscoveryHelpers.parseIpv4UInt32(candidate),
               NetworkDiscoveryHelpers.isRoutableLanUnicastIpv4(a: parsed.a, b: parsed.b, d: parsed.d) {
                unique[parsed.value] = "\(parsed.a).\(parsed.b).\(parsed.c).\(parsed.d)"
            }
        }

        return unique.keys.sorted().compactMap { unique[$0] }
    }
}

/// Enumerates bounded peer IPv4 targets within a local interface's subnet (clamped to `/24`)
/// for explicit user-triggered `Scan LAN` sweeps.
public enum LanSubnetEnumerator {
    public static func enumerateScanTargets(localIpv4: String?, subnetMask: String?, maxHosts: Int = 254) -> [String] {
        guard maxHosts > 0,
              let localParsed = NetworkDiscoveryHelpers.parseIpv4UInt32(localIpv4),
              let maskParsed = NetworkDiscoveryHelpers.parseIpv4UInt32(subnetMask),
              NetworkDiscoveryHelpers.isRoutableLanUnicastIpv4(a: localParsed.a, b: localParsed.b, d: localParsed.d) else {
            return []
        }

        let local = localParsed.value
        let mask = maskParsed.value
        guard mask != 0 else { return [] }

        let inverted = ~mask
        guard (inverted & (inverted &+ 1)) == 0 else { return [] }

        let prefixLen = mask.nonzeroBitCount
        guard prefixLen < 31 else { return [] }

        let effectiveMask: UInt32 = prefixLen < 24 ? 0xFFFF_FF00 : mask
        let scanNetwork = local & effectiveMask
        let scanBroadcast = scanNetwork | (~effectiveMask)

        let trueNetwork = local & mask
        let trueBroadcast = trueNetwork | (~mask)

        var targets: [String] = []
        targets.reserveCapacity(min(maxHosts, 254))
        var ip = scanNetwork &+ 1
        while ip < scanBroadcast && targets.count < maxHosts {
            if ip != local && ip != trueNetwork && ip != trueBroadcast {
                targets.append("\((ip >> 24) & 0xFF).\((ip >> 16) & 0xFF).\((ip >> 8) & 0xFF).\(ip & 0xFF)")
            }
            ip &+= 1
        }
        return targets
    }
}

/// Pure discovery utilities matching C# `NetworkDiscoveryHelpers`.
public enum NetworkDiscoveryHelpers {
    public static func parseManualSshTarget(_ input: String?) -> ManualSshTarget? {
        guard let raw = input else { return nil }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, !trimmed.contains(where: { $0.isWhitespace }) else { return nil }

        var username: String? = nil
        var hostPart = trimmed

        if let atIdx = trimmed.firstIndex(of: "@") {
            let afterAt = trimmed.index(after: atIdx)
            guard atIdx > trimmed.startIndex, afterAt < trimmed.endIndex, !trimmed[afterAt...].contains("@") else {
                return nil
            }
            let rawUser = String(trimmed[..<atIdx])
            guard isValidUsername(rawUser) else { return nil }
            username = rawUser
            hostPart = String(trimmed[afterAt...])
        }

        var sshPort = 22
        var hasExplicitPort = false
        let host: String

        if hostPart.hasPrefix("[") {
            guard let closeIdx = hostPart.firstIndex(of: "]") else { return nil }
            let inner = String(hostPart[hostPart.index(after: hostPart.startIndex)..<closeIdx])
            guard isValidIpv6Token(inner) else { return nil }
            host = inner

            let afterClose = hostPart.index(after: closeIdx)
            if afterClose < hostPart.endIndex {
                guard hostPart[afterClose] == ":" else { return nil }
                let portStr = String(hostPart[hostPart.index(after: afterClose)...])
                guard !portStr.isEmpty, portStr.allSatisfy({ $0.isASCII && $0.isNumber }),
                      let parsed = Int(portStr), (1...65535).contains(parsed) else { return nil }
                sshPort = parsed
                hasExplicitPort = true
            }
        } else {
            if let colonIdx = hostPart.lastIndex(of: ":") {
                guard colonIdx > hostPart.startIndex, hostPart.firstIndex(of: ":") == colonIdx else { return nil }
                let portStr = String(hostPart[hostPart.index(after: colonIdx)...])
                guard !portStr.isEmpty, portStr.allSatisfy({ $0.isASCII && $0.isNumber }),
                      let parsed = Int(portStr), (1...65535).contains(parsed) else { return nil }
                host = String(hostPart[..<colonIdx])
                sshPort = parsed
                hasExplicitPort = true
            } else {
                host = hostPart
            }

            guard isValidSshHostToken(host) else { return nil }

            if username == nil && !hasExplicitPort {
                if host.count < 2 || host.caseInsensitiveCompare("local") == .orderedSame {
                    return nil
                }
            }
        }

        return ManualSshTarget(host: host, username: username, sshPort: sshPort)
    }

    public static func cleanWorkstationName(_ rawName: String?) -> String {
        guard var s = rawName?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty else {
            return ""
        }

        if s.hasSuffix("]"), let openIdx = s.lastIndex(of: "["), openIdx > s.startIndex {
            let inside = String(s[s.index(after: openIdx)..<s.index(before: s.endIndex)]).trimmingCharacters(in: .whitespaces)
            if looksLikeMacAddress(inside) {
                s = String(s[..<openIdx]).trimmingCharacters(in: .whitespaces)
            }
        }

        while s.hasSuffix(".") { s.removeLast() }
        if s.lowercased().hasSuffix(".local") && s.count > 6 {
            s = String(s.dropLast(6))
        }
        return s.trimmingCharacters(in: .whitespaces)
    }

    public static func extractTesselAgentSubjectHostname(_ subject: String?) -> String? {
        guard let subject, !subject.isEmpty else { return nil }
        guard let range = subject.range(of: "Tessel Agent (", options: .caseInsensitive) else { return nil }
        let startIdx = range.upperBound
        guard let endIdx = subject[startIdx...].firstIndex(of: ")"), endIdx > startIdx else { return nil }
        let name = String(subject[startIdx..<endIdx]).trimmingCharacters(in: .whitespacesAndNewlines)
        return name.isEmpty ? nil : name
    }

    public static func isIpLiteral(_ value: String?) -> Bool {
        guard let trimmed = value?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return false
        }
        return parseIpv4UInt32(trimmed) != nil || trimmed.contains(":")
    }

    public static func parseIpv4UInt32(_ raw: String?) -> (value: UInt32, a: UInt8, b: UInt8, c: UInt8, d: UInt8)? {
        guard let trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return nil
        }
        let parts = trimmed.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 4 else { return nil }
        var octets: [UInt8] = []
        octets.reserveCapacity(4)
        for p in parts {
            guard !p.isEmpty, p.allSatisfy({ $0.isASCII && $0.isNumber }), let v = UInt8(p) else { return nil }
            octets.append(v)
        }
        let val = (UInt32(octets[0]) << 24) | (UInt32(octets[1]) << 16) | (UInt32(octets[2]) << 8) | UInt32(octets[3])
        return (val, octets[0], octets[1], octets[2], octets[3])
    }

    public static func isRoutableLanUnicastIpv4(a: UInt8, b: UInt8, d: UInt8) -> Bool {
        if a == 0 || a == 127 || a >= 224 { return false }
        if a == 169 && b == 254 { return false }
        if d == 0 || d == 255 { return false }
        return true
    }

    private static func looksLikeMacAddress(_ s: String) -> Bool {
        let parts = s.split(whereSeparator: { $0 == ":" || $0 == "-" })
        guard parts.count == 6 else { return false }
        return parts.allSatisfy { part in
            (1...2).contains(part.count) && part.allSatisfy { $0.isHexDigit }
        }
    }

    private static func isValidUsername(_ user: String) -> Bool {
        guard !user.isEmpty && user.count <= 64 else { return false }
        return user.allSatisfy { c in
            c.isASCII && (c.isLetter || c.isNumber || c == "." || c == "_" || c == "-")
        }
    }

    private static func isValidSshHostToken(_ host: String) -> Bool {
        guard !host.isEmpty && host.count <= 253 else { return false }
        if host.hasPrefix("-") || host.hasPrefix(".") || host.hasSuffix("-") || host.hasSuffix(".") || host.contains("..") {
            return false
        }
        return host.allSatisfy { c in
            c.isASCII && (c.isLetter || c.isNumber || c == "." || c == "-" || c == "_")
        }
    }

    private static func isValidIpv6Token(_ host: String) -> Bool {
        guard host.count >= 2 && host.contains(":") else { return false }
        return host.allSatisfy { $0.isHexDigit || $0 == ":" }
    }
}

/// Deterministically deduplicates and enriches discovered SSH-installable hosts across
/// `SSH Config`, `mDNS`, and on-demand `LAN` probes, matching C# `LanHostMerger`.
public enum LanHostMerger {
    private final class HostGroup {
        var hostname: String
        var host: String
        var sshPort: Int
        var osHint: String
        var sshUsername: String?
        var hasSshConfig = false
        var hasMdns = false
        var hasLan = false
        var aliases: [String] = []
        var aliasSet = Set<String>()
        var matchKeys = Set<String>()

        init(hostname: String, host: String, sshPort: Int, osHint: String, sshUsername: String?) {
            self.hostname = hostname
            self.host = host
            self.sshPort = sshPort
            self.osHint = osHint
            self.sshUsername = sshUsername
        }

        func addAlias(_ value: String?) {
            guard let clean = value?.trimmingCharacters(in: .whitespacesAndNewlines), !clean.isEmpty else { return }
            if aliasSet.insert(clean.lowercased()).inserted {
                aliases.append(clean)
            }
            addMatchKey(clean)
        }

        func addMatchKey(_ value: String?) {
            guard var clean = value?.trimmingCharacters(in: .whitespacesAndNewlines), !clean.isEmpty else { return }
            while clean.hasSuffix(".") { clean.removeLast() }
            guard !clean.isEmpty else { return }
            let lower = clean.lowercased()
            matchKeys.insert(lower)
            if lower.hasSuffix(".local") && lower.count > 6 {
                matchKeys.insert(String(lower.dropLast(6)))
            }
        }

        func buildSourceLabel() -> String {
            var parts: [String] = []
            if hasSshConfig { parts.append("SSH Config") }
            if hasMdns { parts.append("mDNS") }
            if hasLan { parts.append("LAN") }
            return parts.isEmpty ? "LAN" : parts.joined(separator: " • ")
        }
    }

    public static func merge(_ hosts: [DiscoveredLanHost]) -> [DiscoveredLanHost] {
        let ordered = hosts
            .filter { !$0.host.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
            .sorted { a, b in
                let pa = sourcePriority(a.source)
                let pb = sourcePriority(b.source)
                if pa != pb { return pa < pb }
                let cmpName = a.hostname.lowercased().compare(b.hostname.lowercased())
                if cmpName != .orderedSame { return cmpName == .orderedAscending }
                let cmpHost = a.host.lowercased().compare(b.host.lowercased())
                if cmpHost != .orderedSame { return cmpHost == .orderedAscending }
                return a.sshPort < b.sshPort
            }

        var groups: [HostGroup] = []

        for item in ordered {
            let port = (1...65535).contains(item.sshPort) ? item.sshPort : 22
            let itemKeys = extractKeys(item)

            let existing = groups.first { g in
                g.sshPort == port && !itemKeys.isDisjoint(with: g.matchKeys)
            }

            let target: HostGroup
            if let existing {
                target = existing
                let incomingName = item.hostname.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                    ? item.host.trimmingCharacters(in: .whitespacesAndNewlines)
                    : item.hostname.trimmingCharacters(in: .whitespacesAndNewlines)
                if NetworkDiscoveryHelpers.isIpLiteral(target.hostname) && !NetworkDiscoveryHelpers.isIpLiteral(incomingName) {
                    target.hostname = incomingName
                }

                let incomingHost = item.host.trimmingCharacters(in: .whitespacesAndNewlines)
                if !NetworkDiscoveryHelpers.isIpLiteral(target.host) && NetworkDiscoveryHelpers.isIpLiteral(incomingHost) {
                    target.host = incomingHost
                }

                let incomingOs = normalizeOsHint(item.osHint)
                if target.osHint == "SSH" && incomingOs != "SSH" {
                    target.osHint = incomingOs
                }

                if (target.sshUsername?.isEmpty ?? true),
                   let user = item.sshUsername?.trimmingCharacters(in: .whitespacesAndNewlines),
                   !user.isEmpty {
                    target.sshUsername = user
                }
            } else {
                let name = item.hostname.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                    ? item.host.trimmingCharacters(in: .whitespacesAndNewlines)
                    : item.hostname.trimmingCharacters(in: .whitespacesAndNewlines)
                let user = item.sshUsername?.trimmingCharacters(in: .whitespacesAndNewlines)
                target = HostGroup(
                    hostname: name,
                    host: item.host.trimmingCharacters(in: .whitespacesAndNewlines),
                    sshPort: port,
                    osHint: normalizeOsHint(item.osHint),
                    sshUsername: (user?.isEmpty == false) ? user : nil
                )
                groups.append(target)
            }

            applySourceFlags(target, source: item.source)
            target.addMatchKey(item.host)
            target.addMatchKey(item.hostname)
            for alias in item.aliases {
                target.addAlias(alias)
            }
            if !NetworkDiscoveryHelpers.isIpLiteral(item.hostname) {
                target.addAlias(item.hostname)
            }
        }

        return groups.map { g in
            DiscoveredLanHost(
                hostname: g.hostname,
                host: g.host,
                sshPort: g.sshPort,
                osHint: g.osHint,
                sshUsername: g.sshUsername,
                source: g.buildSourceLabel(),
                aliases: g.aliases
            )
        }.sorted { a, b in
            let cmpName = a.hostname.lowercased().compare(b.hostname.lowercased())
            if cmpName != .orderedSame { return cmpName == .orderedAscending }
            let cmpHost = a.host.lowercased().compare(b.host.lowercased())
            if cmpHost != .orderedSame { return cmpHost == .orderedAscending }
            return a.sshPort < b.sshPort
        }
    }

    private static func sourcePriority(_ source: String) -> Int {
        let lower = source.lowercased()
        if lower.contains("ssh config") { return 0 }
        if lower.contains("mdns") || lower.contains("bonjour") { return 1 }
        return 2
    }

    private static func applySourceFlags(_ group: HostGroup, source: String) {
        let lower = source.lowercased()
        var matched = false
        if lower.contains("ssh config") { group.hasSshConfig = true; matched = true }
        if lower.contains("mdns") || lower.contains("bonjour") { group.hasMdns = true; matched = true }
        if lower.contains("lan") { group.hasLan = true; matched = true }
        if !matched { group.hasLan = true }
    }

    private static func normalizeOsHint(_ hint: String) -> String {
        switch hint.trimmingCharacters(in: .whitespacesAndNewlines).uppercased() {
        case "LINUX": return "LINUX"
        case "WINDOWS": return "WINDOWS"
        case "MACOS", "DARWIN": return "MACOS"
        default: return "SSH"
        }
    }

    private static func extractKeys(_ host: DiscoveredLanHost) -> Set<String> {
        var keys = Set<String>()
        addKey(&keys, host.host)
        addKey(&keys, host.hostname)
        for alias in host.aliases {
            addKey(&keys, alias)
        }
        return keys
    }

    private static func addKey(_ keys: inout Set<String>, _ value: String) {
        var clean = value.trimmingCharacters(in: .whitespacesAndNewlines)
        while clean.hasSuffix(".") { clean.removeLast() }
        guard !clean.isEmpty else { return }
        let lower = clean.lowercased()
        keys.insert(lower)
        if lower.hasSuffix(".local") && lower.count > 6 {
            keys.insert(String(lower.dropLast(6)))
        }
    }
}
