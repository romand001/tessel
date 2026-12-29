import Combine
import Foundation
import TesselCore
import TesselMacTelemetry

/// Push-only telemetry placeholder for remote panes driven by streaming `TelemetryTick` messages.
private final class PushOnlyTelemetryProvider: TelemetryProviding {
    func sample() async throws -> SystemTelemetrySnapshot {
        throw CancellationError()
    }
}

private final class NoOpProcessTelemetryProvider: ProcessTelemetryProviding {
    func sampleProcesses() async throws -> [ProcessMetricsSnapshot] { [] }
    func sampleSingleProcess(pid: Int, lastKnown: ProcessMetricsSnapshot?) async throws -> ProcessMetricsSnapshot? { lastKnown }
}

private final class NoOpSettingsStore: SettingsStoring {
    private let value: AppSettings
    init(_ value: AppSettings) { self.value = value }
    func load() -> AppSettings { value }
    func save(_ settings: AppSettings) {}
}

/// Adapts streaming `RemoteAgentClientProtocol` process ticks into `ProcessTelemetryProviding`.
private final class RemoteProcessProviderAdapter: ProcessTelemetryProviding, @unchecked Sendable {
    private weak var client: RemoteAgentClientProtocol?
    private let lock = NSLock()
    private var latestList: [ProcessMetricsSnapshot] = []
    private var latestSingle: ProcessMetricsSnapshot?
    private var pendingList: CheckedContinuation<[ProcessMetricsSnapshot], Never>?
    private var pendingSingle: CheckedContinuation<ProcessMetricsSnapshot?, Never>?

    init(client: RemoteAgentClientProtocol) {
        self.client = client
        client.onProcessListReceived = { [weak self] list in
            self?.handleProcessList(list)
        }
        client.onSingleProcessReceived = { [weak self] proc in
            self?.handleSingleProcess(proc)
        }
    }

    func clearCache() {
        lock.lock()
        latestList = []
        latestSingle = nil
        lock.unlock()
    }

    private func readCachedList() -> [ProcessMetricsSnapshot]? {
        lock.lock()
        defer { lock.unlock() }
        return latestList.isEmpty ? nil : latestList
    }

    private func readCachedSingle(pid: Int) -> ProcessMetricsSnapshot? {
        lock.lock()
        defer { lock.unlock() }
        if let s = latestSingle, s.pid == pid { return s }
        return nil
    }

    private func registerListWaiter(_ cont: CheckedContinuation<[ProcessMetricsSnapshot], Never>) -> Bool {
        lock.lock()
        if !latestList.isEmpty {
            let cached = latestList
            lock.unlock()
            cont.resume(returning: cached)
            return false
        }
        pendingList = cont
        lock.unlock()
        return true
    }

    private func registerSingleWaiter(pid: Int, _ cont: CheckedContinuation<ProcessMetricsSnapshot?, Never>) -> Bool {
        lock.lock()
        if let s = latestSingle, s.pid == pid {
            lock.unlock()
            cont.resume(returning: s)
            return false
        }
        pendingSingle = cont
        lock.unlock()
        return true
    }

    func sampleProcesses() async throws -> [ProcessMetricsSnapshot] {
        if let cached = readCachedList() {
            return cached
        }

        guard client?.state == .connected else { return [] }

        return await withCheckedContinuation { cont in
            guard registerListWaiter(cont) else { return }

            Task {
                try? await Task.sleep(nanoseconds: 2_500_000_000)
                self.timeoutListWaiter()
            }
        }
    }

    func sampleSingleProcess(pid: Int, lastKnown: ProcessMetricsSnapshot?) async throws -> ProcessMetricsSnapshot? {
        if let cached = readCachedSingle(pid: pid) {
            return cached
        }

        guard client?.state == .connected else { return lastKnown }

        return await withCheckedContinuation { cont in
            guard registerSingleWaiter(pid: pid, cont) else { return }

            Task {
                try? await Task.sleep(nanoseconds: 2_500_000_000)
                self.timeoutSingleWaiter(fallback: lastKnown)
            }
        }
    }

    private func handleProcessList(_ list: [ProcessMetricsSnapshot]) {
        lock.lock()
        latestList = list
        let waiter = pendingList
        pendingList = nil
        lock.unlock()
        waiter?.resume(returning: list)
    }

    private func handleSingleProcess(_ proc: ProcessMetricsSnapshot?) {
        lock.lock()
        latestSingle = proc
        let waiter = pendingSingle
        pendingSingle = nil
        lock.unlock()
        waiter?.resume(returning: proc)
    }

    private func timeoutListWaiter() {
        lock.lock()
        let waiter = pendingList
        pendingList = nil
        let cached = latestList
        lock.unlock()
        waiter?.resume(returning: cached)
    }

    private func timeoutSingleWaiter(fallback: ProcessMetricsSnapshot?) {
        lock.lock()
        let waiter = pendingSingle
        pendingSingle = nil
        let current = latestSingle ?? fallback
        lock.unlock()
        waiter?.resume(returning: current)
    }
}

public enum DeviceSelectorEntryKind: Equatable, Sendable {
    case local
    case savedRemote
    case discoveredLan
    case discoveredLanSsh
    case manualEndpoint
    case manualSshInstall
}

public struct DeviceSelectorItem: Identifiable, Equatable, Sendable {
    public var id: String { deviceId }
    public let kind: DeviceSelectorEntryKind
    public let deviceId: String
    public let displayName: String
    public let subtitle: String
    public let osTag: String
    public let statusBadge: String
    public let isOpen: Bool
    public let requiresPairing: Bool
    public let host: String
    public let port: Int
    public let savedDevice: SavedRemoteDevice?
    public let discoveredAgent: DiscoveredAgent?
    public let discoveredLanHost: DiscoveredLanHost?
    public let sshPort: Int
    public let hasUpdateAvailable: Bool
    public let agentVersion: String?
    public let isPendingForget: Bool

    public var isSavedRemote: Bool { kind == .savedRemote }
    public var isSshInstallEntry: Bool { kind == .discoveredLanSsh || kind == .manualSshInstall }
    public var forgetButtonText: String { isPendingForget ? "Sure?" : "✕" }

    public init(
        kind: DeviceSelectorEntryKind,
        deviceId: String,
        displayName: String,
        subtitle: String,
        osTag: String,
        statusBadge: String,
        isOpen: Bool,
        requiresPairing: Bool,
        host: String = "",
        port: Int = TesselWireConstants.defaultPort,
        savedDevice: SavedRemoteDevice? = nil,
        discoveredAgent: DiscoveredAgent? = nil,
        discoveredLanHost: DiscoveredLanHost? = nil,
        sshPort: Int = 22,
        hasUpdateAvailable: Bool = false,
        agentVersion: String? = nil,
        isPendingForget: Bool = false
    ) {
        self.kind = kind
        self.deviceId = deviceId
        self.displayName = displayName
        self.subtitle = subtitle
        self.osTag = osTag
        self.statusBadge = statusBadge
        self.isOpen = isOpen
        self.requiresPairing = requiresPairing
        self.host = host
        self.port = port
        self.savedDevice = savedDevice
        self.discoveredAgent = discoveredAgent
        self.discoveredLanHost = discoveredLanHost
        self.sshPort = sshPort
        self.hasUpdateAvailable = hasUpdateAvailable
        self.agentVersion = agentVersion
        self.isPendingForget = isPendingForget
    }
}

