import CryptoKit
import Darwin
import Foundation
import Network
import Security
import TesselCore

public enum MacRemoteError: Error, LocalizedError, CustomStringConvertible, Sendable {
    case certificatePinMismatch(expected: String, observed: String)
    case authenticationFailed(String)
    case rateLimited(String)
    case connectionFailed(String)
    case identitySetupFailed(String)

    public var description: String {
        switch self {
        case .certificatePinMismatch(let exp, let obs):
            return "Certificate fingerprint mismatch. Expected \(exp), observed \(obs)."
        case .authenticationFailed(let msg):
            return msg
        case .rateLimited(let msg):
            return msg
        case .connectionFailed(let msg):
            return msg
        case .identitySetupFailed(let msg):
            return msg
        }
    }

    public var errorDescription: String? { description }
}

private struct MacAgentConfigFile: Codable {
    var agentId: String
    var token: String
}

/// Self-signed TLS 1.3 PKCS#12 identity + pairing token for `MacAgentServer`.
public final class MacAgentIdentity: @unchecked Sendable {
    public let agentId: String
    public let hostname: String
    public let token: String
    public let fingerprintSha256: String
    public let fingerprintPrefix: String
    public let secIdentity: SecIdentity

    private init(
        agentId: String,
        hostname: String,
        token: String,
        fingerprintSha256: String,
        secIdentity: SecIdentity
    ) {
        self.agentId = agentId
        self.hostname = hostname
        self.token = token
        self.fingerprintSha256 = fingerprintSha256
        self.fingerprintPrefix = String(fingerprintSha256.filter { $0 != ":" }.prefix(16))
        self.secIdentity = secIdentity
    }

    public static func defaultConfigDirectory() -> URL {
        let fm = FileManager.default
        if let appSupport = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first {
            return appSupport.appendingPathComponent("TesselAgent", isDirectory: true)
        }
        return fm.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/TesselAgent", isDirectory: true)
    }

    /// Loads or generates `cert.pem`, `key.pem`, `identity.p12`, and `config.json` with `0600` permissions.
    public static func loadOrCreate(configDir: URL, tokenOverride: String? = nil) throws -> MacAgentIdentity {
        let fm = FileManager.default
        try fm.createDirectory(at: configDir, withIntermediateDirectories: true)

        let hostname = Host.current().localizedName ?? ProcessInfo.processInfo.hostName
        let cfgURL = configDir.appendingPathComponent("config.json")
        let certURL = configDir.appendingPathComponent("cert.pem")
        let keyURL = configDir.appendingPathComponent("key.pem")
        let p12URL = configDir.appendingPathComponent("identity.p12")

        var cfg: MacAgentConfigFile
        if fm.fileExists(atPath: cfgURL.path),
           let data = try? Data(contentsOf: cfgURL),
           let decoded = try? JSONDecoder().decode(MacAgentConfigFile.self, from: data) {
            cfg = decoded
        } else {
            cfg = MacAgentConfigFile(agentId: generateAgentId(), token: generatePairingToken())
            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            let data = try encoder.encode(cfg)
            try data.write(to: cfgURL, options: .atomic)
            try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: cfgURL.path)
        }

        if let ov = tokenOverride?.trimmingCharacters(in: .whitespacesAndNewlines), !ov.isEmpty {
            cfg.token = ov
        }

        if !fm.fileExists(atPath: p12URL.path) || !fm.fileExists(atPath: certURL.path) {
            try generateSelfSignedIdentity(hostname: hostname, certURL: certURL, keyURL: keyURL, p12URL: p12URL)
        }

        let p12Data = try Data(contentsOf: p12URL)
        let options: [String: Any] = [kSecImportExportPassphrase as String: "tessel-local"]
        var items: CFArray?
        let status = SecPKCS12Import(p12Data as CFData, options as CFDictionary, &items)
        guard status == errSecSuccess,
              let list = items as? [[String: Any]],
              let first = list.first,
              let rawIdentity = first[kSecImportItemIdentity as String] else {
            throw MacRemoteError.identitySetupFailed("SecPKCS12Import failed with OSStatus \(status).")
        }

        // CoreFoundation type cast verified by SecPKCS12Import contract
        let identity = rawIdentity as! SecIdentity
        var certRef: SecCertificate?
        let certStatus = SecIdentityCopyCertificate(identity, &certRef)
        guard certStatus == errSecSuccess, let leafCert = certRef else {
            throw MacRemoteError.identitySetupFailed("SecIdentityCopyCertificate failed (\(certStatus)).")
        }

        let der = SecCertificateCopyData(leafCert) as Data
        let digest = Data(SHA256.hash(data: der))
        let fp = RemoteEndpointHelpers.formatFingerprintSha256(digest)

        return MacAgentIdentity(
            agentId: cfg.agentId,
            hostname: hostname,
            token: cfg.token,
            fingerprintSha256: fp,
            secIdentity: identity
        )
    }

    private static func generateSelfSignedIdentity(hostname: String, certURL: URL, keyURL: URL, p12URL: URL) throws {
        // Keep X.509 Common Name strictly within the 64-byte RFC 5280 ASN.1 limit
        let filtered = hostname.filter { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == ".") }
        let truncated = String(filtered.prefix(40))
        let cn = truncated.isEmpty ? "tessel-mac" : truncated

        try runOpenSSL([
            "ecparam", "-name", "prime256v1", "-genkey", "-noout",
            "-out", keyURL.path
        ])

        try runOpenSSL([
            "req", "-new", "-x509",
            "-key", keyURL.path,
            "-out", certURL.path,
            "-days", "3650",
            "-subj", "/CN=Tessel Agent (\(cn))"
        ])

        try runOpenSSL([
            "pkcs12", "-export",
            "-out", p12URL.path,
            "-inkey", keyURL.path,
            "-in", certURL.path,
            "-passout", "pass:tessel-local"
        ])

        let fm = FileManager.default
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: keyURL.path)
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: certURL.path)
        try? fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: p12URL.path)
    }

    private static func runOpenSSL(_ args: [String]) throws {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/openssl")
        proc.arguments = args
        let errPipe = Pipe()
        proc.standardError = errPipe
        proc.standardOutput = Pipe()
        try proc.run()
        proc.waitUntilExit()
        guard proc.terminationStatus == 0 else {
            let errText = String(data: errPipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8) ?? ""
            throw MacRemoteError.identitySetupFailed("openssl exited \(proc.terminationStatus): \(errText)")
        }
    }

    private static func generateAgentId() -> String {
        var bytes = [UInt8](repeating: 0, count: 8)
        _ = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        return "mac-" + bytes.map { String(format: "%02x", $0) }.joined()
    }

    private static func generatePairingToken() -> String {
        let alphabet = Array("ABCDEFGHJKLMNPQRSTUVWXYZ23456789")
        var bytes = [UInt8](repeating: 0, count: 16)
        _ = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        var out = "TESL-"
        for i in 0..<16 {
            if i > 0 && i % 4 == 0 { out.append("-") }
            out.append(alphabet[Int(bytes[i]) % alphabet.count])
        }
        return out
    }
}

/// Async read/write framing helper over `NWConnection`.
private final class NWFrameChannel: @unchecked Sendable {
    private let connection: NWConnection

    init(connection: NWConnection) {
        self.connection = connection
    }

    func send(_ data: Data) async throws {
        try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
            connection.send(content: data, completion: .contentProcessed { err in
                if let err {
                    cont.resume(throwing: err)
                } else {
                    cont.resume(returning: ())
                }
            })
        }
    }

    func receiveExact(_ length: Int) async throws -> Data? {
        if length == 0 { return Data() }
        var accumulated = Data()
        accumulated.reserveCapacity(length)

        while accumulated.count < length {
            let remaining = length - accumulated.count
            let chunk: Data? = try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Data?, Error>) in
                connection.receive(minimumIncompleteLength: 1, maximumLength: remaining) { data, _, isComplete, err in
                    if let err {
                        cont.resume(throwing: err)
                        return
                    }
                    if let data, !data.isEmpty {
                        cont.resume(returning: data)
                        return
                    }
                    if isComplete {
                        cont.resume(returning: nil)
                        return
                    }
                    cont.resume(throwing: CborFormatError.invalidData("Connection closed mid-frame."))
                }
            }
            guard let chunk else {
                if accumulated.isEmpty { return nil }
                throw CborFormatError.invalidData("Connection closed mid-frame.")
            }
            accumulated.append(chunk)
        }
        return accumulated
    }

    func readFrame() async throws -> (WireFrameHeader, Data)? {
        guard let headerData = try await receiveExact(TesselWireConstants.frameHeaderBytes) else {
            return nil
        }
        let header = try TesselWireCodec.decodeFrameHeader(headerData)
        if header.payloadLength == 0 {
            return (header, Data())
        }
        guard let body = try await receiveExact(header.payloadLength) else {
            throw CborFormatError.invalidData("Connection closed mid-frame payload.")
        }
        return (header, body)
    }
}

/// Demand-driven, strictly read-only TLS 1.3 `tessel-wire/1` server for macOS (`tessel-agent` & loopback tests).
public final class MacAgentServer: @unchecked Sendable {
    private let identity: MacAgentIdentity
    private let telemetryProvider: TelemetryProviding
    private let processProvider: ProcessTelemetryProviding
    private let agentVersion: String
    private let queue = DispatchQueue(label: "tessel.mac.agent.server", qos: .utility)

    private var listener: NWListener?
    private var activeTasks: [Task<Void, Never>] = []
    private var authFailures: [String: (count: Int, lastFailure: Date)] = [:]
    private let lock = NSLock()

