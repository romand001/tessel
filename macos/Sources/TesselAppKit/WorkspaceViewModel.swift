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
    public let sshUsername: String?
    public let aliases: [String]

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
        isPendingForget: Bool = false,
        sshUsername: String? = nil,
        aliases: [String]? = nil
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
        self.sshUsername = sshUsername ?? discoveredLanHost?.sshUsername
        self.aliases = aliases ?? discoveredLanHost?.aliases ?? []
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
    @Published public private(set) var isScanningLan: Bool = false
    @Published public private(set) var scanStatusText: String = ""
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
    public var hasScanStatus: Bool { !scanStatusText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    public var scanLanButtonText: String { isScanningLan ? "Scanning..." : "Scan LAN" }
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
    private var localDeviceSubtitle: String = ProcessInfo.processInfo.hostName
    private var isRebuilding: Bool = false

    public init() {}

    public func updateInventory(
        savedDevices: [SavedRemoteDevice],
        discoveredAgents: [DiscoveredAgent],
        openDeviceIds: [String],
        connectedDeviceIds: [String],
        discoveredLanHosts: [DiscoveredLanHost] = [],
        agentVersionsByDeviceId: [String: String?] = [:],
        appVersion: String = RemoteAgentDeployer.defaultAppVersion,
        isScanning: Bool = false,
        scanStatusText: String? = nil,
        localDeviceDisplayName: String? = nil
    ) {
        self.savedDevices = savedDevices
        self.discoveredAgents = discoveredAgents
        self.discoveredLanHosts = discoveredLanHosts
        self.openDeviceIds = Set(openDeviceIds)
        self.connectedDeviceIds = Set(connectedDeviceIds)
        self.agentVersionsByDeviceId = agentVersionsByDeviceId
        self.appVersion = appVersion.isEmpty ? RemoteAgentDeployer.defaultAppVersion : appVersion
        self.isScanningLan = isScanning
        self.scanStatusText = scanStatusText ?? ""
        if let name = localDeviceDisplayName?.trimmingCharacters(in: .whitespacesAndNewlines), !name.isEmpty {
            self.localDeviceSubtitle = name
        }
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
        } else {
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
            subtitle: localDeviceSubtitle,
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
        func addKnownHostKey(_ raw: String) {
            var clean = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            while clean.hasSuffix(".") { clean.removeLast() }
            guard !clean.isEmpty else { return }
            let lower = clean.lowercased()
            knownHosts.insert(lower)
            if lower.hasSuffix(".local") && lower.count > 6 {
                knownHosts.insert(String(lower.dropLast(6)))
            }
        }

        for saved in savedDevices {
            addKnownHostKey(saved.host)
            addKnownHostKey(saved.displayName)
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
            addKnownHostKey(agent.host)
            addKnownHostKey(agent.displayName)
            if matchedDiscIds.contains(agent.agentId) { continue }
            let sourceLabel = agent.agentId.lowercased().hasPrefix("probed-") ? "LAN" : "Bonjour"
            let entry = DeviceSelectorItem(
                kind: .discoveredLan,
                deviceId: "remote:\(agent.agentId)",
                displayName: agent.displayName,
                subtitle: "\(agent.host):\(agent.port)  •  \(sourceLabel)",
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
            if matchesAnyKnownHost(lanHost, knownHosts: knownHosts) {
                continue
            }
            let sourceLabel = lanHost.source.isEmpty ? "LAN" : lanHost.source
            let endpointPart: String
            if let user = lanHost.sshUsername, !user.isEmpty {
                endpointPart = "\(user)@\(lanHost.host):\(lanHost.sshPort)"
            } else {
                endpointPart = "\(lanHost.host):\(lanHost.sshPort)"
            }
            let entry = DeviceSelectorItem(
                kind: .discoveredLanSsh,
                deviceId: "ssh:\(lanHost.host):\(lanHost.sshPort)",
                displayName: lanHost.hostname,
                subtitle: "\(endpointPart)  •  \(sourceLabel)",
                osTag: lanHost.osHint.uppercased(),
                statusBadge: "INSTALL",
                isOpen: false,
                requiresPairing: false,
                host: lanHost.host,
                port: TesselWireConstants.defaultPort,
                discoveredLanHost: lanHost,
                sshPort: lanHost.sshPort,
                sshUsername: lanHost.sshUsername,
                aliases: lanHost.aliases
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
                let hasExactSsh = items.contains {
                    $0.kind == .discoveredLanSsh && $0.host.caseInsensitiveCompare(ep.host) == .orderedSame
                }
                if !hasExactSsh {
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
        } else if let sshTarget = NetworkDiscoveryHelpers.parseManualSshTarget(q) {
            let hasExplicitUserOrPort = (sshTarget.username?.isEmpty == false) || sshTarget.sshPort != 22
            let exactExisting = !hasExplicitUserOrPort && items.contains { item in
                (item.kind == .savedRemote || item.kind == .discoveredLanSsh) && (
                    item.host.caseInsensitiveCompare(sshTarget.host) == .orderedSame ||
                    item.displayName.caseInsensitiveCompare(sshTarget.host) == .orderedSame ||
                    item.aliases.contains { $0.caseInsensitiveCompare(sshTarget.host) == .orderedSame }
                )
            }
            if !exactExisting {
                var targetLabel = (sshTarget.username?.isEmpty == false)
                    ? "\(sshTarget.username!)@\(sshTarget.host)"
                    : sshTarget.host
                if sshTarget.sshPort != 22 {
                    targetLabel += ":\(sshTarget.sshPort)"
                }
                items.append(DeviceSelectorItem(
                    kind: .manualSshInstall,
                    deviceId: "ssh-manual:\(targetLabel)",
                    displayName: "Install Tessel Agent on \(targetLabel) via SSH...",
                    subtitle: "Deploy verified tessel-agent release over SSH & auto-pair",
                    osTag: "SSH",
                    statusBadge: "INSTALL",
                    isOpen: false,
                    requiresPairing: false,
                    host: sshTarget.host,
                    port: TesselWireConstants.defaultPort,
                    sshPort: sshTarget.sshPort,
                    sshUsername: sshTarget.username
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

    private func matchesAnyKnownHost(_ lanHost: DiscoveredLanHost, knownHosts: Set<String>) -> Bool {
        if isKnown(lanHost.host, knownHosts: knownHosts) || isKnown(lanHost.hostname, knownHosts: knownHosts) {
            return true
        }
        return lanHost.aliases.contains { isKnown($0, knownHosts: knownHosts) }
    }

    private func isKnown(_ raw: String, knownHosts: Set<String>) -> Bool {
        var clean = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        while clean.hasSuffix(".") { clean.removeLast() }
        guard !clean.isEmpty else { return false }
        let lower = clean.lowercased()
        if knownHosts.contains(lower) { return true }
        if lower.hasSuffix(".local") && lower.count > 6 {
            return knownHosts.contains(String(lower.dropLast(6)))
        }
        return false
    }

    private func matches(_ item: DeviceSelectorItem, query: String) -> Bool {
        if query.isEmpty { return true }
        return item.displayName.localizedCaseInsensitiveContains(query)
            || item.subtitle.localizedCaseInsensitiveContains(query)
            || item.osTag.localizedCaseInsensitiveContains(query)
            || item.deviceId.localizedCaseInsensitiveContains(query)
            || item.aliases.contains { $0.localizedCaseInsensitiveContains(query) }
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
    @Published public private(set) var connectionState: RemoteConnectionState {
        didSet {
            if oldValue != connectionState {
                onConnectionStateTransition?(oldValue, connectionState)
            }
        }
    }
    public var onConnectionStateTransition: ((RemoteConnectionState, RemoteConnectionState) -> Void)?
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

    internal func updateLocalDisplayName(_ name: String) {
        guard !isRemote else { return }
        let trimmed = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty && displayName != trimmed {
            displayName = trimmed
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
    public let commandPalette: CommandPaletteViewModel
    public private(set) var settingsModal: SettingsViewModel!
    public var processPicker: ProcessPickerViewModel { localDashboard.processPicker }
    public var processDetail: ProcessDetailViewModel { localDashboard.processDetail }

    private let settingsStore: SettingsStoring
    private let credentialStore: CredentialStoring
    private let discoveryService: DeviceDiscoveryProviding
    private let clientFactory: RemoteAgentClientFactory
    private let deployerService: RemoteAgentDeployerServing
    private let notificationService: NotificationProviding
    private let startupService: StartupRegistrationProviding
    private let trayIconService: TrayIconProviding
    private let updateService: AppUpdateProviding
    private let lifecycleService: AppLifecycleProviding
    private let notificationEvaluator = NotificationEvaluator()
    private let appVersion: String
    private let settingsFilePath: String
    private var panesByDeviceId: [String: DevicePaneViewModel] = [:]
    private var activeProcessPane: DevicePaneViewModel?
    private var activeDeployTask: Task<RemoteDeployResult, Never>?
    private var activeDeployRunId: UUID?
    private var cancellables: Set<AnyCancellable> = []

    private var windowWidth: Double = 1240.0
    private var workspaceSurfaceWidth: Double = 1240.0
    private var workspaceSurfaceHeight: Double = 720.0
    private var localDeviceDisplayName: String
    private var deferredServicesStarted: Bool = false

    @Published public private(set) var workspaceState: WorkspaceState
    @Published public private(set) var shortcutMap: ShortcutMap
    @Published public private(set) var isWindowMiniStrip: Bool = false
    @Published public private(set) var isDeviceSelectorOpen: Bool = false
    @Published public private(set) var isPickerOpen: Bool = false
    @Published public private(set) var isDetailOpen: Bool = false
    @Published public private(set) var isCommandPaletteOpen: Bool = false
    @Published public private(set) var isSettingsOpen: Bool = false
    @Published public private(set) var isExplicitQuitRequested: Bool = false

    public var onShowWindow: (() -> Void)?
    public var onResetWindowBounds: (() -> Void)?

    public var showPaneHeaders: Bool { workspaceState.showPaneHeaders }
    public var isSingleLocalPane: Bool { !showPaneHeaders }
    public var isAnyModalOpen: Bool { isDeviceSelectorOpen || isPickerOpen || isDetailOpen || isCommandPaletteOpen || isSettingsOpen }
    public var alwaysOnTop: Bool { localDashboard.alwaysOnTop }
    public var samplingIntervalMs: Int { localDashboard.samplingIntervalMs }
    public var isFastCadence: Bool { localDashboard.isFastCadence }
    public var isDefaultCadence: Bool { localDashboard.isDefaultCadence }
    public var isSlowCadence: Bool { localDashboard.isSlowCadence }
    public var uiScaleFactor: Double { ThemeCatalog.scaleFactor(for: localDashboard.settings.uiScale) }

    public var commandPaletteShortcutText: String { shortcutMap.chord(for: CommandIds.openCommandPalette).formatForMacOS() }
    public var settingsShortcutText: String { shortcutMap.chord(for: CommandIds.openSettings).formatForMacOS() }
    public var devicesShortcutText: String { shortcutMap.chord(for: CommandIds.openDeviceSelector).formatForMacOS() }
    public var processesShortcutText: String { shortcutMap.chord(for: CommandIds.openProcessPicker).formatForMacOS() }
    public var alwaysOnTopShortcutText: String { shortcutMap.chord(for: CommandIds.toggleAlwaysOnTop).formatForMacOS() }
    public var restartShortcutText: String { shortcutMap.chord(for: CommandIds.restartApp).formatForMacOS() }
    public var quitShortcutText: String { shortcutMap.chord(for: CommandIds.quitApp).formatForMacOS() }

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
        appVersion: String = RemoteAgentDeployer.defaultAppVersion,
        notificationService: NotificationProviding = NullNotificationService(),
        startupService: StartupRegistrationProviding = NullStartupRegistrationService(),
        trayIconService: TrayIconProviding? = nil,
        updateService: AppUpdateProviding = NullAppUpdateService(),
        lifecycleService: AppLifecycleProviding = NullAppLifecycleService(),
        settingsFilePath: String? = nil,
        checkUpdatesOnStart: Bool = false,
        deferRemoteConnect: Bool = false
    ) {
        self.localDashboard = localDashboard
        self.settingsStore = settingsStore
        self.credentialStore = credentialStore
        self.discoveryService = discoveryService
        self.clientFactory = clientFactory
        self.deployerService = deployerService
        let resolvedTrayService = trayIconService ?? NullTrayIconService()
        self.notificationService = notificationService
        self.startupService = startupService
        self.trayIconService = resolvedTrayService
        self.updateService = updateService
        self.lifecycleService = lifecycleService
        self.appVersion = appVersion.isEmpty ? RemoteAgentDeployer.defaultAppVersion : appVersion
        self.settingsFilePath = settingsFilePath ?? (settingsStore as? SettingsStore)?.fileURL.path ?? ""
        self.deviceSelector = DeviceSelectorViewModel()
        self.commandPalette = CommandPaletteViewModel()
        self.localDeviceDisplayName = Self.resolveFastLocalDisplayName()

        localDashboard.settings.savedRemoteDevices = AppSettings.normalizeSavedRemoteDevices(localDashboard.settings.savedRemoteDevices)
        self.shortcutMap = ShortcutMap(customOverrides: localDashboard.settings.customShortcuts)

        let localPane = DevicePaneViewModel(
            displayName: self.localDeviceDisplayName,
            dashboard: localDashboard,
            processProvider: localDashboard.localProcessProvider
        )
        self.panesByDeviceId[PaneWorkspaceEngine.localDeviceId] = localPane

        let initialLayout: WorkspaceState
        if restoreSavedLayout, localDashboard.settings.restoreWorkspaceLayout, let saved = localDashboard.settings.workspaceLayout {
            initialLayout = PaneWorkspaceEngine.normalize(saved)
        } else {
            initialLayout = .createDefaultLocal()
        }
        self.workspaceState = initialLayout

        self.settingsModal = SettingsViewModel(
            appVersion: self.appVersion,
            settingsFilePath: self.settingsFilePath,
            initialShortcutMap: self.shortcutMap,
            startupService: startupService,
            notificationService: notificationService,
            updateService: updateService,
            lifecycleService: lifecycleService,
            diagnosticsBuilder: { [weak self] in self?.buildDiagnosticsSummary() ?? "" },
            getSettings: { [weak self] in self?.localDashboard.settings ?? AppSettings() },
            mutateSettings: { [weak self] mutator in
                guard let self else { return }
                mutator(&self.localDashboard.settings)
                self.applyPreferencesAndSave()
            },
            onCadenceChanged: { [weak self] ms in self?.setSamplingInterval(ms) },
            onAlwaysOnTopChanged: { [weak self] enabled in
                guard let self else { return }
                if self.alwaysOnTop != enabled { self.toggleAlwaysOnTop() }
            },
            onMinimizeToTrayChanged: { [weak self] enabled in
                self?.trayIconService.setVisible(enabled)
            },
            onShortcutsChanged: { [weak self] map in
                guard let self else { return }
                self.shortcutMap = map
                self.commandPalette.updateContext(shortcutMap: map, recentCommandIds: self.localDashboard.settings.recentCommandIds)
                self.objectWillChange.send()
            },
            onResetAllSettings: { [weak self] in
                self?.resetAllSettingsToDefaults()
            }
        )

        pruneUnknownSavedPanes()
        ensureRemotePanesMaterialized(startSessions: !deferRemoteConnect)
        syncPaneFocusFlags()

        localDashboard.objectWillChange.sink { [weak self] _ in
            self?.objectWillChange.send()
        }.store(in: &cancellables)

        localDashboard.onSnapshotApplied = { [weak self] _ in
            guard let self else { return }
            StartupProfiler.markFirstTelemetryApplied()
            if let notif = self.notificationEvaluator.evaluateThermal(
                settings: self.localDashboard.settings,
                deviceId: PaneWorkspaceEngine.localDeviceId,
                deviceDisplayName: self.localDeviceDisplayName,
                peakTempC: self.localDashboard.peakTemperatureC
            ) {
                self.notificationService.send(notif)
            }
        }

        resolvedTrayService.onShowWindow = { [weak self] in self?.onShowWindow?() }
        resolvedTrayService.onCommandPalette = { [weak self] in
            self?.onShowWindow?()
            self?.openCommandPalette()
        }
        resolvedTrayService.onSettings = { [weak self] in
            self?.onShowWindow?()
            self?.openSettings(.general)
        }
        resolvedTrayService.onToggleAlwaysOnTop = { [weak self] in self?.toggleAlwaysOnTop() }
        resolvedTrayService.onRestart = { [weak self] in
            Task { @MainActor [weak self] in await self?.executeCommand(CommandIds.restartApp) }
        }
        resolvedTrayService.onQuit = { [weak self] in
            Task { @MainActor [weak self] in await self?.executeCommand(CommandIds.quitApp) }
        }
        if localDashboard.settings.minimizeToTray {
            resolvedTrayService.setVisible(true)
        }
        resolvedTrayService.updateAlwaysOnTopState(localDashboard.settings.alwaysOnTop)

        ThemeManager.shared.apply(
            themeId: localDashboard.settings.themeId,
            accentId: localDashboard.settings.accentId,
            uiScale: localDashboard.settings.uiScale,
            showSparklineFill: localDashboard.settings.showSparklineFill
        )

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

        if checkUpdatesOnStart && localDashboard.settings.autoCheckUpdates {
            Task { @MainActor [weak self] in
                await self?.checkForUpdatesAndNotify()
            }
        }
    }

    /// Starts local telemetry polling, restored remote sessions, Bonjour discovery, and delayed update checks
    /// strictly after the main window has rendered its first frame.
    public func startDeferredServices(
        startLocalPolling: Bool = true,
        startDiscovery: Bool = true,
        checkUpdates: Bool = false,
        updateCheckDelayMs: Int = 2500
    ) {
        guard !deferredServicesStarted else { return }
        deferredServicesStarted = true

        if startLocalPolling && !localDashboard.isPollingPaused {
            localDashboard.startPolling()
        }

        for pane in panesByDeviceId.values where pane.isRemote {
            pane.startRemoteSession()
        }

        if startDiscovery {
            discoveryService.start()
        }

        if checkUpdates && localDashboard.settings.autoCheckUpdates {
            let delayNs = UInt64(max(0, updateCheckDelayMs)) * 1_000_000
            Task { @MainActor [weak self] in
                if delayNs > 0 {
                    try? await Task.sleep(nanoseconds: delayNs)
                }
                await self?.checkForUpdatesAndNotify()
            }
        }

        // Refresh friendly macOS computer name asynchronously off @MainActor without blocking startup
        Task.detached(priority: .utility) { [weak self] in
            let friendly = Host.current().localizedName?.trimmingCharacters(in: .whitespacesAndNewlines)
            guard let friendly, !friendly.isEmpty else { return }
            await MainActor.run { [weak self] in
                guard let self, self.localDeviceDisplayName != friendly else { return }
                self.localDeviceDisplayName = friendly
                self.panesByDeviceId[PaneWorkspaceEngine.localDeviceId]?.updateLocalDisplayName(friendly)
                self.refreshDeviceSelectorInventory()
            }
        }
    }

    private static func resolveFastLocalDisplayName() -> String {
        // Avoid Host.current().localizedName on @MainActor (blocking reverse-DNS / SCDynamicStore call)
        let raw = ProcessInfo.processInfo.hostName.trimmingCharacters(in: .whitespacesAndNewlines)
        if raw.hasSuffix(".local") {
            let trimmed = String(raw.dropLast(".local".count))
            if !trimmed.isEmpty { return trimmed }
        }
        return raw.isEmpty ? "Mac" : raw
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
        trayIconService.updateAlwaysOnTopState(localDashboard.alwaysOnTop)
        settingsModal.sync(shortcutMap: shortcutMap)
    }

    public func saveWindowBounds(left: Double, top: Double, width: Double, height: Double) {
        localDashboard.settings.workspaceLayout = workspaceState.deepClone()
        localDashboard.saveWindowBounds(left: left, top: top, width: width, height: height)
    }

    public func stopAll() {
        cancelSshDeploy()
        discoveryService.stop()
        localDashboard.stopPolling()
        trayIconService.setVisible(false)
        for pane in panesByDeviceId.values where pane.isRemote {
            pane.stop()
        }
    }

    // ---- Modal Flows (Cmd+Shift+P, Cmd+,, Cmd+N, Cmd+P, Enter, Esc, Cmd+W) ----

    public func openCommandPalette() {
        closeAllModalsInternal()
        commandPalette.resetForOpen(shortcutMap: shortcutMap, recentCommandIds: localDashboard.settings.recentCommandIds)
        isCommandPaletteOpen = true
    }

    public func openSettings(_ tab: SettingsTabId = .general) {
        closeAllModalsInternal()
        settingsModal.sync(shortcutMap: shortcutMap)
        settingsModal.activeTab = tab
        isSettingsOpen = true
    }

    public func openDeviceSelector() {
        closeAllModalsInternal()
        refreshDeviceSelectorInventory()
        deviceSelector.resetForOpen()
        isDeviceSelectorOpen = true
        Task { [weak self] in
            await self?.triggerDiscoveryRefresh(fullSubnetScan: false)
        }
    }

    public func scanLan() async {
        await triggerDiscoveryRefresh(fullSubnetScan: true)
    }

    private func triggerDiscoveryRefresh(fullSubnetScan: Bool) async {
        await discoveryService.refreshDiscovery(fullSubnetScan: fullSubnetScan)
        refreshDeviceSelectorInventory()
    }

    public func openProcessPicker() async {
        isDeviceSelectorOpen = false
        isCommandPaletteOpen = false
        isSettingsOpen = false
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
        if isCommandPaletteOpen {
            isCommandPaletteOpen = false
            return
        }
        if isSettingsOpen {
            if settingsModal.isRecordingShortcut {
                settingsModal.cancelRecording()
                return
            }
            isSettingsOpen = false
            return
        }
        if isDeviceSelectorOpen {
            if deviceSelector.isPairingMode {
                deviceSelector.cancelPairingStep()
                return
            }
            if deviceSelector.isDeployMode {
                cancelSshDeploy()
                return
            }
            isDeviceSelectorOpen = false
            return
        }
        closeProcessModalsOnly()
    }

    public func requestExplicitQuit() {
        isExplicitQuitRequested = true
    }

    public func executeCommand(_ commandId: String, recordMru: Bool = false) async {
        if recordMru, let def = CommandPaletteEngine.command(for: commandId), def.showInPalette {
            localDashboard.settings.recentCommandIds = CommandPaletteEngine.recordRecent(
                existing: localDashboard.settings.recentCommandIds,
                commandId: commandId
            )
            settingsStore.save(localDashboard.settings)
        }

        switch commandId {
        case CommandIds.openCommandPalette:
            openCommandPalette()
        case CommandIds.openSettings, CommandIds.settingsGeneral:
            openSettings(.general)
        case CommandIds.settingsAppearance:
            openSettings(.appearance)
        case CommandIds.settingsTelemetry:
            openSettings(.telemetry)
        case CommandIds.settingsNotifications:
            openSettings(.notifications)
        case CommandIds.settingsShortcuts:
            openSettings(.shortcuts)
        case CommandIds.settingsUpdatesAbout:
            openSettings(.updatesAbout)
        case CommandIds.toggleAlwaysOnTop:
            toggleAlwaysOnTop()
        case CommandIds.checkForUpdates:
            openSettings(.updatesAbout)
            await checkForUpdatesAndNotify()
        case CommandIds.restartApp:
            isExplicitQuitRequested = true
            settingsStore.save(localDashboard.settings)
            lifecycleService.restartApplication()
        case CommandIds.quitApp:
            isExplicitQuitRequested = true
            settingsStore.save(localDashboard.settings)
            lifecycleService.quitApplication()
        case CommandIds.openDeviceSelector:
            openDeviceSelector()
        case CommandIds.openProcessPicker:
            await openProcessPicker()
        case CommandIds.refreshSensors:
            await localDashboard.sampleOnce()
        case CommandIds.copySnapshot:
            lifecycleService.copyTextToClipboard(buildTelemetrySnapshotText())
        case CommandIds.openSettingsFolder:
            lifecycleService.openFolderInFileManager(path: settingsFilePath)
        case CommandIds.toggleMaximizePane:
            toggleMaximizeFocusedPane()
        case CommandIds.closePane:
            if isAnyModalOpen { closeActiveModal() }
            else { closeFocusedPane() }
        case CommandIds.resetWorkspaceSinglePane:
            resetWorkspaceToSingleLocalPane()
        case CommandIds.resetWindowBounds:
            onResetWindowBounds?()
        case CommandIds.focusPaneLeft:
            focusDirection(.left)
        case CommandIds.focusPaneRight:
            focusDirection(.right)
        case CommandIds.focusPaneUp:
            focusDirection(.up)
        case CommandIds.focusPaneDown:
            focusDirection(.down)
        case CommandIds.movePaneLeft:
            moveFocusedPane(.left)
        case CommandIds.movePaneRight:
            moveFocusedPane(.right)
        case CommandIds.movePaneUp:
            moveFocusedPane(.up)
        case CommandIds.movePaneDown:
            moveFocusedPane(.down)
        case CommandIds.resizePaneGrow:
            resizeFocusedPane(deltaRatio: PaneWorkspaceEngine.defaultResizeStep)
        case CommandIds.resizePaneShrink:
            resizeFocusedPane(deltaRatio: -PaneWorkspaceEngine.defaultResizeStep)
        case CommandIds.cadenceFast:
            setSamplingInterval(AppSettings.fastIntervalMs)
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.cadenceDefault:
            setSamplingInterval(AppSettings.defaultIntervalMs)
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.cadenceSlow:
            setSamplingInterval(AppSettings.slowIntervalMs)
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.toggleCoreDisplayMode:
            localDashboard.settings.coreDisplayMode = localDashboard.coreDisplayMode == .physical ? .logical : .physical
            applyPreferencesAndSave()
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.toggleTemperatureUnit:
            localDashboard.settings.temperatureUnit = localDashboard.settings.temperatureUnit == .celsius ? .fahrenheit : .celsius
            applyPreferencesAndSave()
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.clearHistory:
            for pane in panesByDeviceId.values { pane.dashboard.clearHistory() }
        case CommandIds.togglePausePolling:
            for pane in panesByDeviceId.values { pane.dashboard.togglePausePolling() }
        case CommandIds.themeObsidianDark:
            localDashboard.settings.themeId = .obsidianDark
            applyPreferencesAndSave()
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.themeMidnightSlate:
            localDashboard.settings.themeId = .midnightSlate
            applyPreferencesAndSave()
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.themeDaylightLight:
            localDashboard.settings.themeId = .daylightLight
            applyPreferencesAndSave()
            settingsModal.sync(shortcutMap: shortcutMap)
        case CommandIds.themeHighContrast:
            localDashboard.settings.themeId = .highContrast
            applyPreferencesAndSave()
            settingsModal.sync(shortcutMap: shortcutMap)
        default:
            break
        }
    }

    public func resetWorkspaceToSingleLocalPane() {
        for (id, pane) in panesByDeviceId where pane.isRemote {
            panesByDeviceId.removeValue(forKey: id)
            pane.stop()
        }
        workspaceState = .createDefaultLocal()
        syncPaneFocusFlags()
        updateWindowViewportSize(width: windowWidth, height: workspaceSurfaceHeight)
        persistWorkspaceLayout()
        refreshDeviceSelectorInventory()
    }

    public func checkForUpdatesAndNotify() async {
        if let info = await settingsModal.checkForUpdates(),
           let notif = notificationEvaluator.evaluateAppUpdate(settings: localDashboard.settings, updateInfo: info) {
            notificationService.send(notif)
        }
    }

    private func closeAllModalsInternal() {
        isCommandPaletteOpen = false
        isSettingsOpen = false
        isDeviceSelectorOpen = false
        closeProcessModalsOnly()
    }

    private func applyPreferencesAndSave() {
        ThemeManager.shared.apply(
            themeId: localDashboard.settings.themeId,
            accentId: localDashboard.settings.accentId,
            uiScale: localDashboard.settings.uiScale,
            showSparklineFill: localDashboard.settings.showSparklineFill
        )
        localDashboard.applyPreferences(localDashboard.settings)
        for pane in panesByDeviceId.values where pane.isRemote {
            pane.dashboard.applyPreferences(localDashboard.settings)
        }
        settingsStore.save(localDashboard.settings)
        objectWillChange.send()
    }

    private func resetAllSettingsToDefaults() {
        let preservedLeft = localDashboard.settings.windowLeft
        let preservedTop = localDashboard.settings.windowTop
        let preservedWidth = localDashboard.settings.windowWidth
        let preservedHeight = localDashboard.settings.windowHeight
        let preservedDevices = localDashboard.settings.savedRemoteDevices
        let preservedLayout = localDashboard.settings.workspaceLayout

        localDashboard.settings = AppSettings(
            windowLeft: preservedLeft,
            windowTop: preservedTop,
            windowWidth: preservedWidth,
            windowHeight: preservedHeight,
            savedRemoteDevices: preservedDevices,
            workspaceLayout: preservedLayout
        )
        shortcutMap = .createDefaults()
        notificationEvaluator.reset()
        trayIconService.setVisible(false)
        _ = startupService.setEnabled(false)
        if alwaysOnTop { toggleAlwaysOnTop() }
        setSamplingInterval(AppSettings.defaultIntervalMs)
        applyPreferencesAndSave()
        settingsModal.sync(shortcutMap: shortcutMap)
    }

    private func buildTelemetrySnapshotText() -> String {
        let d = focusedPane.dashboard
        return """
        Tessel v\(appVersion) — \(focusedPane.displayName) (\(focusedPane.osTag))
        CPU: \(d.cpuName) — \(d.cpuLoadText) @ \(d.cpuClockText) (\(d.cpuTempText), \(d.cpuPowerText))
        GPU: \(d.gpuName) — \(d.gpuUtilText) (\(d.gpuTempText), VRAM \(d.gpuVramText))
        Memory: \(d.memoryPercentText) (\(d.memoryUsedTotalText))
        Thermals Peak: \(d.peakTempText) • System Power: \(d.powerTotalText)
        Storage: R \(d.storageReadText) / W \(d.storageWriteText)
        Network (\(d.networkAdapterName)): ↓ \(d.networkDownloadText) / ↑ \(d.networkUploadText)
        """
    }

    private func buildDiagnosticsSummary() -> String {
        let s = localDashboard.settings
        return """
        Tessel v\(appVersion)
        macOS \(ProcessInfo.processInfo.operatingSystemVersionString)
        Theme: \(s.themeId.rawValue) / \(s.accentId.rawValue)
        Cadence: \(samplingIntervalMs)ms • History: \(s.historyWindowSeconds)s
        Panes: \(PaneWorkspaceEngine.collectLeaves(workspaceState.root).count)
        \(buildTelemetrySnapshotText())
        """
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
                targetVersion: appVersion,
                sshUsername: item.sshUsername ?? item.discoveredLanHost?.sshUsername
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

    /// Cancels any in-flight SSH deploy subprocess and exits deploy mode cleanly.
    public func cancelSshDeploy() {
        activeDeployRunId = nil
        activeDeployTask?.cancel()
        activeDeployTask = nil
        deviceSelector.cancelDeployStep()
    }

    @discardableResult
    public func confirmSshDeploy() async -> Bool {
        guard !deviceSelector.isDeploying else { return false }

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

        let runId = UUID()
        activeDeployRunId = runId
        let req = RemoteDeployRequest(
            host: host,
            username: deviceSelector.deployUsername.trimmingCharacters(in: .whitespacesAndNewlines),
            sshPort: sshPort,
            agentPort: agentPort,
            targetVersion: deviceSelector.deployTargetVersion,
            localArchivePath: localArchive.isEmpty ? nil : localArchive
        )

        let service = deployerService
        let deployTask = Task<RemoteDeployResult, Never> { [weak self] in
            await service.deployViaSsh(request: req) { msg in
                Task { @MainActor [weak self] in
                    guard let self, self.activeDeployRunId == runId else { return }
                    self.deviceSelector.deployStatusMessage = msg
                }
            }
        }
        activeDeployTask = deployTask
        let result = await deployTask.value

        guard activeDeployRunId == runId else {
            return false
        }
        activeDeployRunId = nil
        activeDeployTask = nil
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

    private func createAndStartRemotePane(_ device: SavedRemoteDevice, startSession: Bool = true) {
        let s = localDashboard.settings
        let remoteSettings = AppSettings(
            samplingIntervalMs: samplingIntervalMs,
            coreDisplayMode: s.coreDisplayMode,
            showSparklineFill: s.showSparklineFill,
            showHeatmapGlow: s.showHeatmapGlow,
            temperatureUnit: s.temperatureUnit,
            networkUnit: s.networkUnit,
            historyWindowSeconds: s.historyWindowSeconds,
            warmTempC: s.warmTempC,
            hotTempC: s.hotTempC,
            warmLoadPercent: s.warmLoadPercent,
            hotLoadPercent: s.hotLoadPercent,
            hiddenTiles: s.hiddenTiles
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
        dash.onSnapshotApplied = { [weak self, weak pane, weak dash] _ in
            guard let self, let pane, let dash else { return }
            if let notif = self.notificationEvaluator.evaluateThermal(
                settings: self.localDashboard.settings,
                deviceId: pane.deviceId,
                deviceDisplayName: pane.displayName,
                peakTempC: dash.peakTemperatureC
            ) {
                self.notificationService.send(notif)
            }
        }
        pane.onConnectionStateTransition = { [weak self, weak pane] prev, next in
            guard let self, let pane else { return }
            if let notif = self.notificationEvaluator.evaluateRemoteDisconnect(
                settings: self.localDashboard.settings,
                deviceId: pane.deviceId,
                deviceDisplayName: pane.displayName,
                previousState: prev,
                newState: next
            ) {
                self.notificationService.send(notif)
            }
        }
        panesByDeviceId[device.deviceId] = pane
        if startSession {
            pane.startRemoteSession()
        }
    }

    private func restartRemotePaneIfOpen(_ updatedDevice: SavedRemoteDevice) {
        if let oldPane = panesByDeviceId.removeValue(forKey: updatedDevice.deviceId) {
            oldPane.stop()
            createAndStartRemotePane(updatedDevice)
            syncPaneFocusFlags()
            objectWillChange.send()
        }
    }

    private func ensureRemotePanesMaterialized(startSessions: Bool = true) {
        for leaf in PaneWorkspaceEngine.collectLeaves(workspaceState.root) {
            if let devId = leaf.deviceId, devId != PaneWorkspaceEngine.localDeviceId, panesByDeviceId[devId] == nil,
               let saved = localDashboard.settings.savedRemoteDevices.first(where: { $0.deviceId == devId }) {
                createAndStartRemotePane(saved, startSession: startSessions)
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
            appVersion: appVersion,
            isScanning: discoveryService.isScanning,
            scanStatusText: discoveryService.scanStatusText,
            localDeviceDisplayName: localDeviceDisplayName
        )
    }

    private func persistWorkspaceLayout() {
        localDashboard.settings.workspaceLayout = workspaceState.deepClone()
        settingsStore.save(localDashboard.settings)
    }
}