/// ViewModel for the `Cmd+N` searchable Device Selector, inline TLS TOFU pairing, and SSH install/update modal.
@MainActor
public final class DeviceSelectorViewModel: ObservableObject {
    @Published public var searchQuery: String = "" {
        didSet {
            if oldValue != searchQuery {
                pendingForgetDeviceId = nil
                rebuildList()
            }
        }
    }
    @Published public var selectedDeviceId: String? {
        didSet {
            if !isRebuilding,
               let pending = pendingForgetDeviceId,
               selectedDeviceId != pending {
                pendingForgetDeviceId = nil
                rebuildList()
            }
        }
    }
    @Published public private(set) var pendingForgetDeviceId: String?
    @Published public private(set) var filteredItems: [DeviceSelectorItem] = []

    @Published public private(set) var isPairingMode: Bool = false
    @Published public private(set) var isDeployMode: Bool = false
    @Published public var isProbingOrPairing: Bool = false
    @Published public var isDeploying: Bool = false
    @Published public var pendingInvertAxis: Bool = false
    @Published public private(set) var pairingHost: String = ""
    @Published public private(set) var pairingPort: Int = TesselWireConstants.defaultPort
    @Published public private(set) var pairingDisplayName: String = ""
    @Published public private(set) var pairingOsKind: String = ""
    @Published public private(set) var pairingFingerprintSha256: String = ""
    @Published public var pairingTokenInput: String = ""
    @Published public var pairingError: String = ""

    @Published public var deployHost: String = ""
    @Published public var deployUsername: String = NSUserName()
    @Published public var deploySshPortText: String = "22"
    @Published public var deployAgentPortText: String = "7483"
    @Published public var deployLocalArchivePath: String = ""
    @Published public var deployStatusMessage: String = ""
    @Published public var deployError: String = ""
    @Published public private(set) var deployIsUpdate: Bool = false
    @Published public private(set) var deployTargetVersion: String = RemoteAgentDeployer.defaultAppVersion
    @Published public private(set) var deployOsHint: String = "linux"
    public private(set) var deployTargetDeviceId: String?

    public var isListMode: Bool { !isPairingMode && !isDeployMode }
    public var pairingEndpointText: String { "\(pairingHost):\(pairingPort)" }
    public var deployTitleText: String {
        deployIsUpdate
            ? "UPDATE TESSEL AGENT (v\(deployTargetVersion)) VIA SSH"
            : "INSTALL TESSEL AGENT (v\(deployTargetVersion)) VIA SSH"
    }
    public var deployConfirmButtonText: String {
        deployIsUpdate ? "Update via SSH (Enter)" : "Install & Auto-Pair via SSH (Enter)"
    }
    public var deployCopyableOneLiner: String {
        let port = Int(deployAgentPortText).flatMap { (1...65535).contains($0) ? $0 : nil } ?? TesselWireConstants.defaultPort
        return RemoteAgentDeployer.buildCopyableOneLiner(osKind: deployOsHint, version: deployTargetVersion, agentPort: port)
    }
    public var selectedItem: DeviceSelectorItem? {
        filteredItems.first(where: { $0.deviceId == selectedDeviceId }) ?? filteredItems.first
    }

    private var savedDevices: [SavedRemoteDevice] = []
    private var discoveredAgents: [DiscoveredAgent] = []
    private var discoveredLanHosts: [DiscoveredLanHost] = []
    private var openDeviceIds: Set<String> = []
    private var connectedDeviceIds: Set<String> = []
    private var agentVersionsByDeviceId: [String: String?] = [:]
    private var appVersion: String = RemoteAgentDeployer.defaultAppVersion
    private var isRebuilding: Bool = false

    public init() {}

    public func updateInventory(
        savedDevices: [SavedRemoteDevice],
        discoveredAgents: [DiscoveredAgent],
        openDeviceIds: [String],
        connectedDeviceIds: [String],
        discoveredLanHosts: [DiscoveredLanHost] = [],
        agentVersionsByDeviceId: [String: String?] = [:],
        appVersion: String = RemoteAgentDeployer.defaultAppVersion
    ) {
        self.savedDevices = savedDevices
        self.discoveredAgents = discoveredAgents
        self.discoveredLanHosts = discoveredLanHosts
        self.openDeviceIds = Set(openDeviceIds)
        self.connectedDeviceIds = Set(connectedDeviceIds)
        self.agentVersionsByDeviceId = agentVersionsByDeviceId
        self.appVersion = appVersion.isEmpty ? RemoteAgentDeployer.defaultAppVersion : appVersion
        if let pending = pendingForgetDeviceId, !savedDevices.contains(where: { $0.deviceId == pending }) {
            pendingForgetDeviceId = nil
        }
        rebuildList()
    }

    /// Two-step inline Forget confirmation: first call arms the row ("Sure?") and returns false;
    /// second consecutive call for the same deviceId disarms and returns true to execute deletion.
    public func requestOrConfirmForget(_ deviceId: String) -> Bool {
        guard !deviceId.isEmpty else { return false }
        if pendingForgetDeviceId == deviceId {
            pendingForgetDeviceId = nil
            rebuildList()
            return true
        }
        pendingForgetDeviceId = deviceId
        rebuildList()
        return false
    }

    public func clearPendingForget() {
        if pendingForgetDeviceId != nil {
            pendingForgetDeviceId = nil
            rebuildList()
        }
    }

    public func resetForOpen() {
        isPairingMode = false
        isDeployMode = false
        isProbingOrPairing = false
        isDeploying = false
        pendingInvertAxis = false
        pairingError = ""
        pairingTokenInput = ""
        pairingFingerprintSha256 = ""
        deployError = ""
        deployStatusMessage = ""
        pendingForgetDeviceId = nil
        searchQuery = ""
        rebuildList()
    }

    public func beginPairingStep(host: String, port: Int, displayName: String, osKind: String, fingerprintSha256: String, invertAxis: Bool) {
        pendingForgetDeviceId = nil
        isDeployMode = false
        pairingHost = host
        pairingPort = port
        pairingDisplayName = displayName.isEmpty ? host : displayName
        pairingOsKind = osKind
        pairingFingerprintSha256 = fingerprintSha256
        pairingTokenInput = ""
        pairingError = ""
        pendingInvertAxis = invertAxis
        isProbingOrPairing = false
        isPairingMode = true
    }

    public func cancelPairingStep() {
        isPairingMode = false
        isProbingOrPairing = false
        pairingError = ""
        pairingTokenInput = ""
    }