    public private(set) var listeningPort: UInt16?

    public init(
        identity: MacAgentIdentity,
        telemetryProvider: TelemetryProviding,
        processProvider: ProcessTelemetryProviding,
        agentVersion: String = RemoteAgentDeployer.defaultAppVersion
    ) {
        self.identity = identity
        self.telemetryProvider = telemetryProvider
        self.processProvider = processProvider
        self.agentVersion = agentVersion
    }

    public func start(port: UInt16, advertiseBonjour: Bool = true, bindAddress: String? = nil) async throws -> UInt16 {
        let tlsOptions = NWProtocolTLS.Options()
        if let secId = sec_identity_create(identity.secIdentity) {
            sec_protocol_options_set_local_identity(tlsOptions.securityProtocolOptions, secId)
        }
        sec_protocol_options_set_min_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv12)
        sec_protocol_options_set_max_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv13)

        let tcpOptions = NWProtocolTCP.Options()
        tcpOptions.noDelay = true
        let params = NWParameters(tls: tlsOptions, tcp: tcpOptions)

        let nwPort: NWEndpoint.Port = (port == 0) ? .any : (NWEndpoint.Port(rawValue: port) ?? .any)
        let trimmedBind = bindAddress?.trimmingCharacters(in: .whitespacesAndNewlines)
        let listener: NWListener
        if let bind = trimmedBind, !bind.isEmpty, bind != "0.0.0.0", bind != "::" {
            params.requiredLocalEndpoint = NWEndpoint.hostPort(host: NWEndpoint.Host(bind), port: nwPort)
            listener = try NWListener(using: params)
        } else {
            listener = try NWListener(using: params, on: nwPort)
        }

        if advertiseBonjour {
            var txt = NWTXTRecord()
            txt["v"] = "1"
            txt["os"] = "macos"
            txt["id"] = identity.agentId
            txt["fp"] = identity.fingerprintPrefix
            txt["host"] = identity.hostname
            listener.service = NWListener.Service(name: identity.hostname, type: TesselWireConstants.mdnsServiceType, txtRecord: txt)
        }

        listener.newConnectionHandler = { [weak self] conn in
            guard let self else {
                conn.cancel()
                return
            }
            let task = Task<Void, Never> { [weak self] in
                guard let self else { return }
                await self.handleConnection(conn)
            }
            self.lock.lock()
            self.activeTasks.append(task)
            self.lock.unlock()
        }

        let boundPort: UInt16 = try await withCheckedThrowingContinuation { cont in
            let once = OnceFlag()
            listener.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    guard once.trySet() else { return }
                    let p = listener.port?.rawValue ?? port
                    cont.resume(returning: p)
                case .failed(let err):
                    guard once.trySet() else { return }
                    cont.resume(throwing: MacRemoteError.connectionFailed("NWListener failed: \(err)"))
                case .cancelled:
                    guard once.trySet() else { return }
                    cont.resume(throwing: MacRemoteError.connectionFailed("NWListener cancelled."))
                default:
                    break
                }
            }
            listener.start(queue: queue)
        }

        self.listener = listener
        self.listeningPort = boundPort
        return boundPort
    }

    public func stop() {
        listener?.cancel()
        listener = nil
        lock.lock()
        let tasks = activeTasks
        activeTasks.removeAll()
        lock.unlock()
        for t in tasks { t.cancel() }
    }

    private func handleConnection(_ connection: NWConnection) async {
        defer { connection.cancel() }

        let ready: Bool = await withCheckedContinuation { cont in
            let once = OnceFlag()
            connection.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    guard once.trySet() else { return }
                    cont.resume(returning: true)
                case .failed, .cancelled:
                    guard once.trySet() else { return }
                    cont.resume(returning: false)
                default:
                    break
                }
            }
            connection.start(queue: queue)
        }
        guard ready else { return }

        let channel = NWFrameChannel(connection: connection)

        guard let (helloHeader, helloPayload) = try? await channel.readFrame(),
              helloHeader.messageType == .clientHello,
              let hello = try? TesselWireCodec.decodeClientHello(helloPayload) else {
            if let err = try? TesselWireCodec.encodeError(WireErrorMessage(code: .badFrame, message: "Expected valid ClientHello")) {
                try? await channel.send(err)
            }
            return
        }

        guard hello.protocolVersion == TesselWireConstants.protocolVersion else {
            if let err = try? TesselWireCodec.encodeError(WireErrorMessage(code: .unsupportedVersion, message: "Unsupported protocol version")) {
                try? await channel.send(err)
            }
            return
        }

        // Identical per-IP auth failure throttling across Windows, Linux, and macOS
        let peerKey = Self.peerIpKey(from: connection.endpoint)
        let eval = evaluateAuthThrottle(peerKey: peerKey)
        if eval.delayMs > 0 {
            try? await Task.sleep(nanoseconds: UInt64(eval.delayMs) * 1_000_000)
        }
        if eval.isRateLimited {
            if let err = try? TesselWireCodec.encodeError(WireErrorMessage(code: .rateLimited, message: "Too many failed authentication attempts; try again later")) {
                try? await channel.send(err)
            }
            return
        }

        guard RemoteEndpointHelpers.fixedTimeTokenEquals(hello.token, identity.token) else {
            recordAuthFailure(peerKey: peerKey)
            if let err = try? TesselWireCodec.encodeError(WireErrorMessage(code: .authFailed, message: "Invalid pairing token")) {
                try? await channel.send(err)
            }
            return
        }

        clearAuthFailures(peerKey: peerKey)

        // Send initial static ServerManifest + TelemetryTick immediately
        guard let initialSnap = try? await telemetryProvider.sample() else { return }
        let manifest = ServerManifestMessage.fromSnapshot(
            agentId: identity.agentId,
            hostname: identity.hostname,
            osKind: "macos",
            osVersion: ProcessInfo.processInfo.operatingSystemVersionString,
            arch: Self.currentArch(),
            agentVersion: agentVersion,
            snapshot: initialSnap
        )
        do {
            try await channel.send(try TesselWireCodec.encodeServerManifest(manifest))
            try await channel.send(try TesselWireCodec.encodeTelemetryTick(.fromSnapshot(initialSnap)))
        } catch {
            return
        }

        let stateBox = ConnectionSessionState(intervalMs: AppSettings.normalizeSamplingIntervalMs(hello.intervalMs))

        let tickTask = Task { [weak self] in
            while !Task.isCancelled {
                let waitMs = stateBox.getIntervalMs()
                try? await Task.sleep(nanoseconds: UInt64(waitMs) * 1_000_000)
                if Task.isCancelled { break }
                guard let self else { break }

                do {
                    let snap = try await self.telemetryProvider.sample()
                    try await channel.send(try TesselWireCodec.encodeTelemetryTick(.fromSnapshot(snap)))

                    if let (mode, pid) = stateBox.getProcessSub() {
                        let nowMs = Int64(Date().timeIntervalSince1970 * 1000.0)
                        switch mode {
                        case .all:
                            let list = try await self.processProvider.sampleProcesses()
                            try await channel.send(try TesselWireCodec.encodeProcessListTick(
                                ProcessListTickMessage(timestampUnixMs: nowMs, processes: list)
                            ))
                        case .single:
                            if let pid {
                                let prev = stateBox.getLastSingle()
                                let single = try await self.processProvider.sampleSingleProcess(pid: pid, lastKnown: prev)
                                stateBox.setLastSingle(single)
                                try await channel.send(try TesselWireCodec.encodeSingleProcessTick(
                                    SingleProcessTickMessage(timestampUnixMs: nowMs, process: single)
                                ))
                            }
                        }
                    }
                } catch {
                    break
                }
            }
        }
        defer { tickTask.cancel() }

        // Read client control messages
        while !Task.isCancelled {
            guard let (header, payload) = try? await channel.readFrame() else {
                break
            }
            switch header.messageType {
            case .setCadence:
                if let sc = try? TesselWireCodec.decodeSetCadence(payload) {
                    stateBox.setIntervalMs(sc.intervalMs)
                }
            case .processSubscribe:
                if let sub = try? TesselWireCodec.decodeProcessSubscribe(payload) {
                    stateBox.setProcessSub((sub.mode, sub.pid))
                    let nowMs = Int64(Date().timeIntervalSince1970 * 1000.0)
                    switch sub.mode {
                    case .all:
                        if let list = try? await processProvider.sampleProcesses(),
                           let frame = try? TesselWireCodec.encodeProcessListTick(ProcessListTickMessage(timestampUnixMs: nowMs, processes: list)) {
                            try? await channel.send(frame)
                        }
                    case .single:
                        if let pid = sub.pid,
                           let single = try? await processProvider.sampleSingleProcess(pid: pid, lastKnown: nil) {
                            stateBox.setLastSingle(single)
                            if let frame = try? TesselWireCodec.encodeSingleProcessTick(SingleProcessTickMessage(timestampUnixMs: nowMs, process: single)) {
                                try? await channel.send(frame)
                            }
                        }
                    }
                }
            case .processUnsubscribe:
                stateBox.setProcessSub(nil)
            case .ping:
                if let ping = try? TesselWireCodec.decodePing(payload),
                   let pong = try? TesselWireCodec.encodePong(PongMessage(seq: ping.seq, sentUnixMs: ping.sentUnixMs)) {
                    try? await channel.send(pong)
                }
            default:
                if let err = try? TesselWireCodec.encodeError(WireErrorMessage(code: .badFrame, message: "Unsupported message type 0x\(String(format: "%02X", header.rawMessageType))")) {
                    try? await channel.send(err)
                }
            }
        }
    }

    private func evaluateAuthThrottle(peerKey: String) -> (delayMs: Int, isRateLimited: Bool) {
        lock.lock()
        defer { lock.unlock() }
        guard let record = authFailures[peerKey] else { return (0, false) }
        if Date().timeIntervalSince(record.lastFailure) >= AuthThrottlePolicy.windowSeconds {
            authFailures.removeValue(forKey: peerKey)
            return (0, false)
        }
        return AuthThrottlePolicy.evaluate(failureCount: record.count)
    }

    private func recordAuthFailure(peerKey: String) {
        lock.lock()
        let prev = authFailures[peerKey]?.count ?? 0
        authFailures[peerKey] = (prev + 1, Date())
        lock.unlock()
    }

    private func clearAuthFailures(peerKey: String) {
        lock.lock()
        authFailures.removeValue(forKey: peerKey)
        lock.unlock()
    }

    private static func peerIpKey(from endpoint: NWEndpoint) -> String {
        if case .hostPort(let host, _) = endpoint {
            return "\(host)"
        }
        return "unknown"
    }

    private static func currentArch() -> String {
        #if arch(arm64)
        return "arm64"
        #else
        return "x86_64"
        #endif
    }
}

