import Foundation

/// Provides live system hardware, memory, storage, network, and optional NPU telemetry snapshots.
public protocol TelemetryProviding: AnyObject {
    func sample() async throws -> SystemTelemetrySnapshot
}

/// Provides on-demand live per-process telemetry for the Process Picker and Process Detail modals.
public protocol ProcessTelemetryProviding: AnyObject {
    func sampleProcesses() async throws -> [ProcessMetricsSnapshot]
    func sampleSingleProcess(pid: Int, lastKnown: ProcessMetricsSnapshot?) async throws -> ProcessMetricsSnapshot?
}

/// Persists and restores user dashboard preferences locally.
public protocol SettingsStoring: AnyObject {
    func load() -> AppSettings
    func save(_ settings: AppSettings)
}

/// Live lifecycle state of a remote Tessel agent connection.
public enum RemoteConnectionState: String, Equatable, Sendable {
    case disconnected
    case connecting
    case connected
    case reconnecting
    case authFailed
    case certificateMismatch
}

/// Agent discovered on the LAN via Bonjour/mDNS (`_tessel._tcp`).
public struct DiscoveredAgent: Equatable, Identifiable, Sendable {
    public var id: String { agentId.isEmpty ? "\(host):\(port)" : agentId }
    public let agentId: String
    public let displayName: String
    public let host: String
    public let port: Int
    public let osKind: String
    public let fingerprintPrefix: String

    public init(agentId: String, displayName: String, host: String, port: Int, osKind: String, fingerprintPrefix: String) {
        self.agentId = agentId
        self.displayName = displayName
        self.host = host
        self.port = port
        self.osKind = osKind
        self.fingerprintPrefix = fingerprintPrefix
    }
}

/// Result of probing a remote agent's TLS leaf certificate prior to TOFU pairing approval.
public struct TlsProbeResult: Equatable, Sendable {
    public let host: String
    public let port: Int
    public let certificateFingerprintSha256: String

    public init(host: String, port: Int, certificateFingerprintSha256: String) {
        self.host = host
        self.port = port
        self.certificateFingerprintSha256 = certificateFingerprintSha256
    }
}

/// Secure platform storage for remote agent pairing tokens (macOS Keychain or in-memory test double).
public protocol CredentialStoring: AnyObject {
    func getToken(deviceId: String) -> String?
    func saveToken(deviceId: String, token: String)
    func deleteToken(deviceId: String)
}

/// Discovers Tessel headless agents advertising `_tessel._tcp` and SSH-capable LAN hosts (`_ssh._tcp`).
public protocol DeviceDiscoveryProviding: AnyObject {
    var discoveredAgents: [DiscoveredAgent] { get }
    var discoveredLanHosts: [DiscoveredLanHost] { get }
    var onDiscoveredAgentsChanged: (([DiscoveredAgent]) -> Void)? { get set }
    func start()
    func stop()
}

public extension DeviceDiscoveryProviding {
    var discoveredLanHosts: [DiscoveredLanHost] { [] }
}

/// Streaming TLS 1.3 tessel-wire/1 client connection to a single remote agent.
public protocol RemoteAgentClientProtocol: AnyObject {
    var state: RemoteConnectionState { get }
    var manifest: ServerManifestMessage? { get }
    var latencyMs: Int? { get }
    var lastError: String? { get }

    var onStateChanged: ((RemoteConnectionState) -> Void)? { get set }
    var onManifestReceived: ((ServerManifestMessage) -> Void)? { get set }
    var onTelemetryReceived: ((SystemTelemetrySnapshot) -> Void)? { get set }
    var onProcessListReceived: (([ProcessMetricsSnapshot]) -> Void)? { get set }
    var onSingleProcessReceived: ((ProcessMetricsSnapshot?) -> Void)? { get set }
    var onLatencyUpdated: ((Int?) -> Void)? { get set }

    func probeCertificate(host: String, port: Int) async throws -> TlsProbeResult
    func connect(device: SavedRemoteDevice, token: String, intervalMs: Int) async throws -> ServerManifestMessage
    func setCadence(intervalMs: Int) async throws
    func subscribeProcesses(mode: ProcessSubscriptionMode, pid: Int?) async throws
    func unsubscribeProcesses() async throws
    func disconnect() async
}

/// Factory creating per-pane `RemoteAgentClientProtocol` instances for remote devices.
public protocol RemoteAgentClientFactory: AnyObject {
    func createClient() -> RemoteAgentClientProtocol
}