    public func beginDeployStep(
        host: String,
        sshPort: Int = 22,
        agentPort: Int = TesselWireConstants.defaultPort,
        isUpdate: Bool = false,
        targetDeviceId: String? = nil,
        osHint: String = "linux",
        targetVersion: String? = nil,
        sshUsername: String? = nil
    ) {
        pendingForgetDeviceId = nil
        isPairingMode = false
        deployHost = host
        if let user = sshUsername?.trimmingCharacters(in: .whitespacesAndNewlines), !user.isEmpty {
            deployUsername = user
        } else if deployUsername.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            deployUsername = NSUserName()
        }
        deploySshPortText = "\((1...65535).contains(sshPort) ? sshPort : 22)"
        deployAgentPortText = "\((1...65535).contains(agentPort) ? agentPort : TesselWireConstants.defaultPort)"
        deployLocalArchivePath = ""
        deployStatusMessage = ""
        deployError = ""
        deployTargetDeviceId = targetDeviceId
        deployOsHint = osHint.isEmpty ? "linux" : osHint
        deployTargetVersion = (targetVersion?.isEmpty == false) ? targetVersion! : appVersion
        deployIsUpdate = isUpdate
        isDeploying = false
        isDeployMode = true
    }

    public func cancelDeployStep() {
        isDeployMode = false
        isDeploying = false
        deployError = ""
        deployStatusMessage = ""
    }

    public func selectNext() {
        guard !filteredItems.isEmpty else { return }
        if let cur = selectedDeviceId, let idx = filteredItems.firstIndex(where: { $0.deviceId == cur }) {
            selectedDeviceId = filteredItems[min(idx + 1, filteredItems.count - 1)].deviceId
        } else {
            selectedDeviceId = filteredItems[0].deviceId
        }
    }

    public func selectPrevious() {
        guard !filteredItems.isEmpty else { return }
        if let cur = selectedDeviceId, let idx = filteredItems.firstIndex(where: { $0.deviceId == cur }) {
            selectedDeviceId = filteredItems[max(idx - 1, 0)].deviceId
        } else {
            selectedDeviceId = filteredItems[0].deviceId
        }
    }

    private func rebuildList() {
        let q = searchQuery.trimmingCharacters(in: .whitespacesAndNewlines)
        var items: [DeviceSelectorItem] = []

        let localOpen = openDeviceIds.contains(PaneWorkspaceEngine.localDeviceId)
        let localItem = DeviceSelectorItem(
            kind: .local,
            deviceId: PaneWorkspaceEngine.localDeviceId,
            displayName: "This Device (Local)",
            subtitle: Host.current().localizedName ?? ProcessInfo.processInfo.hostName,
            osTag: "LOCAL",
            statusBadge: localOpen ? "OPEN" : "LOCAL",
            isOpen: localOpen,
            requiresPairing: false
        )
        if matches(localItem, query: q) { items.append(localItem) }

        var discById: [String: DiscoveredAgent] = [:]
        var discByEndpoint: [String: DiscoveredAgent] = [:]
        for d in discoveredAgents {
            discById[d.agentId] = d
            discByEndpoint["\(d.host.lowercased()):\(d.port)"] = d
        }
        var matchedDiscIds = Set<String>()

        var knownHosts = Set<String>()
        for saved in savedDevices {
            knownHosts.insert(saved.host.lowercased())
            knownHosts.insert(saved.displayName.lowercased())
            let rawId = saved.deviceId.hasPrefix("remote:") ? String(saved.deviceId.dropFirst(7)) : saved.deviceId
            let match = discById[rawId] ?? discByEndpoint["\(saved.host.lowercased()):\(saved.port)"]
            if let match { matchedDiscIds.insert(match.agentId) }

            let isOpen = openDeviceIds.contains(saved.deviceId)
            let isConnected = connectedDeviceIds.contains(saved.deviceId)
            let agentVer = agentVersionsByDeviceId[saved.deviceId] ?? nil
            let updateAvail = AgentVersionComparer.isUpdateAvailable(agentVersion: agentVer, appVersion: appVersion)
            let badge = updateAvail
                ? "UPDATE"
                : (isOpen ? (isConnected ? "OPEN" : "RECONNECTING") : (match != nil ? "ONLINE" : "SAVED"))
            let sub = (agentVer?.isEmpty == false) ? "\(saved.host):\(saved.port)  •  v\(agentVer!)" : "\(saved.host):\(saved.port)"

            let entry = DeviceSelectorItem(
                kind: .savedRemote,
                deviceId: saved.deviceId,
                displayName: saved.displayName,
                subtitle: sub,
                osTag: (saved.osKind ?? "REMOTE").uppercased(),
                statusBadge: badge,
                isOpen: isOpen,
                requiresPairing: false,
                host: saved.host,
                port: saved.port,
                savedDevice: saved,
                hasUpdateAvailable: updateAvail,
                agentVersion: agentVer,
                isPendingForget: pendingForgetDeviceId == saved.deviceId
            )
            if matches(entry, query: q) { items.append(entry) }
        }

        for agent in discoveredAgents {
            knownHosts.insert(agent.host.lowercased())
            knownHosts.insert(agent.displayName.lowercased())
            if matchedDiscIds.contains(agent.agentId) { continue }
            let entry = DeviceSelectorItem(
                kind: .discoveredLan,
                deviceId: "remote:\(agent.agentId)",
                displayName: agent.displayName,
                subtitle: "\(agent.host):\(agent.port)  •  Bonjour",
                osTag: agent.osKind.uppercased(),
                statusBadge: "NEW",
                isOpen: false,
                requiresPairing: true,
                host: agent.host,
                port: agent.port,
                discoveredAgent: agent
            )
            if matches(entry, query: q) { items.append(entry) }
        }

        for lanHost in discoveredLanHosts {
            if knownHosts.contains(lanHost.host.lowercased()) || knownHosts.contains(lanHost.hostname.lowercased()) {
                continue
            }
            let entry = DeviceSelectorItem(
                kind: .discoveredLanSsh,
                deviceId: "ssh:\(lanHost.host):\(lanHost.sshPort)",
                displayName: lanHost.hostname,
                subtitle: "\(lanHost.host):\(lanHost.sshPort)  •  Install Tessel Agent via SSH",
                osTag: lanHost.osHint.uppercased(),
                statusBadge: "INSTALL",
                isOpen: false,
                requiresPairing: false,
                host: lanHost.host,
                port: TesselWireConstants.defaultPort,
                discoveredLanHost: lanHost,
                sshPort: lanHost.sshPort
            )
            if matches(entry, query: q) { items.append(entry) }
        }

        if let ep = RemoteEndpointHelpers.parseEndpoint(q) {
            let exactSaved = savedDevices.contains { $0.host.caseInsensitiveCompare(ep.host) == .orderedSame && $0.port == ep.port }
            if !exactSaved {
                items.append(DeviceSelectorItem(
                    kind: .manualEndpoint,
                    deviceId: "manual:\(ep.host):\(ep.port)",
                    displayName: "Connect to \(ep.host):\(ep.port)...",
                    subtitle: "Pair existing remote Tessel agent via TLS TOFU + token",
                    osTag: "MANUAL",
                    statusBadge: "PAIR",
                    isOpen: false,
                    requiresPairing: true,
                    host: ep.host,
                    port: ep.port
                ))
                items.append(DeviceSelectorItem(
                    kind: .manualSshInstall,
                    deviceId: "ssh-manual:\(ep.host)",
                    displayName: "Install Tessel Agent on \(ep.host) via SSH...",
                    subtitle: "Deploy verified tessel-agent release over SSH & auto-pair",
                    osTag: "SSH",
                    statusBadge: "INSTALL",
                    isOpen: false,
                    requiresPairing: false,
                    host: ep.host,
                    port: ep.port,
                    sshPort: 22
                ))
            }
        }

        isRebuilding = true
        defer { isRebuilding = false }
        filteredItems = items
        if let cur = selectedDeviceId, items.contains(where: { $0.deviceId == cur }) {
            return
        }
        selectedDeviceId = items.first?.deviceId
    }

    private func matches(_ item: DeviceSelectorItem, query: String) -> Bool {
        if query.isEmpty { return true }
        return item.displayName.localizedCaseInsensitiveContains(query)
            || item.subtitle.localizedCaseInsensitiveContains(query)
            || item.osTag.localizedCaseInsensitiveContains(query)
            || item.deviceId.localizedCaseInsensitiveContains(query)
    }
}