private final class ConnectionSessionState: @unchecked Sendable {
    private let lock = NSLock()
    private var intervalMs: Int
    private var processSub: (ProcessSubscriptionMode, Int?)?
    private var lastSingle: ProcessMetricsSnapshot?

    init(intervalMs: Int) { self.intervalMs = intervalMs }

    func getIntervalMs() -> Int { lock.lock(); defer { lock.unlock() }; return intervalMs }
    func setIntervalMs(_ ms: Int) { lock.lock(); intervalMs = AppSettings.normalizeSamplingIntervalMs(ms); lock.unlock() }
    func getProcessSub() -> (ProcessSubscriptionMode, Int?)? { lock.lock(); defer { lock.unlock() }; return processSub }
    func setProcessSub(_ sub: (ProcessSubscriptionMode, Int?)?) {
        lock.lock()
        processSub = sub
        lastSingle = nil
        lock.unlock()
    }
    func getLastSingle() -> ProcessMetricsSnapshot? { lock.lock(); defer { lock.unlock() }; return lastSingle }
    func setLastSingle(_ s: ProcessMetricsSnapshot?) { lock.lock(); lastSingle = s; lock.unlock() }
}

/// Persistent TLS 1.3 `tessel-wire/1` client using `Network.framework` with leaf SHA-256 TOFU pinning.
public final class MacRemoteAgentClient: RemoteAgentClientProtocol, @unchecked Sendable {
    private let queue = DispatchQueue(label: "tessel.mac.remote.client", qos: .userInitiated)
    private var connection: NWConnection?
    private var channel: NWFrameChannel?
    private var readTask: Task<Void, Never>?
    private var pingTask: Task<Void, Never>?
    private var pingSeq: UInt64 = 0

    public private(set) var state: RemoteConnectionState = .disconnected
    public private(set) var manifest: ServerManifestMessage?
    public private(set) var latencyMs: Int?
    public private(set) var lastError: String?

    public var onStateChanged: ((RemoteConnectionState) -> Void)?
    public var onManifestReceived: ((ServerManifestMessage) -> Void)?
    public var onTelemetryReceived: ((SystemTelemetrySnapshot) -> Void)?
    public var onProcessListReceived: (([ProcessMetricsSnapshot]) -> Void)?
    public var onSingleProcessReceived: ((ProcessMetricsSnapshot?) -> Void)?
    public var onLatencyUpdated: ((Int?) -> Void)?

    public init() {}

    public func probeCertificate(host: String, port: Int) async throws -> TlsProbeResult {
        guard let nwPort = NWEndpoint.Port(rawValue: UInt16(clamping: port)) else {
            throw MacRemoteError.connectionFailed("Invalid port \(port).")
        }

        let observedBox = FingerprintBox()
        let tlsOptions = NWProtocolTLS.Options()
        sec_protocol_options_set_min_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv12)
        sec_protocol_options_set_max_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv13)
        sec_protocol_options_set_verify_block(tlsOptions.securityProtocolOptions, { _, secTrust, complete in
            let trust = sec_trust_copy_ref(secTrust).takeRetainedValue()
            if let fp = Self.extractLeafFingerprint(trust) {
                observedBox.set(fp)
                complete(true)
            } else {
                complete(false)
            }
        }, queue)

        let conn = NWConnection(host: NWEndpoint.Host(host), port: nwPort, using: NWParameters(tls: tlsOptions, tcp: NWProtocolTCP.Options()))
        defer { conn.cancel() }

        try await waitForReady(conn)
        guard let fp = observedBox.get(), !fp.isEmpty else {
            throw MacRemoteError.connectionFailed("Remote agent did not present a TLS certificate.")
        }
        return TlsProbeResult(host: host, port: port, certificateFingerprintSha256: fp)
    }

    public func connect(device: SavedRemoteDevice, token: String, intervalMs: Int) async throws -> ServerManifestMessage {
        await disconnect()

        let expectedFp = RemoteEndpointHelpers.normalizeFingerprint(device.certificateFingerprintSha256)
        guard !expectedFp.isEmpty else {
            setState(.certificateMismatch, error: "Missing pinned certificate fingerprint.")
            throw MacRemoteError.certificatePinMismatch(expected: "(empty)", observed: "(unverified)")
        }

        guard let nwPort = NWEndpoint.Port(rawValue: UInt16(clamping: device.port)) else {
            throw MacRemoteError.connectionFailed("Invalid port \(device.port).")
        }

        setState(.connecting, error: nil)

        let mismatchBox = FingerprintBox()
        let tlsOptions = NWProtocolTLS.Options()
        sec_protocol_options_set_min_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv12)
        sec_protocol_options_set_max_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv13)
        sec_protocol_options_set_verify_block(tlsOptions.securityProtocolOptions, { _, secTrust, complete in
            let trust = sec_trust_copy_ref(secTrust).takeRetainedValue()
            guard let observed = Self.extractLeafFingerprint(trust) else {
                mismatchBox.set("(missing)")
                complete(false)
                return
            }
            if observed == expectedFp {
                complete(true)
            } else {
                mismatchBox.set(observed)
                complete(false)
            }
        }, queue)

        let tcpOptions = NWProtocolTCP.Options()
        tcpOptions.noDelay = true
        let conn = NWConnection(host: NWEndpoint.Host(device.host), port: nwPort, using: NWParameters(tls: tlsOptions, tcp: tcpOptions))

        do {
            do {
                try await waitForReady(conn)
            } catch {
                if let obs = mismatchBox.get() {
                    setState(.certificateMismatch, error: "Certificate fingerprint mismatch (\(obs.prefix(17))...).")
                    throw MacRemoteError.certificatePinMismatch(expected: expectedFp, observed: obs)
                }
                throw error
            }

            let ch = NWFrameChannel(connection: conn)
            let hello = try TesselWireCodec.encodeClientHello(ClientHelloMessage(
                protocolVersion: TesselWireConstants.protocolVersion,
                token: token,
                clientName: Host.current().localizedName ?? "Tessel-macOS",
                intervalMs: intervalMs
            ))
            try await ch.send(hello)

            guard let (firstHeader, firstPayload) = try await ch.readFrame() else {
                throw MacRemoteError.connectionFailed("Agent closed connection before ServerManifest.")
            }

            if firstHeader.messageType == .error {
                let err = try TesselWireCodec.decodeError(firstPayload)
                if err.code == .authFailed {
                    setState(.authFailed, error: err.message)
                    throw MacRemoteError.authenticationFailed(err.message)
                }
                throw MacRemoteError.connectionFailed("Agent error: \(err.message)")
            }

            guard firstHeader.messageType == .serverManifest else {
                throw CborFormatError.invalidData("Expected ServerManifest.")
            }

            let m = try TesselWireCodec.decodeServerManifest(firstPayload)
            self.connection = conn
            self.channel = ch
            self.manifest = m
            setState(.connected, error: nil)
            onManifestReceived?(m)

            self.readTask = Task { [weak self] in
                await self?.readLoop(channel: ch)
            }
            self.pingTask = Task { [weak self] in
                await self?.pingLoop(channel: ch)
            }

            return m
        } catch {
            conn.cancel()
            if state == .connecting {
                setState(.reconnecting, error: error.localizedDescription)
            }
            throw error
        }
    }

    public func setCadence(intervalMs: Int) async throws {
        guard state == .connected, let ch = channel else { return }
        try await ch.send(try TesselWireCodec.encodeSetCadence(SetCadenceMessage(intervalMs: intervalMs)))
    }

    public func subscribeProcesses(mode: ProcessSubscriptionMode, pid: Int?) async throws {
        guard state == .connected, let ch = channel else { return }
        try await ch.send(try TesselWireCodec.encodeProcessSubscribe(ProcessSubscribeMessage(mode: mode, pid: pid)))
    }

    public func unsubscribeProcesses() async throws {
        guard state == .connected, let ch = channel else { return }
        try await ch.send(try TesselWireCodec.encodeProcessUnsubscribe())
    }

    public func disconnect() async {
        readTask?.cancel()
        readTask = nil
        pingTask?.cancel()
        pingTask = nil
        connection?.cancel()
        connection = nil
        channel = nil
        latencyMs = nil
        onLatencyUpdated?(nil)
        setState(.disconnected, error: nil)
    }

    private func readLoop(channel: NWFrameChannel) async {
        while !Task.isCancelled {
            do {
                guard let (header, payload) = try await channel.readFrame() else {
                    break
                }
                switch header.messageType {
                case .serverManifest:
                    let m = try TesselWireCodec.decodeServerManifest(payload)
                    self.manifest = m
                    onManifestReceived?(m)
                case .telemetryTick:
                    if let m = self.manifest {
                        let tick = try TesselWireCodec.decodeTelemetryTick(payload)
                        let snap = RemoteSnapshotReassembler.reassemble(manifest: m, tick: tick)
                        onTelemetryReceived?(snap)
                    }
                case .processListTick:
                    let list = try TesselWireCodec.decodeProcessListTick(payload)
                    onProcessListReceived?(list.processes)
                case .singleProcessTick:
                    let single = try TesselWireCodec.decodeSingleProcessTick(payload)
                    onSingleProcessReceived?(single.process)
                case .pong:
                    let pong = try TesselWireCodec.decodePong(payload)
                    let nowMs = Int64(Date().timeIntervalSince1970 * 1000.0)
                    let rtt = Int(min(max(nowMs - pong.sentUnixMs, 0), 60_000))
                    self.latencyMs = rtt
                    onLatencyUpdated?(rtt)
                case .error:
                    let err = try TesselWireCodec.decodeError(payload)
                    self.lastError = err.message
                    if err.code == .authFailed {
                        setState(.authFailed, error: err.message)
                        return
                    }
                default:
                    break
                }
            } catch {
                self.lastError = error.localizedDescription
                break
            }
        }

        if !Task.isCancelled && state == .connected {
            latencyMs = nil
            onLatencyUpdated?(nil)
            setState(.reconnecting, error: lastError ?? "Connection lost")
        }
    }

    private func pingLoop(channel: NWFrameChannel) async {
        while !Task.isCancelled {
            pingSeq &+= 1
            let nowMs = Int64(Date().timeIntervalSince1970 * 1000.0)
            if let frame = try? TesselWireCodec.encodePing(PingMessage(seq: pingSeq, sentUnixMs: nowMs)) {
                try? await channel.send(frame)
            }
            try? await Task.sleep(nanoseconds: 5_000_000_000)
        }
    }

    private func waitForReady(_ conn: NWConnection) async throws {
        try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
            let once = OnceFlag()
            conn.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    guard once.trySet() else { return }
                    cont.resume(returning: ())
                case .waiting(let err):
                    // Network.framework reports TLS verify failures & ECONNREFUSED via .waiting; fail fast for Tessel's reconnect loop
                    guard once.trySet() else { return }
                    conn.cancel()
                    cont.resume(throwing: MacRemoteError.connectionFailed("Connection rejected/waiting: \(err)"))
                case .failed(let err):
                    guard once.trySet() else { return }
                    cont.resume(throwing: MacRemoteError.connectionFailed("Connection failed: \(err)"))
                case .cancelled:
                    guard once.trySet() else { return }
                    cont.resume(throwing: MacRemoteError.connectionFailed("Connection cancelled."))
                default:
                    break
                }
            }
            conn.start(queue: queue)
        }
    }

    private func setState(_ next: RemoteConnectionState, error: String?) {
        self.lastError = error
        if self.state != next {
            self.state = next
            onStateChanged?(next)
        }
    }

    private static func extractLeafFingerprint(_ trust: SecTrust) -> String? {
        if let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate],
           let leaf = chain.first {
            let der = SecCertificateCopyData(leaf) as Data
            let digest = Data(SHA256.hash(data: der))
            return RemoteEndpointHelpers.formatFingerprintSha256(digest)
        }
        var evalError: CFError?
        _ = SecTrustEvaluateWithError(trust, &evalError)
        guard let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate],
              let leaf = chain.first else {
            return nil
        }
        let der = SecCertificateCopyData(leaf) as Data
        let digest = Data(SHA256.hash(data: der))
        return RemoteEndpointHelpers.formatFingerprintSha256(digest)
    }
}

