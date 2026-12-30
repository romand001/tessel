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

/// Discovers Tessel headless agents advertising `_tessel._tcp` and SSH-capable hosts via `~/.ssh/config`,
/// broadened Bonjour/mDNS, and on-demand ARP/subnet probing.
public protocol DeviceDiscoveryProviding: AnyObject {
    var discoveredAgents: [DiscoveredAgent] { get }
    var discoveredLanHosts: [DiscoveredLanHost] { get }
    var isScanning: Bool { get }
    var scanStatusText: String? { get }
    var onDiscoveredAgentsChanged: (([DiscoveredAgent]) -> Void)? { get set }
    func start()
    func stop()
    func refreshDiscovery(fullSubnetScan: Bool) async
}

public extension DeviceDiscoveryProviding {
    var discoveredLanHosts: [DiscoveredLanHost] { [] }
    var isScanning: Bool { false }
    var scanStatusText: String? { nil }
    func refreshDiscovery(fullSubnetScan: Bool) async {}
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

/// Category of an OS-native notification emitted by Tessel.
public enum NotificationCategory: String, Equatable, Sendable {
    case thermal = "Thermal"
    case remoteDisconnect = "RemoteDisconnect"
    case appUpdate = "AppUpdate"
    case test = "Test"
}

/// Immutable payload for an OS-native notification.
public struct AppNotification: Equatable, Sendable {
    public let category: NotificationCategory
    public let title: String
    public let body: String
    public let targetKey: String

    public init(category: NotificationCategory, title: String, body: String, targetKey: String) {
        self.category = category
        self.title = title
        self.body = body
        self.targetKey = targetKey
    }
}

/// Delivers OS-native notifications (macOS UNUserNotificationCenter or test double).
public protocol NotificationProviding: AnyObject {
    func send(_ notification: AppNotification)
}

/// Registers or removes Tessel from macOS login startup (`~/Library/LaunchAgents`).
public protocol StartupRegistrationProviding: AnyObject {
    var isSupported: Bool { get }
    func isEnabled() -> Bool
    func setEnabled(_ enabled: Bool) -> Result<Void, Error>
}

/// Manages the macOS Menu Bar status item (`NSStatusItem`) when Minimize-to-Tray is enabled.
@MainActor
public protocol TrayIconProviding: AnyObject {
    var isVisible: Bool { get }
    var onShowWindow: (() -> Void)? { get set }
    var onCommandPalette: (() -> Void)? { get set }
    var onSettings: (() -> Void)? { get set }
    var onToggleAlwaysOnTop: (() -> Void)? { get set }
    var onRestart: (() -> Void)? { get set }
    var onQuit: (() -> Void)? { get set }
    func setVisible(_ visible: Bool)
    func updateAlwaysOnTopState(_ alwaysOnTop: Bool)
}

/// Metadata for a discovered GitHub Release update.
public struct ReleaseUpdateInfo: Equatable, Sendable {
    public let currentVersion: String
    public let latestVersion: String
    public let tagName: String
    public let isUpdateAvailable: Bool
    public let isPrerelease: Bool
    public let releaseNotes: String
    public let releasePageUrl: String
    public let assetName: String?
    public let assetDownloadUrl: String?
    public let checksumsDownloadUrl: String?

    public init(
        currentVersion: String,
        latestVersion: String,
        tagName: String,
        isUpdateAvailable: Bool,
        isPrerelease: Bool,
        releaseNotes: String,
        releasePageUrl: String,
        assetName: String?,
        assetDownloadUrl: String?,
        checksumsDownloadUrl: String?
    ) {
        self.currentVersion = currentVersion
        self.latestVersion = latestVersion
        self.tagName = tagName
        self.isUpdateAvailable = isUpdateAvailable
        self.isPrerelease = isPrerelease
        self.releaseNotes = releaseNotes
        self.releasePageUrl = releasePageUrl
        self.assetName = assetName
        self.assetDownloadUrl = assetDownloadUrl
        self.checksumsDownloadUrl = checksumsDownloadUrl
    }
}

/// Progress update while downloading and SHA-256 verifying a release DMG.
public struct UpdateDownloadProgress: Equatable, Sendable {
    public let stage: String
    public let fraction: Double
    public let bytesReceived: Int64
    public let totalBytes: Int64?

    public init(stage: String, fraction: Double, bytesReceived: Int64, totalBytes: Int64?) {
        self.stage = stage
        self.fraction = fraction
        self.bytesReceived = bytesReceived
        self.totalBytes = totalBytes
    }
}

/// Outcome of downloading, SHA-256 verifying, and launching a GitHub Release DMG.
public struct UpdateInstallResult: Equatable, Sendable {
    public let succeeded: Bool
    public let message: String
    public let downloadedFilePath: String?

    public init(succeeded: Bool, message: String, downloadedFilePath: String? = nil) {
        self.succeeded = succeeded
        self.message = message
        self.downloadedFilePath = downloadedFilePath
    }
}

/// Checks GitHub Releases for newer Tessel versions and downloads/verifies/launches the macOS DMG.
public protocol AppUpdateProviding: AnyObject {
    func checkForUpdates(currentVersion: String, includePrereleases: Bool) async throws -> ReleaseUpdateInfo
    func downloadVerifyAndLaunch(
        updateInfo: ReleaseUpdateInfo,
        onProgress: @Sendable @escaping (UpdateDownloadProgress) -> Void
    ) async -> UpdateInstallResult
}

/// Handles app restart, explicit quit, revealing Finder folders, opening URLs, and copying to pasteboard.
public protocol AppLifecycleProviding: AnyObject {
    func restartApplication()
    func quitApplication()
    func openFolderInFileManager(path: String)
    func openUrlInBrowser(_ url: String)
    func copyTextToClipboard(_ text: String)
}