/// Per-pane ViewModel wrapping a device's `DashboardViewModel` alongside remote connection state & reconnect loop.
@MainActor
public final class DevicePaneViewModel: ObservableObject, Identifiable {
    public nonisolated var id: String { deviceId }
    public let deviceId: String
    public let isRemote: Bool
    public let dashboard: DashboardViewModel
    public let remoteClient: RemoteAgentClientProtocol?
    public let processProvider: ProcessTelemetryProviding

    private let remoteDevice: SavedRemoteDevice?
    private let credentialStore: CredentialStoring?
    private let intervalProvider: (() -> Int)?
    private let remoteProcessAdapter: RemoteProcessProviderAdapter?
    private var reconnectTask: Task<Void, Never>?

    private let appVersion: String

    @Published public private(set) var displayName: String
    @Published public private(set) var osTag: String
    @Published public private(set) var agentVersion: String?
    @Published public private(set) var connectionState: RemoteConnectionState
    @Published public private(set) var latencyMs: Int?
    @Published public private(set) var statusBadgeText: String
    @Published public var isFocused: Bool = false
    @Published public var isMaximized: Bool = false

    public var isConnected: Bool { !isRemote || connectionState == .connected }
    public var isDimmed: Bool { isRemote && connectionState != .connected }
    public var isUpdateAvailable: Bool { isRemote && AgentVersionComparer.isUpdateAvailable(agentVersion: agentVersion, appVersion: appVersion) }
    public var needsRepair: Bool { isRemote && (connectionState == .authFailed || connectionState == .certificateMismatch) }

    public init(
        localDeviceId: String = PaneWorkspaceEngine.localDeviceId,
        displayName: String,
        dashboard: DashboardViewModel,
        processProvider: ProcessTelemetryProviding
    ) {
        self.deviceId = localDeviceId
        self.isRemote = false
        self.appVersion = RemoteAgentDeployer.defaultAppVersion
        self.displayName = displayName
        self.osTag = "MACOS"
        self.dashboard = dashboard
        self.remoteClient = nil
        self.remoteDevice = nil
        self.credentialStore = nil
        self.intervalProvider = nil
        self.remoteProcessAdapter = nil
        self.processProvider = processProvider
        self.connectionState = .connected
        self.statusBadgeText = "LOCAL"
    }

    public init(
        device: SavedRemoteDevice,
        dashboard: DashboardViewModel,
        remoteClient: RemoteAgentClientProtocol,
        credentialStore: CredentialStoring,
        intervalProvider: @escaping () -> Int,
        appVersion: String = RemoteAgentDeployer.defaultAppVersion
    ) {
        self.deviceId = device.deviceId
        self.isRemote = true
        self.appVersion = appVersion.isEmpty ? RemoteAgentDeployer.defaultAppVersion : appVersion
        self.remoteDevice = device
        self.displayName = device.displayName
        self.osTag = (device.osKind ?? "REMOTE").uppercased()
        self.dashboard = dashboard
        self.remoteClient = remoteClient
        self.credentialStore = credentialStore
        self.intervalProvider = intervalProvider

        let adapter = RemoteProcessProviderAdapter(client: remoteClient)
        self.remoteProcessAdapter = adapter
        self.processProvider = adapter
        self.connectionState = .connecting
        self.statusBadgeText = "CONNECTING"

        remoteClient.onStateChanged = { [weak self] next in
            Task { @MainActor [weak self] in
                self?.connectionState = next
                self?.updateStatusBadgeText()
            }
        }
        remoteClient.onManifestReceived = { [weak self] manifest in
            Task { @MainActor [weak self] in
                if !manifest.hostname.isEmpty { self?.displayName = manifest.hostname }
                if !manifest.osKind.isEmpty { self?.osTag = manifest.osKind.uppercased() }
                if !manifest.agentVersion.isEmpty { self?.agentVersion = manifest.agentVersion }
            }
        }
        remoteClient.onTelemetryReceived = { [weak self] snapshot in
            Task { @MainActor [weak self] in
                self?.dashboard.applyTelemetrySnapshot(snapshot)
            }
        }
        remoteClient.onLatencyUpdated = { [weak self] rtt in
            Task { @MainActor [weak self] in
                self?.latencyMs = rtt
                self?.updateStatusBadgeText()
            }
        }
    }

    public func startRemoteSession() {
        guard isRemote, reconnectTask == nil, let device = remoteDevice, let client = remoteClient,
              let creds = credentialStore, let intervalProvider else { return }

        reconnectTask = Task { [weak self] in
            var attempt = 0
            while !Task.isCancelled {
                if client.state == .connected {
                    try? await Task.sleep(nanoseconds: 500_000_000)
                    attempt = 0
                    continue
                }

                guard let token = creds.getToken(deviceId: device.deviceId), !token.isEmpty else {
                    await MainActor.run {
                        self?.connectionState = .authFailed
                        self?.updateStatusBadgeText()
                    }
                    return
                }

                do {
                    if attempt > 0 {
                        await MainActor.run {
                            self?.connectionState = .reconnecting
                            self?.updateStatusBadgeText()
                        }
                    }
                    _ = try await client.connect(device: device, token: token, intervalMs: intervalProvider())
                    attempt = 0
                } catch let err as MacRemoteError {
                    switch err {
                    case .certificatePinMismatch:
                        await MainActor.run {
                            self?.connectionState = .certificateMismatch
                            self?.updateStatusBadgeText()
                        }
                        return
                    case .authenticationFailed:
                        await MainActor.run {
                            self?.connectionState = .authFailed
                            self?.updateStatusBadgeText()
                        }
                        return
                    default:
                        await MainActor.run {
                            self?.connectionState = .reconnecting
                            self?.updateStatusBadgeText()
                        }
                        let backoffMs = RemoteEndpointHelpers.computeReconnectBackoffMs(attempt: attempt)
                        attempt += 1
                        try? await Task.sleep(nanoseconds: UInt64(backoffMs) * 1_000_000)
                    }
                } catch {
                    if Task.isCancelled { break }
                    await MainActor.run {
                        self?.connectionState = .reconnecting
                        self?.updateStatusBadgeText()
                    }
                    let backoffMs = RemoteEndpointHelpers.computeReconnectBackoffMs(attempt: attempt)
                    attempt += 1
                    try? await Task.sleep(nanoseconds: UInt64(backoffMs) * 1_000_000)
                }
            }
        }
    }