private final class OnceFlag: @unchecked Sendable {
    private let lock = NSLock()
    private var flag = false

    func trySet() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if flag { return false }
        flag = true
        return true
    }
}

private final class FingerprintBox: @unchecked Sendable {
    private let lock = NSLock()
    private var value: String?

    func set(_ v: String) { lock.lock(); value = v; lock.unlock() }
    func get() -> String? { lock.lock(); defer { lock.unlock() }; return value }
}

public final class DefaultMacRemoteAgentClientFactory: RemoteAgentClientFactory {
    public init() {}
    public func createClient() -> RemoteAgentClientProtocol { MacRemoteAgentClient() }
}

/// Layered macOS discovery service combining:
/// 1) Local `~/.ssh/config` non-wildcard host ingestion,
/// 2) Native Bonjour (`NWBrowser` + `NetService` SRV resolution) for `_tessel._tcp`, `_ssh._tcp`, `_sftp-ssh._tcp`, and `_workstation._tcp`, and
/// 3) On-demand bounded TCP `22` (1-line SSH banner OS hint) and `7483` (TLS CN check) probing of ARP/Bonjour candidates
///    or explicit user-triggered `/24` LAN sweeps.
public final class BonjourDeviceDiscoveryService: NSObject, DeviceDiscoveryProviding, NetServiceDelegate, @unchecked Sendable {
    private static let maxProbeConcurrency = 48
    private static let connectTimeoutMs: Int32 = 350
    private static let bannerReadTimeoutMs: Int32 = 300

    private let queue = DispatchQueue(label: "tessel.mac.bonjour.browser", qos: .utility)
    private let lock = NSLock()
    private let sshConfigPath: String
    private let enableArpLookup: Bool

    private var tesselBrowser: NWBrowser?
    private var sshBrowser: NWBrowser?
    private var sftpBrowser: NWBrowser?
    private var workstationBrowser: NWBrowser?

    private var agentsById: [String: DiscoveredAgent] = [:]
    private var probedAgentsByEndpoint: [String: (agent: DiscoveredAgent, lastSeen: Date)] = [:]
    private var mdnsLanHostsByKey: [String: DiscoveredLanHost] = [:]
    private var workstationCandidatesByKey: [String: (hostname: String, host: String, lastSeen: Date)] = [:]
    private var sshConfigHosts: [DiscoveredLanHost] = []
    private var probedLanHostsByEndpoint: [String: (host: DiscoveredLanHost, lastSeen: Date)] = [:]

    private var resolvingTesselServices: [String: (service: NetService, meta: (agentId: String, displayName: String, fallbackHost: String, osKind: String, fp: String))] = [:]
    private var resolvingSshServices: [String: NetService] = [:]
    private var resolvingWorkstationServices: [String: (service: NetService, cleanedName: String)] = [:]

    private var scanGeneration: Int64 = 0
    private var activeScanTask: Task<Void, Never>?
    private var _isScanning: Bool = false
    private var _scanStatusText: String? = nil

    public var onDiscoveredAgentsChanged: (([DiscoveredAgent]) -> Void)?

    public var isScanning: Bool {
        lock.lock()
        defer { lock.unlock() }
        return _isScanning
    }

    public var scanStatusText: String? {
        lock.lock()
        defer { lock.unlock() }
        return _scanStatusText
    }

    public var discoveredAgents: [DiscoveredAgent] {
        lock.lock()
        defer { lock.unlock() }
        return mergedAgentsLocked()
    }

    public var discoveredLanHosts: [DiscoveredLanHost] {
        lock.lock()
        let cutoff = Date().addingTimeInterval(-300)
        var all = sshConfigHosts
        all.append(contentsOf: mdnsLanHostsByKey.values)
        all.append(contentsOf: probedLanHostsByEndpoint.values.filter { $0.lastSeen >= cutoff }.map(\.host))
        lock.unlock()
        return LanHostMerger.merge(all)
    }

    public convenience override init() {
        self.init(sshConfigPath: nil, enableArpLookup: true)
    }

    public init(sshConfigPath: String?, enableArpLookup: Bool = true) {
        if let custom = sshConfigPath, !custom.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            self.sshConfigPath = custom
        } else {
            self.sshConfigPath = FileManager.default.homeDirectoryForCurrentUser
                .appendingPathComponent(".ssh/config").path
        }
        self.enableArpLookup = enableArpLookup
        super.init()
    }

    public func start() {
        reloadSshConfig()
        lock.lock()
        if tesselBrowser != nil {
            lock.unlock()
            return
        }
        let tesselDesc = NWBrowser.Descriptor.bonjourWithTXTRecord(type: TesselWireConstants.mdnsServiceType, domain: nil)
        let tb = NWBrowser(for: tesselDesc, using: .tcp)
        self.tesselBrowser = tb

        let sshDesc = NWBrowser.Descriptor.bonjour(type: "_ssh._tcp", domain: nil)
        let sb = NWBrowser(for: sshDesc, using: .tcp)
        self.sshBrowser = sb

        let sftpDesc = NWBrowser.Descriptor.bonjour(type: "_sftp-ssh._tcp", domain: nil)
        let sfb = NWBrowser(for: sftpDesc, using: .tcp)
        self.sftpBrowser = sfb

        let wsDesc = NWBrowser.Descriptor.bonjour(type: "_workstation._tcp", domain: nil)
        let wb = NWBrowser(for: wsDesc, using: .tcp)
        self.workstationBrowser = wb
        lock.unlock()

        tb.browseResultsChangedHandler = { [weak self] results, _ in
            self?.handleTesselBrowseResults(results)
        }
        sb.browseResultsChangedHandler = { [weak self] results, _ in
            self?.handleSshBrowseResults(results, prefix: "ssh")
        }
        sfb.browseResultsChangedHandler = { [weak self] results, _ in
            self?.handleSshBrowseResults(results, prefix: "sftp")
        }
        wb.browseResultsChangedHandler = { [weak self] results, _ in
            self?.handleWorkstationBrowseResults(results)
        }

        tb.start(queue: queue)
        sb.start(queue: queue)
        sfb.start(queue: queue)
        wb.start(queue: queue)
    }

    public func stop() {
        lock.lock()
        let tb = tesselBrowser
        let sb = sshBrowser
        let sfb = sftpBrowser
        let wb = workstationBrowser
        let tServices = Array(resolvingTesselServices.values.map(\.service))
        let sServices = Array(resolvingSshServices.values)
        let wServices = Array(resolvingWorkstationServices.values.map(\.service))
        let scanTask = activeScanTask
        tesselBrowser = nil
        sshBrowser = nil
        sftpBrowser = nil
        workstationBrowser = nil
        resolvingTesselServices.removeAll()
        resolvingSshServices.removeAll()
        resolvingWorkstationServices.removeAll()
        activeScanTask = nil
        scanGeneration &+= 1
        _isScanning = false
        _scanStatusText = nil
        lock.unlock()

        scanTask?.cancel()
        tb?.cancel()
        sb?.cancel()
        sfb?.cancel()
        wb?.cancel()
        DispatchQueue.main.async {
            for svc in tServices { svc.stop() }
            for svc in sServices { svc.stop() }
            for svc in wServices { svc.stop() }
        }
    }

    public func refreshDiscovery(fullSubnetScan: Bool) async {
        let myGen: Int64
        let prevTask: Task<Void, Never>?
        lock.lock()
        prevTask = activeScanTask
        scanGeneration &+= 1
        myGen = scanGeneration
        _isScanning = true
        _scanStatusText = fullSubnetScan ? "Scanning local network..." : "Checking nearby devices..."
        lock.unlock()

        prevTask?.cancel()

        let task = Task<Void, Never> { [weak self] in
            guard let self else { return }
            defer {
                var notifySnapshot: [DiscoveredAgent]? = nil
                self.lock.lock()
                if self.scanGeneration == myGen {
                    self._isScanning = false
                    self._scanStatusText = nil
                    notifySnapshot = self.mergedAgentsLocked()
                }
                self.lock.unlock()
                if let snap = notifySnapshot {
                    self.onDiscoveredAgentsChanged?(snap)
                }
            }

            // Layer 1: Reload ~/.ssh/config immediately
            self.reloadSshConfig()
            self.notifyChanged()

            if Task.isCancelled { return }

            // Layer 3: Build candidate targets from SSH config, workstation candidates, ARP table, and optional /24 sweep
            let activeNics = Self.getActiveLanIpv4Interfaces()
            var localIps = Set<String>(["127.0.0.1", "localhost"])
            for nic in activeNics { localIps.insert(nic.address) }

            var targetsByKey: [String: (host: String, sshPort: Int, agentPort: Int, nameHint: String?)] = [:]
            func addTarget(host: String, sshPort: Int, agentPort: Int, nameHint: String?) {
                let trimmed = host.trimmingCharacters(in: .whitespacesAndNewlines)
                guard !trimmed.isEmpty, !localIps.contains(trimmed.lowercased()) else { return }
                let key = "\(trimmed.lowercased()):\(sshPort):\(agentPort)"
                if let existing = targetsByKey[key] {
                    if (existing.nameHint?.isEmpty ?? true), let hint = nameHint, !hint.isEmpty {
                        targetsByKey[key] = (trimmed, sshPort, agentPort, hint)
                    }
                } else {
                    targetsByKey[key] = (trimmed, sshPort, agentPort, nameHint)
                }
            }

            self.lock.lock()
            let cfgSnapshot = self.sshConfigHosts
            let wsCutoff = Date().addingTimeInterval(-300)
            let wsSnapshot = Array(self.workstationCandidatesByKey.values.filter { $0.lastSeen >= wsCutoff })
            self.lock.unlock()

            var wsNameByIp: [String: String] = [:]
            for ws in wsSnapshot {
                wsNameByIp[ws.host.lowercased()] = ws.hostname
                addTarget(host: ws.host, sshPort: 22, agentPort: TesselWireConstants.defaultPort, nameHint: ws.hostname)
            }

            for cfg in cfgSnapshot {
                addTarget(host: cfg.host, sshPort: cfg.sshPort, agentPort: TesselWireConstants.defaultPort, nameHint: cfg.hostname)
            }

            if self.enableArpLookup {
                let arpIps = await Self.readArpNeighbors()
                for ip in arpIps {
                    addTarget(host: ip, sshPort: 22, agentPort: TesselWireConstants.defaultPort, nameHint: wsNameByIp[ip.lowercased()])
                }
            }

            if fullSubnetScan {
                for nic in activeNics {
                    let ips = LanSubnetEnumerator.enumerateScanTargets(localIpv4: nic.address, subnetMask: nic.mask, maxHosts: 254)
                    for ip in ips {
                        addTarget(host: ip, sshPort: 22, agentPort: TesselWireConstants.defaultPort, nameHint: wsNameByIp[ip.lowercased()])
                    }
                }
            }

            let candidates = Array(targetsByKey.values)
            guard !candidates.isEmpty, !Task.isCancelled else { return }

            await withTaskGroup(of: Void.self) { group in
                var inFlight = 0
                for target in candidates {
                    if Task.isCancelled { break }
                    if inFlight >= Self.maxProbeConcurrency {
                        await group.next()
                        inFlight -= 1
                    }
                    inFlight += 1
                    group.addTask { [weak self] in
                        guard let self, !Task.isCancelled else { return }
                        await self.probeCandidate(
                            host: target.host,
                            sshPort: target.sshPort,
                            agentPort: target.agentPort,
                            nameHint: target.nameHint
                        )
                    }
                }
                await group.waitForAll()
            }
        }

        var shouldCancelStale = false
        lock.lock()
        if scanGeneration == myGen {
            activeScanTask = task
        } else {
            shouldCancelStale = true
        }
        lock.unlock()

        if shouldCancelStale {
            task.cancel()
        }

        await task.value
    }

    private func reloadSshConfig() {
        guard let content = try? String(contentsOfFile: sshConfigPath, encoding: .utf8) else {
            lock.lock()
            sshConfigHosts = []
            lock.unlock()
            return
        }
        let parsed = SshConfigParser.parse(content).map { entry in
            DiscoveredLanHost(
                hostname: entry.displayName,
                host: entry.host,
                sshPort: entry.port,
                osHint: "SSH",
                sshUsername: entry.username,
                source: "SSH Config",
                aliases: entry.aliases
            )
        }
        lock.lock()
        sshConfigHosts = parsed
        lock.unlock()
    }

    private func probeCandidate(host: String, sshPort: Int, agentPort: Int, nameHint: String?) async {
        var changed = false

        if (1...65535).contains(sshPort),
           let osHint = await Self.probeSshBanner(host: host, port: sshPort) {
            let display = (nameHint?.isEmpty == false) ? nameHint! : host
            let aliases = (nameHint?.isEmpty == false) ? [nameHint!] : []
            let lanHost = DiscoveredLanHost(
                hostname: display,
                host: host,
                sshPort: sshPort,
                osHint: osHint,
                sshUsername: nil,
                source: "LAN",
                aliases: aliases
            )
            lock.lock()
            probedLanHostsByEndpoint["\(host.lowercased()):\(sshPort)"] = (lanHost, Date())
            lock.unlock()
            changed = true
        }

        if (1...65535).contains(agentPort), !hasBonjourAgent(host: host, port: agentPort) {
            if let agent = await Self.probeTesselAgent(host: host, port: agentPort) {
                lock.lock()
                probedAgentsByEndpoint["\(host.lowercased()):\(agentPort)"] = (agent, Date())
                lock.unlock()
                changed = true
            }
        }

        if changed {
            notifyChanged()
        }
    }

    private func hasBonjourAgent(host: String, port: Int) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        return agentsById.values.contains {
            $0.port == port && $0.host.caseInsensitiveCompare(host) == .orderedSame
        }
    }

    private func mergedAgentsLocked() -> [DiscoveredAgent] {
        let cutoff = Date().addingTimeInterval(-180)
        var list = Array(agentsById.values)
        let endpoints = Set(list.map { "\($0.host.lowercased()):\($0.port)" })
        let fingerprints = Set(list.map { $0.fingerprintPrefix.lowercased() }.filter { !$0.isEmpty })

        for entry in probedAgentsByEndpoint.values where entry.lastSeen >= cutoff {
            let epKey = "\(entry.agent.host.lowercased()):\(entry.agent.port)"
            if endpoints.contains(epKey) { continue }
            let fpKey = entry.agent.fingerprintPrefix.lowercased()
            if !fpKey.isEmpty && fingerprints.contains(fpKey) { continue }
            list.append(entry.agent)
        }

        return list.sorted {
            $0.displayName.localizedCaseInsensitiveCompare($1.displayName) == .orderedAscending
        }
    }

    private func notifyChanged() {
        lock.lock()
        let snapshot = mergedAgentsLocked()
        lock.unlock()
        onDiscoveredAgentsChanged?(snapshot)
    }

    /// Opens a read-only TCP `NWConnection` to the SSH port, reads up to 256 bytes of the initial
    /// unauthenticated `SSH-2.0-...` greeting line, closes immediately, and classifies the OS hint.
    private static func probeSshBanner(host: String, port: Int) async -> String? {
        guard let nwPort = NWEndpoint.Port(rawValue: UInt16(clamping: port)) else { return nil }
        let probeQueue = DispatchQueue(label: "tessel.mac.ssh.probe", qos: .utility)
        let conn = NWConnection(host: NWEndpoint.Host(host), port: nwPort, using: .tcp)
        defer { conn.cancel() }

        let connected: Bool = await withCheckedContinuation { cont in
            let once = OnceFlag()
            conn.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    if once.trySet() { cont.resume(returning: true) }
                case .waiting, .failed, .cancelled:
                    if once.trySet() { cont.resume(returning: false) }
                default:
                    break
                }
            }
            conn.start(queue: probeQueue)
            probeQueue.asyncAfter(deadline: .now() + .milliseconds(Int(Self.connectTimeoutMs))) {
                if once.trySet() {
                    conn.cancel()
                    cont.resume(returning: false)
                }
            }
        }
        guard connected else { return nil }

        let bannerData: Data? = await withCheckedContinuation { cont in
            let once = OnceFlag()
            conn.receive(minimumIncompleteLength: 1, maximumLength: 256) { data, _, _, _ in
                if once.trySet() { cont.resume(returning: data) }
            }
            probeQueue.asyncAfter(deadline: .now() + .milliseconds(Int(Self.bannerReadTimeoutMs))) {
                if once.trySet() { cont.resume(returning: nil) }
            }
        }

        guard let bannerData, !bannerData.isEmpty else {
            // Connected cleanly on SSH port; banner timed out slowly -> surface as generic SSH
            return "SSH"
        }

        let raw = String(decoding: bannerData, as: UTF8.self)
        let firstLine = raw.components(separatedBy: .newlines).first ?? ""
        if !firstLine.lowercased().hasPrefix("ssh-") {
            return nil
        }
        return SshBannerClassifier.classifyOsHint(firstLine)
    }

    /// Performs a read-only TCP + unauthenticated TLS leaf inspection on port `7483` to detect running
    /// Tessel agents even when Bonjour is blocked, requiring `CN=Tessel Agent (<hostname>)`.
    private static func probeTesselAgent(host: String, port: Int) async -> DiscoveredAgent? {
        guard let nwPort = NWEndpoint.Port(rawValue: UInt16(clamping: port)) else { return nil }

        let probeQueue = DispatchQueue(label: "tessel.mac.agent.probe", qos: .utility)
        let certBox = ProbeCertBox()
        let tlsOptions = NWProtocolTLS.Options()
        sec_protocol_options_set_min_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv12)
        sec_protocol_options_set_max_tls_protocol_version(tlsOptions.securityProtocolOptions, .TLSv13)
        sec_protocol_options_set_verify_block(tlsOptions.securityProtocolOptions, { _, secTrust, complete in
            let trust = sec_trust_copy_ref(secTrust).takeRetainedValue()
            if let leaf = Self.extractLeafCertificate(trust) {
                let summary = (SecCertificateCopySubjectSummary(leaf) as String?) ?? ""
                let der = SecCertificateCopyData(leaf) as Data
                let digest = Data(SHA256.hash(data: der))
                let fp = RemoteEndpointHelpers.formatFingerprintSha256(digest)
                let prefix = String(fp.filter { $0 != ":" }.prefix(16))
                certBox.set(subject: summary, fpPrefix: prefix)
                complete(true)
            } else {
                complete(false)
            }
        }, probeQueue)

        let conn = NWConnection(host: NWEndpoint.Host(host), port: nwPort, using: NWParameters(tls: tlsOptions, tcp: NWProtocolTCP.Options()))
        defer { conn.cancel() }

        let ready: Bool = await withCheckedContinuation { cont in
            let once = OnceFlag()
            conn.stateUpdateHandler = { state in
                switch state {
                case .ready:
                    if once.trySet() { cont.resume(returning: true) }
                case .waiting, .failed, .cancelled:
                    if once.trySet() { cont.resume(returning: false) }
                default:
                    break
                }
            }
            conn.start(queue: probeQueue)
            probeQueue.asyncAfter(deadline: .now() + .milliseconds(1500)) {
                if once.trySet() {
                    conn.cancel()
                    cont.resume(returning: false)
                }
            }
        }
        guard ready,
              let info = certBox.get(),
              let agentHostname = NetworkDiscoveryHelpers.extractTesselAgentSubjectHostname(info.subject) else {
            return nil
        }

        return DiscoveredAgent(
            agentId: "probed-\(info.fpPrefix.lowercased())",
            displayName: agentHostname,
            host: host,
            port: port,
            osKind: "remote",
            fingerprintPrefix: info.fpPrefix
        )
    }

    private static func extractLeafCertificate(_ trust: SecTrust) -> SecCertificate? {
        if let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate],
           let leaf = chain.first {
            return leaf
        }
        var evalError: CFError?
        _ = SecTrustEvaluateWithError(trust, &evalError)
        guard let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate],
              let leaf = chain.first else {
            return nil
        }
        return leaf
    }

    private static func readArpNeighbors() async -> [String] {
        await Task.detached(priority: .utility) { () -> [String] in
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: "/usr/sbin/arp")
            proc.arguments = ["-an"]
            let outPipe = Pipe()
            proc.standardOutput = outPipe
            proc.standardError = Pipe()
            do {
                try proc.run()
                proc.waitUntilExit()
                let data = outPipe.fileHandleForReading.readDataToEndOfFile()
                let text = String(data: data, encoding: .utf8) ?? ""
                return ArpTableParser.parseIpv4Neighbors(text)
            } catch {
                return []
            }
        }.value
    }

    private static func getActiveLanIpv4Interfaces() -> [(address: String, mask: String)] {
        var results: [(String, String)] = []
        var ifaddrPtr: UnsafeMutablePointer<ifaddrs>? = nil
        guard getifaddrs(&ifaddrPtr) == 0, let first = ifaddrPtr else { return results }
        defer { freeifaddrs(ifaddrPtr) }

        var cursor: UnsafeMutablePointer<ifaddrs>? = first
        while let ifa = cursor {
            defer { cursor = ifa.pointee.ifa_next }
            let flags = Int32(ifa.pointee.ifa_flags)
            guard (flags & IFF_UP) != 0,
                  (flags & IFF_LOOPBACK) == 0,
                  let addrPtr = ifa.pointee.ifa_addr,
                  let maskPtr = ifa.pointee.ifa_netmask,
                  addrPtr.pointee.sa_family == UInt8(AF_INET) else {
                continue
            }

            var ipBuf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
            var maskBuf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
            var sinAddr = addrPtr.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee.sin_addr }
            var sinMask = maskPtr.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee.sin_addr }
            guard inet_ntop(AF_INET, &sinAddr, &ipBuf, socklen_t(INET_ADDRSTRLEN)) != nil,
                  inet_ntop(AF_INET, &sinMask, &maskBuf, socklen_t(INET_ADDRSTRLEN)) != nil else {
                continue
            }

            let ipStr = String(cString: ipBuf)
            let maskStr = String(cString: maskBuf)
            if let parsed = NetworkDiscoveryHelpers.parseIpv4UInt32(ipStr),
               NetworkDiscoveryHelpers.isRoutableLanUnicastIpv4(a: parsed.a, b: parsed.b, d: parsed.d) {
                results.append((ipStr, maskStr))
            }
        }
        return results
    }

    private func handleTesselBrowseResults(_ results: Set<NWBrowser.Result>) {
        var activeKeys: Set<String> = []
        var servicesToResolve: [(key: String, name: String, type: String, domain: String, meta: (agentId: String, displayName: String, fallbackHost: String, osKind: String, fp: String))] = []

        for r in results {
            guard case .service(let name, let type, let domain, _) = r.endpoint else { continue }
            var agentId = name
            var fallbackHost = "\(name).local"
            var osKind = "unknown"
            var fp = ""
            if case .bonjour(let txt) = r.metadata {
                if let id = txt["id"], !id.isEmpty { agentId = id }
                if let h = txt["host"], !h.isEmpty { fallbackHost = h.hasSuffix(".local") ? h : "\(h).local" }
                if let o = txt["os"], !o.isEmpty { osKind = o }
                if let f = txt["fp"] { fp = f }
            }
            activeKeys.insert(agentId)
            servicesToResolve.append((agentId, name, type, domain, (agentId, name, fallbackHost, osKind, fp)))
        }

        lock.lock()
        for existingId in Array(agentsById.keys) where !activeKeys.contains(existingId) {
            agentsById.removeValue(forKey: existingId)
        }
        for item in servicesToResolve {
            if agentsById[item.key] == nil {
                agentsById[item.key] = DiscoveredAgent(
                    agentId: item.meta.agentId,
                    displayName: item.meta.displayName,
                    host: item.meta.fallbackHost,
                    port: TesselWireConstants.defaultPort,
                    osKind: item.meta.osKind,
                    fingerprintPrefix: item.meta.fp
                )
            }
        }
        let snapshot = mergedAgentsLocked()
        lock.unlock()
        onDiscoveredAgentsChanged?(snapshot)

        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            for item in servicesToResolve {
                let svc = NetService(domain: item.domain, type: item.type, name: item.name)
                svc.delegate = self
                self.lock.lock()
                self.resolvingTesselServices[item.key] = (svc, item.meta)
                self.lock.unlock()
                svc.resolve(withTimeout: 5.0)
            }
        }
    }

    private func handleSshBrowseResults(_ results: Set<NWBrowser.Result>, prefix: String) {
        var activeKeys: Set<String> = []
        var toResolve: [(key: String, name: String, type: String, domain: String)] = []

        for r in results {
            guard case .service(let name, let type, let domain, _) = r.endpoint else { continue }
            let key = "\(prefix):\(name).\(domain)"
            activeKeys.insert(key)
            toResolve.append((key, name, type, domain))
        }

        lock.lock()
        for k in Array(mdnsLanHostsByKey.keys) where k.hasPrefix("\(prefix):") && !activeKeys.contains(k) {
            mdnsLanHostsByKey.removeValue(forKey: k)
        }
        for item in toResolve where mdnsLanHostsByKey[item.key] == nil {
            let cleanHost = item.name.hasSuffix(".local") ? item.name : "\(item.name).local"
            mdnsLanHostsByKey[item.key] = DiscoveredLanHost(
                hostname: item.name,
                host: cleanHost,
                sshPort: 22,
                osHint: "SSH",
                sshUsername: nil,
                source: "mDNS"
            )
        }
        let snapshot = mergedAgentsLocked()
        lock.unlock()
        onDiscoveredAgentsChanged?(snapshot)

        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            for item in toResolve {
                let svc = NetService(domain: item.domain, type: item.type, name: item.name)
                svc.delegate = self
                self.lock.lock()
                self.resolvingSshServices[item.key] = svc
                self.lock.unlock()
                svc.resolve(withTimeout: 5.0)
            }
        }
    }

    private func handleWorkstationBrowseResults(_ results: Set<NWBrowser.Result>) {
        var toResolve: [(key: String, cleanedName: String, name: String, type: String, domain: String)] = []
        for r in results {
            guard case .service(let name, let type, let domain, _) = r.endpoint else { continue }
            let cleaned = NetworkDiscoveryHelpers.cleanWorkstationName(name)
            let display = cleaned.isEmpty ? name : cleaned
            let key = "ws:\(display.lowercased())"
            toResolve.append((key, display, name, type, domain))
        }

        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            for item in toResolve {
                let svc = NetService(domain: item.domain, type: item.type, name: item.name)
                svc.delegate = self
                self.lock.lock()
                self.resolvingWorkstationServices[item.key] = (svc, item.cleanedName)
                self.lock.unlock()
                svc.resolve(withTimeout: 5.0)
            }
        }
    }

    public func netServiceDidResolveAddress(_ sender: NetService) {
        let resolvedPort = (sender.port > 0 && sender.port <= 65535) ? sender.port : nil
        let rawHost = sender.hostName?.trimmingCharacters(in: CharacterSet(charactersIn: "."))
        let resolvedHost = (rawHost?.isEmpty == false) ? rawHost! : nil
        let resolvedIpv4 = Self.extractIpv4Address(from: sender.addresses)

        var updated = false
        lock.lock()
        if let entry = resolvingTesselServices.first(where: { $0.value.service === sender }) {
            let meta = entry.value.meta
            agentsById[entry.key] = DiscoveredAgent(
                agentId: meta.agentId,
                displayName: meta.displayName,
                host: resolvedHost ?? meta.fallbackHost,
                port: resolvedPort ?? TesselWireConstants.defaultPort,
                osKind: meta.osKind,
                fingerprintPrefix: meta.fp
            )
            resolvingTesselServices.removeValue(forKey: entry.key)
            updated = true
        } else if let entry = resolvingSshServices.first(where: { $0.value === sender }) {
            mdnsLanHostsByKey[entry.key] = DiscoveredLanHost(
                hostname: sender.name,
                host: resolvedIpv4 ?? resolvedHost ?? "\(sender.name).local",
                sshPort: resolvedPort ?? 22,
                osHint: "SSH",
                sshUsername: nil,
                source: "mDNS"
            )
            resolvingSshServices.removeValue(forKey: entry.key)
            updated = true
        } else if let entry = resolvingWorkstationServices.first(where: { $0.value.service === sender }) {
            let host = resolvedIpv4 ?? resolvedHost ?? "\(entry.value.cleanedName).local"
            workstationCandidatesByKey[host.lowercased()] = (entry.value.cleanedName, host, Date())
            resolvingWorkstationServices.removeValue(forKey: entry.key)
        }
        let snapshot = mergedAgentsLocked()
        lock.unlock()

        if updated {
            onDiscoveredAgentsChanged?(snapshot)
        }
    }

    public func netService(_ sender: NetService, didNotResolve errorDict: [String: NSNumber]) {
        lock.lock()
        if let entry = resolvingTesselServices.first(where: { $0.value.service === sender }) {
            resolvingTesselServices.removeValue(forKey: entry.key)
        }
        if let entry = resolvingSshServices.first(where: { $0.value === sender }) {
            resolvingSshServices.removeValue(forKey: entry.key)
        }
        if let entry = resolvingWorkstationServices.first(where: { $0.value.service === sender }) {
            resolvingWorkstationServices.removeValue(forKey: entry.key)
        }
        lock.unlock()
    }

    private static func extractIpv4Address(from addresses: [Data]?) -> String? {
        guard let addresses else { return nil }
        for data in addresses {
            guard data.count >= MemoryLayout<sockaddr_in>.size else { continue }
            let ip: String? = data.withUnsafeBytes { raw in
                guard let base = raw.baseAddress else { return nil }
                let sa = base.assumingMemoryBound(to: sockaddr.self).pointee
                guard sa.sa_family == UInt8(AF_INET) else { return nil }
                var addr = base.assumingMemoryBound(to: sockaddr_in.self).pointee.sin_addr
                var buf = [CChar](repeating: 0, count: Int(INET_ADDRSTRLEN))
                guard inet_ntop(AF_INET, &addr, &buf, socklen_t(INET_ADDRSTRLEN)) != nil else { return nil }
                return String(cString: buf)
            }
            if let ip { return ip }
        }
        return nil
    }
}