    public func notifyProcessSubscribe(mode: ProcessSubscriptionMode, pid: Int?) async {
        guard isRemote, let client = remoteClient else { return }
        remoteProcessAdapter?.clearCache()
        if client.state == .connected {
            try? await client.subscribeProcesses(mode: mode, pid: pid)
        }
    }

    public func notifyProcessUnsubscribe() async {
        guard isRemote, let client = remoteClient else { return }
        remoteProcessAdapter?.clearCache()
        if client.state == .connected {
            try? await client.unsubscribeProcesses()
        }
    }

    public func notifyCadenceChanged(_ ms: Int) async {
        dashboard.syncCadenceFromWorkspace(ms)
        if isRemote, let client = remoteClient, client.state == .connected {
            try? await client.setCadence(intervalMs: ms)
        }
    }

    public func stop() {
        reconnectTask?.cancel()
        reconnectTask = nil
        if let client = remoteClient {
            Task { await client.disconnect() }
        }
    }

    private func updateStatusBadgeText() {
        guard isRemote else {
            statusBadgeText = "LOCAL"
            return
        }
        switch connectionState {
        case .connected:
            statusBadgeText = latencyMs.map { "\($0) ms" } ?? "ONLINE"
        case .connecting:
            statusBadgeText = "CONNECTING"
        case .reconnecting:
            statusBadgeText = "RECONNECTING"
        case .authFailed:
            statusBadgeText = "AUTH FAILED"
        case .certificateMismatch:
            statusBadgeText = "CERT MISMATCH"
        case .disconnected:
            statusBadgeText = "OFFLINE"
        }
    }
}

/// Root multi-pane workspace ViewModel for macOS matching Windows `WorkspaceViewModel` behavior identically.
@MainActor
public final class WorkspaceViewModel: ObservableObject {
    public let localDashboard: DashboardViewModel
    public let deviceSelector: DeviceSelectorViewModel
    public var processPicker: ProcessPickerViewModel { localDashboard.processPicker }
    public var processDetail: ProcessDetailViewModel { localDashboard.processDetail }

    private let settingsStore: SettingsStoring
    private let credentialStore: CredentialStoring
    private let discoveryService: DeviceDiscoveryProviding
    private let clientFactory: RemoteAgentClientFactory
    private let deployerService: RemoteAgentDeployerServing
    private let appVersion: String
    private var panesByDeviceId: [String: DevicePaneViewModel] = [:]
    private var activeProcessPane: DevicePaneViewModel?
    private var cancellables: Set<AnyCancellable> = []

    private var windowWidth: Double = 1240.0
    private var workspaceSurfaceWidth: Double = 1240.0
    private var workspaceSurfaceHeight: Double = 720.0

    @Published public private(set) var workspaceState: WorkspaceState
    @Published public private(set) var isWindowMiniStrip: Bool = false
    @Published public private(set) var isDeviceSelectorOpen: Bool = false
    @Published public private(set) var isPickerOpen: Bool = false
    @Published public private(set) var isDetailOpen: Bool = false

    public var showPaneHeaders: Bool { workspaceState.showPaneHeaders }
    public var isSingleLocalPane: Bool { !showPaneHeaders }
    public var isAnyModalOpen: Bool { isDeviceSelectorOpen || isPickerOpen || isDetailOpen }
    public var alwaysOnTop: Bool { localDashboard.alwaysOnTop }
    public var samplingIntervalMs: Int { localDashboard.samplingIntervalMs }
    public var isFastCadence: Bool { localDashboard.isFastCadence }
    public var isDefaultCadence: Bool { localDashboard.isDefaultCadence }
    public var isSlowCadence: Bool { localDashboard.isSlowCadence }

    public var focusedPane: DevicePaneViewModel {
        let leaf = PaneWorkspaceEngine.collectLeaves(workspaceState.root)
            .first(where: { $0.paneId == workspaceState.focusedPaneId })
        if let devId = leaf?.deviceId, let pane = panesByDeviceId[devId] {
            return pane
        }
        return panesByDeviceId[PaneWorkspaceEngine.localDeviceId]!
    }

    public init(
        localDashboard: DashboardViewModel,
        settingsStore: SettingsStoring,
        credentialStore: CredentialStoring,
        discoveryService: DeviceDiscoveryProviding,
        clientFactory: RemoteAgentClientFactory,
        startDiscovery: Bool = true,
        restoreSavedLayout: Bool = true,
        deployerService: RemoteAgentDeployerServing = MacSshRemoteAgentDeployerService(),
        appVersion: String = RemoteAgentDeployer.defaultAppVersion
    ) {
        self.localDashboard = localDashboard
        self.settingsStore = settingsStore
        self.credentialStore = credentialStore
        self.discoveryService = discoveryService
        self.clientFactory = clientFactory
        self.deployerService = deployerService
        self.appVersion = appVersion.isEmpty ? RemoteAgentDeployer.defaultAppVersion : appVersion
        self.deviceSelector = DeviceSelectorViewModel()

        localDashboard.settings.savedRemoteDevices = AppSettings.normalizeSavedRemoteDevices(localDashboard.settings.savedRemoteDevices)

        let localPane = DevicePaneViewModel(
            displayName: Host.current().localizedName ?? ProcessInfo.processInfo.hostName,
            dashboard: localDashboard,
            processProvider: localDashboard.localProcessProvider
        )
        self.panesByDeviceId[PaneWorkspaceEngine.localDeviceId] = localPane

        let initialLayout: WorkspaceState
        if restoreSavedLayout, let saved = localDashboard.settings.workspaceLayout {
            initialLayout = PaneWorkspaceEngine.normalize(saved)
        } else {
            initialLayout = .createDefaultLocal()
        }
        self.workspaceState = initialLayout

        pruneUnknownSavedPanes()
        ensureRemotePanesMaterialized()
        syncPaneFocusFlags()

        localDashboard.objectWillChange.sink { [weak self] _ in
            self?.objectWillChange.send()
        }.store(in: &cancellables)

        discoveryService.onDiscoveredAgentsChanged = { [weak self] _ in
            Task { @MainActor [weak self] in
                self?.refreshDeviceSelectorInventory()
            }
        }

        updateWindowViewportSize(
            width: localDashboard.settings.windowWidth,
            height: max(1.0, localDashboard.settings.windowHeight - ObsidianDesignTokens.titlebarHeight)
        )
        refreshDeviceSelectorInventory()

        if startDiscovery {
            discoveryService.start()
        }
    }

    public func pane(forDeviceId deviceId: String) -> DevicePaneViewModel? {
        panesByDeviceId[deviceId]
    }

    public func computeCurrentLayout() -> WorkspaceLayoutPlan {
        PaneWorkspaceEngine.computeLayout(state: workspaceState, width: workspaceSurfaceWidth, height: workspaceSurfaceHeight)
    }