private final class ProbeCertBox: @unchecked Sendable {
    private let lock = NSLock()
    private var value: (subject: String, fpPrefix: String)?

    func set(subject: String, fpPrefix: String) {
        lock.lock()
        value = (subject, fpPrefix)
        lock.unlock()
    }

    func get() -> (subject: String, fpPrefix: String)? {
        lock.lock()
        defer { lock.unlock() }
        return value
    }
}

private final class ProcessRunState: @unchecked Sendable {
    private let lock = NSLock()
    private var timedOut = false
    private var canceled = false
    private var finished = false
    private var process: Process?

    func attach(_ process: Process) -> Bool {
        lock.lock()
        defer { lock.unlock() }
        if canceled {
            return false
        }
        self.process = process
        return true
    }

    func markFinished() {
        lock.lock()
        finished = true
        lock.unlock()
    }

    func cancel(asTimeout: Bool) {
        lock.lock()
        let shouldTerminate = !finished
        if shouldTerminate {
            if asTimeout { timedOut = true } else { canceled = true }
        }
        let target = shouldTerminate ? process : nil
        lock.unlock()
        if let target, target.isRunning {
            target.terminate()
        }
    }

    func statusFlags() -> (timedOut: Bool, canceled: Bool) {
        lock.lock()
        defer { lock.unlock() }
        return (timedOut, canceled)
    }
}