    public func updateWindowViewportSize(width: Double, height: Double) {
        windowWidth = (width.isFinite && width > 0) ? width : 1240.0
        workspaceSurfaceWidth = windowWidth
        workspaceSurfaceHeight = (height.isFinite && height > 0) ? height : 720.0
        isWindowMiniStrip = LayoutModeResolver.resolve(width: windowWidth) == .miniStrip

        if isSingleLocalPane {
            localDashboard.updateViewportSize(width: workspaceSurfaceWidth, height: workspaceSurfaceHeight)
        } else {
            updateAllPaneViewports()
        }
    }

    public func setSamplingInterval(_ ms: Int) {
        localDashboard.setSamplingInterval(ms)
        let normalized = localDashboard.samplingIntervalMs
        for pane in panesByDeviceId.values where pane.isRemote {
            Task { await pane.notifyCadenceChanged(normalized) }
        }
    }

    public func toggleAlwaysOnTop() {
        localDashboard.toggleAlwaysOnTop()
    }

    public func saveWindowBounds(left: Double, top: Double, width: Double, height: Double) {
        localDashboard.settings.workspaceLayout = workspaceState.deepClone()
        localDashboard.saveWindowBounds(left: left, top: top, width: width, height: height)
    }

    public func stopAll() {
        discoveryService.stop()
        localDashboard.stopPolling()
        for pane in panesByDeviceId.values where pane.isRemote {
            pane.stop()
        }
    }

    // ---- Modal Flows (Cmd+N, Cmd+P, Enter, Esc, Cmd+W) ----

    public func openDeviceSelector() {
        closeProcessModalsOnly()
        refreshDeviceSelectorInventory()
        deviceSelector.resetForOpen()
        isDeviceSelectorOpen = true
    }

    public func openProcessPicker() async {
        isDeviceSelectorOpen = false
        let target = focusedPane
        if let prev = activeProcessPane, prev !== target, prev.isRemote {
            await prev.notifyProcessUnsubscribe()
        }

        activeProcessPane = target
        let badgeName: String? = (showPaneHeaders || target.isRemote) ? target.displayName : nil
        processPicker.setProcessSource(target.processProvider, targetDeviceName: badgeName)
        processDetail.setProcessSource(target.processProvider, targetDeviceName: badgeName)

        isDetailOpen = false
        isPickerOpen = true

        if target.isRemote {
            await target.notifyProcessSubscribe(mode: .all, pid: nil)
        }
        await localDashboard.openProcessPicker()
    }

    public func openProcessDetail(pid: Int) async {
        let target = activeProcessPane ?? focusedPane
        isPickerOpen = false
        isDetailOpen = true

        if target.isRemote {
            await target.notifyProcessSubscribe(mode: .single, pid: pid)
        }
        await localDashboard.openProcessDetail(pid: pid)
    }

    public func closeActiveModal() {
        if isDeviceSelectorOpen {
            if deviceSelector.isPairingMode {
                deviceSelector.cancelPairingStep()
                return
            }
            if deviceSelector.isDeployMode {
                deviceSelector.cancelDeployStep()
                return
            }
            isDeviceSelectorOpen = false
            return
        }
        closeProcessModalsOnly()
    }

    // ---- Pane Operations ----

    public func focusPane(_ paneId: String) {
        workspaceState = PaneWorkspaceEngine.focusPane(state: workspaceState, paneId: paneId)
        syncPaneFocusFlags()
        persistWorkspaceLayout()
    }

    public func focusDirection(_ direction: PaneDirection) {
        workspaceState = PaneWorkspaceEngine.focusDirection(
            state: workspaceState,
            direction: direction,
            viewportWidth: workspaceSurfaceWidth,
            viewportHeight: workspaceSurfaceHeight
        )
        syncPaneFocusFlags()
        updateAllPaneViewports()
        persistWorkspaceLayout()
    }

    public func moveFocusedPane(_ direction: PaneDirection) {
        workspaceState = PaneWorkspaceEngine.moveStructural(
            state: workspaceState,
            direction: direction,
            viewportWidth: workspaceSurfaceWidth,
            viewportHeight: workspaceSurfaceHeight
        )
        syncPaneFocusFlags()
        updateAllPaneViewports()
        persistWorkspaceLayout()
    }

    public func resizeFocusedPane(deltaRatio: Double) {
        workspaceState = PaneWorkspaceEngine.resizeFocused(state: workspaceState, deltaRatio: deltaRatio)
        syncPaneFocusFlags()
        updateAllPaneViewports()
        persistWorkspaceLayout()
    }

    public func setSplitRatio(splitId: String, newRatio: Double) {
        workspaceState = PaneWorkspaceEngine.setSplitRatio(state: workspaceState, splitId: splitId, newRatio: newRatio)
        updateAllPaneViewports()
        persistWorkspaceLayout()
    }

    public func toggleMaximizeFocusedPane() {
        workspaceState = PaneWorkspaceEngine.toggleMaximize(state: workspaceState)
        syncPaneFocusFlags()
        updateAllPaneViewports()
        persistWorkspaceLayout()
    }

    public func closeFocusedPane() {
        closePane(workspaceState.focusedPaneId)
    }

    public func closePane(_ paneId: String) {
        let prevIds = Set(PaneWorkspaceEngine.collectLeaves(workspaceState.root).compactMap(\.deviceId))
        let next = PaneWorkspaceEngine.closePane(state: workspaceState, paneId: paneId)
        workspaceState = next

        let curIds = Set(PaneWorkspaceEngine.collectLeaves(next.root).compactMap(\.deviceId))
        for removed in prevIds.subtracting(curIds) where removed != PaneWorkspaceEngine.localDeviceId {
            if let pane = panesByDeviceId.removeValue(forKey: removed) {
                pane.stop()
            }
        }

        syncPaneFocusFlags()
        updateAllPaneViewports()
        refreshDeviceSelectorInventory()
        persistWorkspaceLayout()
    }

    public func activateDeviceSelectorItem(_ item: DeviceSelectorItem, invertAxis: Bool = false) async {
        if item.kind == .local {
            openOrFocusDevice(PaneWorkspaceEngine.localDeviceId, invertAxis: invertAxis)
            isDeviceSelectorOpen = false
            return
        }

        if item.isSshInstallEntry {
            deviceSelector.beginDeployStep(
                host: item.host,
                sshPort: item.sshPort,
                agentPort: item.port,
                isUpdate: false,
                targetDeviceId: nil,
                osHint: item.osTag.caseInsensitiveCompare("WINDOWS") == .orderedSame ? "windows" : "linux",
                targetVersion: appVersion
            )
            return
        }

        if item.kind == .savedRemote, let saved = item.savedDevice,
           let token = credentialStore.getToken(deviceId: saved.deviceId), !token.isEmpty {
            openOrFocusRemoteDevice(saved, invertAxis: invertAxis)
            isDeviceSelectorOpen = false
            return
        }

        await probeAndBeginPairing(
            host: item.host,
            port: item.port,
            displayName: item.discoveredAgent?.displayName ?? item.savedDevice?.displayName ?? item.host,
            osKind: item.discoveredAgent?.osKind ?? item.savedDevice?.osKind ?? "remote",
            invertAxis: invertAxis
        )
    }

    public func forgetSavedRemoteDevice(_ deviceId: String) {
        guard !deviceId.isEmpty, deviceId != PaneWorkspaceEngine.localDeviceId else { return }
        if let openLeaf = PaneWorkspaceEngine.collectLeaves(workspaceState.root).first(where: { $0.deviceId == deviceId }),
           let paneId = openLeaf.paneId {
            closePane(paneId)
        } else if let pane = panesByDeviceId.removeValue(forKey: deviceId) {
            pane.stop()
        }

        credentialStore.deleteToken(deviceId: deviceId)
        localDashboard.settings.savedRemoteDevices.removeAll { $0.deviceId == deviceId }
        localDashboard.settings.savedRemoteDevices = AppSettings.normalizeSavedRemoteDevices(localDashboard.settings.savedRemoteDevices)
        settingsStore.save(localDashboard.settings)
        refreshDeviceSelectorInventory()
    }

    public func beginRepairSavedDevice(_ deviceId: String) async {
        guard let saved = localDashboard.settings.savedRemoteDevices.first(where: { $0.deviceId == deviceId }) else { return }
        openDeviceSelector()
        await probeAndBeginPairing(
            host: saved.host,
            port: saved.port,
            displayName: saved.displayName,
            osKind: saved.osKind ?? "remote",
            invertAxis: false
        )
    }

    public func openSshUpdateForDevice(_ deviceId: String) {
        guard let saved = localDashboard.settings.savedRemoteDevices.first(where: { $0.deviceId == deviceId }) else { return }
        openDeviceSelector()
        deviceSelector.beginDeployStep(
            host: saved.host,
            sshPort: saved.sshPort ?? 22,
            agentPort: saved.port,
            isUpdate: true,
            targetDeviceId: saved.deviceId,
            osHint: saved.osKind ?? "linux",
            targetVersion: appVersion,
            sshUsername: saved.sshUsername
        )
    }

    @discardableResult
    public func confirmSshDeploy() async -> Bool {
        let host = deviceSelector.deployHost.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !host.isEmpty else {
            deviceSelector.deployError = "Enter a target hostname or IP address."
            return false
        }

        let sshPort = Int(deviceSelector.deploySshPortText).flatMap { (1...65535).contains($0) ? $0 : nil } ?? 22
        let agentPort = Int(deviceSelector.deployAgentPortText).flatMap { (1...65535).contains($0) ? $0 : nil } ?? TesselWireConstants.defaultPort
        let localArchive = deviceSelector.deployLocalArchivePath.trimmingCharacters(in: .whitespacesAndNewlines)

        deviceSelector.isDeploying = true
        deviceSelector.deployError = ""
        deviceSelector.deployStatusMessage = "Connecting to \(host) via SSH..."

        let req = RemoteDeployRequest(
            host: host,
            username: deviceSelector.deployUsername.trimmingCharacters(in: .whitespacesAndNewlines),
            sshPort: sshPort,
            agentPort: agentPort,
            targetVersion: deviceSelector.deployTargetVersion,
            localArchivePath: localArchive.isEmpty ? nil : localArchive
        )

        let result = await deployerService.deployViaSsh(request: req) { [weak self] msg in
            Task { @MainActor [weak self] in
                self?.deviceSelector.deployStatusMessage = msg
            }
        }
        deviceSelector.isDeploying = false

        guard result.success else {
            deviceSelector.deployError = result.summary
            return false
        }

        deviceSelector.deployStatusMessage = result.summary

        if let status = result.status {
            let canonicalId = "remote:\(status.agentId)"
            let osKind: String
            if status.agentId.lowercased().hasPrefix("mac-") { osKind = "macos" }
            else if status.agentId.lowercased().hasPrefix("win-") { osKind = "windows" }
            else { osKind = "linux" }

            let saved = SavedRemoteDevice(
                deviceId: canonicalId,
                displayName: status.hostname,
                host: host,
                port: status.port,
                certificateFingerprintSha256: RemoteEndpointHelpers.normalizeFingerprint(status.fingerprintSha256),
                osKind: osKind,
                sshUsername: req.username.isEmpty ? nil : req.username,
                sshPort: req.sshPort
            )
            upsertSavedRemoteDevice(saved)
            credentialStore.saveToken(deviceId: canonicalId, token: status.token)
            restartRemotePaneIfOpen(saved)
            openOrFocusRemoteDevice(saved, invertAxis: false)
            isDeviceSelectorOpen = false
            return true
        }

        if let targetId = deviceSelector.deployTargetDeviceId,
           var existing = localDashboard.settings.savedRemoteDevices.first(where: { $0.deviceId == targetId }) {
            if !req.username.isEmpty { existing.sshUsername = req.username }
            existing.sshPort = req.sshPort
            upsertSavedRemoteDevice(existing)
            restartRemotePaneIfOpen(existing)
        }
        return true
    }

    private func probeAndBeginPairing(host: String, port: Int, displayName: String, osKind: String, invertAxis: Bool) async {
        deviceSelector.isProbingOrPairing = true
        deviceSelector.pairingError = ""
        do {
            let probeClient = clientFactory.createClient()
            let probe = try await probeClient.probeCertificate(host: host, port: port)
            deviceSelector.beginPairingStep(
                host: host,
                port: port,
                displayName: displayName,
                osKind: osKind,
                fingerprintSha256: probe.certificateFingerprintSha256,
                invertAxis: invertAxis
            )
        } catch {
            deviceSelector.isProbingOrPairing = false
            deviceSelector.pairingError = "Could not reach \(host):\(port): \(error.localizedDescription)"
        }
    }

    @discardableResult
    public func confirmInlinePairing() async -> Bool {
        let token = deviceSelector.pairingTokenInput.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !token.isEmpty else {
            deviceSelector.pairingError = "Enter the agent's pairing token."
            return false
        }

        deviceSelector.isProbingOrPairing = true
        deviceSelector.pairingError = ""

        let tempDevice = SavedRemoteDevice(
            deviceId: "pending:\(deviceSelector.pairingHost):\(deviceSelector.pairingPort)",
            displayName: deviceSelector.pairingDisplayName,
            host: deviceSelector.pairingHost,
            port: deviceSelector.pairingPort,
            certificateFingerprintSha256: deviceSelector.pairingFingerprintSha256,
            osKind: deviceSelector.pairingOsKind
        )

        let verifyClient = clientFactory.createClient()
        do {
            let manifest = try await verifyClient.connect(device: tempDevice, token: token, intervalMs: samplingIntervalMs)
            await verifyClient.disconnect()

            let canonicalId = "remote:\(manifest.agentId)"
            let prior = localDashboard.settings.savedRemoteDevices.first(where: { $0.deviceId == canonicalId })
            let saved = SavedRemoteDevice(
                deviceId: canonicalId,
                displayName: manifest.hostname.isEmpty ? deviceSelector.pairingHost : manifest.hostname,
                host: deviceSelector.pairingHost,
                port: deviceSelector.pairingPort,
                certificateFingerprintSha256: deviceSelector.pairingFingerprintSha256,
                osKind: manifest.osKind,
                sshUsername: prior?.sshUsername,
                sshPort: prior?.sshPort
            )
            upsertSavedRemoteDevice(saved)
            credentialStore.saveToken(deviceId: canonicalId, token: token)
            restartRemotePaneIfOpen(saved)

            openOrFocusRemoteDevice(saved, invertAxis: deviceSelector.pendingInvertAxis)
            deviceSelector.isProbingOrPairing = false
            isDeviceSelectorOpen = false
            return true
        } catch {
            await verifyClient.disconnect()
            deviceSelector.isProbingOrPairing = false
            deviceSelector.pairingError = "Pairing failed: \(error.localizedDescription)"
            return false
        }
    }