private final class FileHandleBox: @unchecked Sendable {
    let handle: FileHandle
    init(_ handle: FileHandle) { self.handle = handle }
}

private final class DataBox: @unchecked Sendable {
    private let lock = NSLock()
    private var value = Data()

    func set(_ data: Data) {
        lock.lock()
        value = data
        lock.unlock()
    }

    func get() -> Data {
        lock.lock()
        defer { lock.unlock() }
        return value
    }
}

/// Live macOS SSH/SCP deployer invoking `/usr/bin/ssh` and `/usr/bin/scp` via `Process`
/// (with stdin script streaming, null stdin when non-interactive, concurrent pipe draining, and bounded timeouts).
public final class MacSshRemoteAgentDeployerService: RemoteAgentDeployerServing, @unchecked Sendable {
    public static let defaultProbeTimeoutSeconds: TimeInterval = 20.0
    public static let defaultCommandTimeoutSeconds: TimeInterval = 120.0

    public init() {}

    public func deployViaSsh(
        request: RemoteDeployRequest,
        onProgress: (@Sendable (String) -> Void)?
    ) async -> RemoteDeployResult {
        let trimmedHost = request.host.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedHost.isEmpty else {
            return RemoteDeployResult(success: false, summary: "Target host is required.", status: nil, rawOutput: "")
        }

        let trimmedUser = request.username.trimmingCharacters(in: .whitespacesAndNewlines)
        let userHost = trimmedUser.isEmpty ? trimmedHost : "\(trimmedUser)@\(trimmedHost)"
        let sshPort = (1...65535).contains(request.sshPort) ? request.sshPort : 22

        // Probe whether the remote SSH host is POSIX (Linux/macOS) or Windows OpenSSH
        onProgress?("Detecting target OS on \(userHost) via SSH...")
        let probe = await Self.runProcess(
            executable: "/usr/bin/ssh",
            arguments: RemoteAgentDeployer.buildSshProbeArguments(sshPort: sshPort, userHost: userHost),
            stdin: nil,
            timeoutSeconds: Self.defaultProbeTimeoutSeconds
        )
        if probe.canceled {
            return RemoteDeployResult(success: false, summary: "SSH deployment canceled.", status: nil, rawOutput: "")
        }
        if probe.timedOut {
            return RemoteDeployResult(
                success: false,
                summary: "Timed out detecting target OS on \(userHost) via SSH after \(Int(Self.defaultProbeTimeoutSeconds))s.",
                status: nil,
                rawOutput: probe.stderr
            )
        }

        let probeOutcome = RemoteAgentDeployer.classifyOsProbeResult(
            exitCode: probe.exitCode,
            stdout: probe.stdout,
            stderr: probe.stderr
        )
        if probeOutcome == .transportError {
            let trimmedErr = probe.stderr.trimmingCharacters(in: .whitespacesAndNewlines)
            let reason = trimmedErr.isEmpty ? "SSH exited with code \(probe.exitCode)." : trimmedErr
            return RemoteDeployResult(
                success: false,
                summary: "SSH connection failed while detecting target OS on \(userHost): \(reason)",
                status: nil,
                rawOutput: trimmedErr.isEmpty ? probe.stdout : probe.stderr
            )
        }
        let isWindowsTarget = (probeOutcome == .windows)

        var uploadedRemotePath: String? = nil
        if let localPath = request.localArchivePath?.trimmingCharacters(in: .whitespacesAndNewlines), !localPath.isEmpty {
            guard FileManager.default.fileExists(atPath: localPath) else {
                return RemoteDeployResult(success: false, summary: "Local archive not found: \(localPath)", status: nil, rawOutput: "")
            }
            let remotePath = isWindowsTarget
                ? "tessel-agent-upload-\(UUID().uuidString).zip"
                : "/tmp/tessel-agent-upload-\(UUID().uuidString).tar.gz"
            onProgress?("Uploading local archive to \(userHost)...")
            let scpRes = await Self.runProcess(
                executable: "/usr/bin/scp",
                arguments: RemoteAgentDeployer.buildScpUploadArguments(
                    sshPort: sshPort,
                    localArchivePath: localPath,
                    remoteSpec: "\(userHost):\(remotePath)"
                ),
                stdin: nil,
                timeoutSeconds: Self.defaultCommandTimeoutSeconds
            )
            if scpRes.canceled {
                return RemoteDeployResult(success: false, summary: "SSH deployment canceled.", status: nil, rawOutput: "")
            }
            if scpRes.timedOut {
                return RemoteDeployResult(
                    success: false,
                    summary: "SCP upload to \(userHost) timed out after \(Int(Self.defaultCommandTimeoutSeconds))s.",
                    status: nil,
                    rawOutput: scpRes.stderr
                )
            }
            if scpRes.exitCode != 0 {
                let msg = scpRes.stderr.isEmpty ? scpRes.stdout : scpRes.stderr
                return RemoteDeployResult(success: false, summary: "SCP upload failed (exit \(scpRes.exitCode)): \(msg.trimmingCharacters(in: .whitespacesAndNewlines))", status: nil, rawOutput: msg)
            }
            uploadedRemotePath = remotePath
        }

        onProgress?("Installing/updating tessel-agent v\(request.targetVersion) on \(userHost) via SSH...")
        let sshRes: (exitCode: Int32, stdout: String, stderr: String, timedOut: Bool, canceled: Bool)
        if isWindowsTarget {
            let psScript = RemoteAgentDeployer.buildWindowsSshPowerShellScript(
                version: request.targetVersion,
                agentPort: request.agentPort,
                repo: request.releaseRepo,
                uploadedArchivePath: uploadedRemotePath
            )
            let encoded = (psScript.data(using: .utf16LittleEndian) ?? Data()).base64EncodedString()
            sshRes = await Self.runProcess(
                executable: "/usr/bin/ssh",
                arguments: RemoteAgentDeployer.buildSshCommandArguments(
                    sshPort: sshPort,
                    userHost: userHost,
                    disableStdin: true,
                    remoteArgs: ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded]
                ),
                stdin: nil,
                timeoutSeconds: Self.defaultCommandTimeoutSeconds
            )
        } else {
            let script = RemoteAgentDeployer.buildPosixSshInstallScript(
                version: request.targetVersion,
                agentPort: request.agentPort,
                repo: request.releaseRepo,
                uploadedArchivePath: uploadedRemotePath
            )
            .replacingOccurrences(of: "\r\n", with: "\n")
            .replacingOccurrences(of: "\r", with: "\n")
            sshRes = await Self.runProcess(
                executable: "/usr/bin/ssh",
                arguments: RemoteAgentDeployer.buildSshCommandArguments(
                    sshPort: sshPort,
                    userHost: userHost,
                    disableStdin: false,
                    remoteArgs: ["sh", "-s"]
                ),
                stdin: script,
                timeoutSeconds: Self.defaultCommandTimeoutSeconds
            )
        }