    public func openOrFocusDevice(_ deviceId: String, invertAxis: Bool = false) {
        if deviceId != PaneWorkspaceEngine.localDeviceId && panesByDeviceId[deviceId] == nil {
            guard let saved = localDashboard.settings.savedRemoteDevices.first(where: { $0.deviceId == deviceId }) else { return }
            createAndStartRemotePane(saved)
        }
        workspaceState = PaneWorkspaceEngine.openOrFocusDevice(
            state: workspaceState,
            deviceId: deviceId,
            viewportWidth: workspaceSurfaceWidth,
            viewportHeight: workspaceSurfaceHeight,
            invertAxis: invertAxis
        )
        syncPaneFocusFlags()
        updateAllPaneViewports()
        refreshDeviceSelectorInventory()
        persistWorkspaceLayout()
    }

    public func openOrFocusRemoteDevice(_ device: SavedRemoteDevice, invertAxis: Bool = false) {
        upsertSavedRemoteDevice(device)
        if panesByDeviceId[device.deviceId] == nil {
            createAndStartRemotePane(device)
        }
        openOrFocusDevice(device.deviceId, invertAxis: invertAxis)
    }

    // ---- Internal Helpers ----

    private func closeProcessModalsOnly() {
        let wasOpen = isPickerOpen || isDetailOpen
        localDashboard.closeActiveModal()
        isPickerOpen = localDashboard.isPickerOpen
        isDetailOpen = localDashboard.isDetailOpen
        if wasOpen && !isPickerOpen && !isDetailOpen, let pane = activeProcessPane {
            if pane.isRemote {
                Task { await pane.notifyProcessUnsubscribe() }
            }
            activeProcessPane = nil
        }
    }

    private func upsertSavedRemoteDevice(_ device: SavedRemoteDevice) {
        if let idx = localDashboard.settings.savedRemoteDevices.firstIndex(where: { $0.deviceId == device.deviceId }) {
            localDashboard.settings.savedRemoteDevices[idx] = device
        } else {
            localDashboard.settings.savedRemoteDevices.append(device)
        }
        localDashboard.settings.savedRemoteDevices = AppSettings.normalizeSavedRemoteDevices(localDashboard.settings.savedRemoteDevices)
        settingsStore.save(localDashboard.settings)
    }

    private func createAndStartRemotePane(_ device: SavedRemoteDevice) {
        let remoteSettings = AppSettings(
            samplingIntervalMs: samplingIntervalMs,
            coreDisplayMode: localDashboard.coreDisplayMode
        )
        let client = clientFactory.createClient()
        let dash = DashboardViewModel(
            telemetryProvider: PushOnlyTelemetryProvider(),
            processProvider: NoOpProcessTelemetryProvider(),
            settingsStore: NoOpSettingsStore(remoteSettings),
            autoStartPolling: false
        )
        let pane = DevicePaneViewModel(
            device: device,
            dashboard: dash,
            remoteClient: client,
            credentialStore: credentialStore,
            intervalProvider: { [weak self] in self?.samplingIntervalMs ?? AppSettings.defaultIntervalMs },
            appVersion: appVersion
        )
        panesByDeviceId[device.deviceId] = pane
        pane.startRemoteSession()
    }

    private func restartRemotePaneIfOpen(_ updatedDevice: SavedRemoteDevice) {
        if let oldPane = panesByDeviceId.removeValue(forKey: updatedDevice.deviceId) {
            oldPane.stop()
            createAndStartRemotePane(updatedDevice)
            syncPaneFocusFlags()
            objectWillChange.send()
        }
    }

    private func ensureRemotePanesMaterialized() {
        for leaf in PaneWorkspaceEngine.collectLeaves(workspaceState.root) {
            if let devId = leaf.deviceId, devId != PaneWorkspaceEngine.localDeviceId, panesByDeviceId[devId] == nil,
               let saved = localDashboard.settings.savedRemoteDevices.first(where: { $0.deviceId == devId }) {
                createAndStartRemotePane(saved)
            }
        }
    }

    private func pruneUnknownSavedPanes() {
        var known = Set(localDashboard.settings.savedRemoteDevices.map(\.deviceId))
        known.insert(PaneWorkspaceEngine.localDeviceId)
        var cur = workspaceState
        for leaf in PaneWorkspaceEngine.collectLeaves(cur.root) {
            if let devId = leaf.deviceId, !known.contains(devId), let pId = leaf.paneId {
                cur = PaneWorkspaceEngine.closePane(state: cur, paneId: pId)
            }
        }
        workspaceState = cur
    }

    private func syncPaneFocusFlags() {
        let leaves = PaneWorkspaceEngine.collectLeaves(workspaceState.root)
        let focusedDev = leaves.first(where: { $0.paneId == workspaceState.focusedPaneId })?.deviceId
        let maxDev = workspaceState.maximizedPaneId.flatMap { maxId in
            leaves.first(where: { $0.paneId == maxId })?.deviceId
        }
        for pane in panesByDeviceId.values {
            pane.isFocused = (pane.deviceId == focusedDev)
            pane.isMaximized = (pane.deviceId == maxDev)
        }
    }

    private func updateAllPaneViewports() {
        let plan = computeCurrentLayout()
        let headerDeduction = plan.showPaneHeaders ? PaneWorkspaceEngine.paneHeaderHeight : 0.0
        for rect in plan.panes {
            if let pane = panesByDeviceId[rect.deviceId] {
                pane.dashboard.updateViewportSize(width: rect.width, height: max(1.0, rect.height - headerDeduction))
            }
        }
    }

    private func refreshDeviceSelectorInventory() {
        let openIds = PaneWorkspaceEngine.collectLeaves(workspaceState.root).compactMap(\.deviceId)
        let connectedIds = panesByDeviceId.values.filter(\.isConnected).map(\.deviceId)
        let versions = Dictionary(uniqueKeysWithValues: panesByDeviceId.map { ($0.key, $0.value.agentVersion) })
        deviceSelector.updateInventory(
            savedDevices: localDashboard.settings.savedRemoteDevices,
            discoveredAgents: discoveryService.discoveredAgents,
            openDeviceIds: openIds,
            connectedDeviceIds: connectedIds,
            discoveredLanHosts: discoveryService.discoveredLanHosts,
            agentVersionsByDeviceId: versions,
            appVersion: appVersion
        )
    }

    private func persistWorkspaceLayout() {
        localDashboard.settings.workspaceLayout = workspaceState.deepClone()
        settingsStore.save(localDashboard.settings)
    }
}