        if sshRes.canceled {
            return RemoteDeployResult(success: false, summary: "SSH deployment canceled.", status: nil, rawOutput: "")
        }

        let combined = sshRes.stderr.isEmpty ? sshRes.stdout : "\(sshRes.stdout)\n\(sshRes.stderr)".trimmingCharacters(in: .whitespacesAndNewlines)
        if sshRes.timedOut {
            return RemoteDeployResult(
                success: false,
                summary: "SSH install/update on \(userHost) timed out after \(Int(Self.defaultCommandTimeoutSeconds))s.",
                status: nil,
                rawOutput: combined
            )
        }
        if sshRes.exitCode != 0 {
            let reason = sshRes.stderr.isEmpty ? "SSH exited with code \(sshRes.exitCode)." : sshRes.stderr.trimmingCharacters(in: .whitespacesAndNewlines)
            return RemoteDeployResult(success: false, summary: "SSH install/update failed: \(reason)", status: nil, rawOutput: combined)
        }

        let userFallback = sshRes.stdout.contains("TESSEL_DEPLOY_MODE=user-fallback")
        let fallbackNote = userFallback
            ? " (User-mode install: no passwordless sudo/admin, so boot-time service was skipped.)"
            : ""

        let status = RemoteAgentDeployer.parseAgentStatusOutput(sshRes.stdout)
        let blockedFirewall = RemoteAgentDeployer.parseFirewallWarning(sshRes.stdout)
        let effectivePort = status?.port ?? ((1...65535).contains(request.agentPort) ? request.agentPort : TesselWireConstants.defaultPort)
        let firewallNote = blockedFirewall.map { " (Warning: host firewall '\($0)' appears to block TCP port \(effectivePort).)" } ?? ""

        if let status {
            return RemoteDeployResult(success: true, summary: "Deployed tessel-agent on \(status.hostname) (\(status.agentId)).\(fallbackNote)\(firewallNote)", status: status, rawOutput: combined)
        }
        return RemoteDeployResult(success: true, summary: "Deployment completed, but could not parse `tessel-agent status` output for auto-pairing.\(fallbackNote)\(firewallNote)", status: nil, rawOutput: combined)
    }

    private static func runProcess(
        executable: String,
        arguments: [String],
        stdin: String?,
        timeoutSeconds: TimeInterval
    ) async -> (exitCode: Int32, stdout: String, stderr: String, timedOut: Bool, canceled: Bool) {
        let state = ProcessRunState()
        return await withTaskCancellationHandler {
            await Task.detached(priority: .userInitiated) {
                if Task.isCancelled {
                    return (-3, "", "SSH deployment canceled.", false, true)
                }

                let proc = Process()
                proc.executableURL = URL(fileURLWithPath: executable)
                proc.arguments = arguments

                let outPipe = Pipe()
                let errPipe = Pipe()
                proc.standardOutput = outPipe
                proc.standardError = errPipe

                // Attach a pipe when streaming stdin, or /dev/null so non-interactive ssh/scp sees immediate EOF
                let inPipe = Pipe()
                if stdin != nil {
                    proc.standardInput = inPipe
                } else {
                    proc.standardInput = FileHandle.nullDevice
                }

                guard state.attach(proc) else {
                    return (-3, "", "SSH deployment canceled.", false, true)
                }

                do {
                    try proc.run()
                } catch {
                    state.markFinished()
                    return (-1, "", "Failed to start \(executable): \(error.localizedDescription)", false, false)
                }

                // Enforce bounded timeout so stalled SSH/SCP subprocesses are terminated cleanly
                let timer = DispatchSource.makeTimerSource(queue: DispatchQueue.global(qos: .userInitiated))
                timer.schedule(deadline: .now() + timeoutSeconds)
                timer.setEventHandler {
                    state.cancel(asTimeout: true)
                }
                timer.resume()

                // Drain stdout and stderr concurrently before waiting to prevent pipe-buffer deadlocks
                let outBox = DataBox()
                let errBox = DataBox()
                let group = DispatchGroup()
                let outHandleBox = FileHandleBox(outPipe.fileHandleForReading)
                let errHandleBox = FileHandleBox(errPipe.fileHandleForReading)

                group.enter()
                DispatchQueue.global(qos: .userInitiated).async {
                    outBox.set(outHandleBox.handle.readDataToEndOfFile())
                    group.leave()
                }
                group.enter()
                DispatchQueue.global(qos: .userInitiated).async {
                    errBox.set(errHandleBox.handle.readDataToEndOfFile())
                    group.leave()
                }

                if let payload = stdin, let data = payload.data(using: .utf8) {
                    inPipe.fileHandleForWriting.write(data)
                    try? inPipe.fileHandleForWriting.close()
                }

                proc.waitUntilExit()
                state.markFinished()
                timer.cancel()
                group.wait()

                let flags = state.statusFlags()
                let stdout = String(data: outBox.get(), encoding: .utf8) ?? ""
                let stderr = String(data: errBox.get(), encoding: .utf8) ?? ""
                if flags.canceled {
                    return (-3, stdout, stderr, false, true)
                }
                if flags.timedOut {
                    return (-2, stdout, stderr.isEmpty ? "Timed out after \(Int(timeoutSeconds))s waiting for \(executable)." : stderr, true, false)
                }
                return (proc.terminationStatus, stdout, stderr, false, false)
            }.value
        } onCancel: {
            state.cancel(asTimeout: false)
        }
    }
}
