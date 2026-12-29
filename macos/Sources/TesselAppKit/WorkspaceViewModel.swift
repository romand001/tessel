import Combine
import Foundation
import TesselCore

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
    case manualEndpoint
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
        discoveredAgent: DiscoveredAgent? = nil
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
    }
}

/// ViewModel for the `Cmd+N` searchable Device Selector & inline TLS 1.3 TOFU pairing modal.
@MainActor
public final class DeviceSelectorViewModel: ObservableObject {
    @Published public var searchQuery: String = "" {
        didSet {
            if oldValue != searchQuery { rebuildList() }
        }
    }
    @Published public var selectedDeviceId: String?
    @Published public private(set) var filteredItems: [DeviceSelectorItem] = []

    @Published public private(set) var isPairingMode: Bool = false
    @Published public var isProbingOrPairing: Bool = false
    @Published public var pendingInvertAxis: Bool = false
    @Published public private(set) var pairingHost: String = ""
    @Published public private(set) var pairingPort: Int = TesselWireConstants.defaultPort
    @Published public private(set) var pairingDisplayName: String = ""
    @Published public private(set) var pairingOsKind: String = ""
    @Published public private(set) var pairingFingerprintSha256: String = ""
    @Published public var pairingTokenInput: String = ""
    @Published public var pairingError: String = ""

    public var pairingEndpointText: String { "\(pairingHost):\(pairingPort)" }
    public var selectedItem: DeviceSelectorItem? {
        filteredItems.first(where: { $0.deviceId == selectedDeviceId }) ?? filteredItems.first
    }

    private var savedDevices: [SavedRemoteDevice] = []
    private var discoveredAgents: [DiscoveredAgent] = []
    private var openDeviceIds: Set<String> = []
    private var connectedDeviceIds: Set<String> = []

    public init() {}

    public func updateInventory(
        savedDevices: [SavedRemoteDevice],
        discoveredAgents: [DiscoveredAgent],
        openDeviceIds: [String],
        connectedDeviceIds: [String]
    ) {
        self.savedDevices = savedDevices
        self.discoveredAgents = discoveredAgents
        self.openDeviceIds = Set(openDeviceIds)
        self.connectedDeviceIds = Set(connectedDeviceIds)
        rebuildList()
    }

    public func resetForOpen() {
        isPairingMode = false
        isProbingOrPairing = false
        pendingInvertAxis = false
        pairingError = ""
        pairingTokenInput = ""
        pairingFingerprintSha256 = ""
        searchQuery = ""
        rebuildList()
    }

    public func beginPairingStep(host: String, port: Int, displayName: String, osKind: String, fingerprintSha256: String, invertAxis: Bool) {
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

        for saved in savedDevices {
            let rawId = saved.deviceId.hasPrefix("remote:") ? String(saved.deviceId.dropFirst(7)) : saved.deviceId
            let match = discById[rawId] ?? discByEndpoint["\(saved.host.lowercased()):\(saved.port)"]
            if let match { matchedDiscIds.insert(match.agentId) }

            let isOpen = openDeviceIds.contains(saved.deviceId)
            let isConnected = connectedDeviceIds.contains(saved.deviceId)
            let badge = isOpen ? (isConnected ? "OPEN" : "RECONNECTING") : (match != nil ? "ONLINE" : "SAVED")

            let entry = DeviceSelectorItem(
                kind: .savedRemote,
                deviceId: saved.deviceId,
                displayName: saved.displayName,
                subtitle: "\(saved.host):\(saved.port)",
                osTag: (saved.osKind ?? "REMOTE").uppercased(),
                statusBadge: badge,
                isOpen: isOpen,
                requiresPairing: false,
                host: saved.host,
                port: saved.port,
                savedDevice: saved
            )
            if matches(entry, query: q) { items.append(entry) }
        }

        for agent in discoveredAgents where !matchedDiscIds.contains(agent.agentId) {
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

        if let ep = RemoteEndpointHelpers.parseEndpoint(q) {
            let exactSaved = savedDevices.contains { $0.host.caseInsensitiveCompare(ep.host) == .orderedSame && $0.port == ep.port }
            if !exactSaved {
                items.append(DeviceSelectorItem(
                    kind: .manualEndpoint,
                    deviceId: "manual:\(ep.host):\(ep.port)",
                    displayName: "Connect to \(ep.host):\(ep.port)...",
                    subtitle: "Pair new remote Tessel agent via TLS 1.3 TOFU + token",
                    osTag: "MANUAL",
                    statusBadge: "PAIR",
                    isOpen: false,
                    requiresPairing: true,
                    host: ep.host,
                    port: ep.port
                ))
            }
        }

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

    @Published public private(set) var displayName: String
    @Published public private(set) var osTag: String
    @Published public private(set) var connectionState: RemoteConnectionState
    @Published public private(set) var latencyMs: Int?
    @Published public private(set) var statusBadgeText: String
    @Published public var isFocused: Bool = false
    @Published public var isMaximized: Bool = false

    public var isConnected: Bool { !isRemote || connectionState == .connected }
    public var isDimmed: Bool { isRemote && connectionState != .connected }

    public init(
        localDeviceId: String = PaneWorkspaceEngine.localDeviceId,
        displayName: String,
        dashboard: DashboardViewModel,
        processProvider: ProcessTelemetryProviding
    ) {
        self.deviceId = localDeviceId
        self.isRemote = false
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
        intervalProvider: @escaping () -> Int
    ) {
        self.deviceId = device.deviceId
        self.isRemote = true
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
        restoreSavedLayout: Bool = true
    ) {
        self.localDashboard = localDashboard
        self.settingsStore = settingsStore
        self.credentialStore = credentialStore
        self.discoveryService = discoveryService
        self.clientFactory = clientFactory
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

        if item.kind == .savedRemote, let saved = item.savedDevice,
           let token = credentialStore.getToken(deviceId: saved.deviceId), !token.isEmpty {
            openOrFocusRemoteDevice(saved, invertAxis: invertAxis)
            isDeviceSelectorOpen = false
            return
        }

        deviceSelector.isProbingOrPairing = true
        deviceSelector.pairingError = ""
        do {
            let probeClient = clientFactory.createClient()
            let probe = try await probeClient.probeCertificate(host: item.host, port: item.port)
            deviceSelector.beginPairingStep(
                host: item.host,
                port: item.port,
                displayName: item.discoveredAgent?.displayName ?? item.host,
                osKind: item.discoveredAgent?.osKind ?? "remote",
                fingerprintSha256: probe.certificateFingerprintSha256,
                invertAxis: invertAxis
            )
        } catch {
            deviceSelector.isProbingOrPairing = false
            deviceSelector.pairingError = "Could not reach \(item.host):\(item.port): \(error.localizedDescription)"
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
            let saved = SavedRemoteDevice(
                deviceId: canonicalId,
                displayName: manifest.hostname.isEmpty ? deviceSelector.pairingHost : manifest.hostname,
                host: deviceSelector.pairingHost,
                port: deviceSelector.pairingPort,
                certificateFingerprintSha256: deviceSelector.pairingFingerprintSha256,
                osKind: manifest.osKind
            )
            upsertSavedRemoteDevice(saved)
            credentialStore.saveToken(deviceId: canonicalId, token: token)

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
            intervalProvider: { [weak self] in self?.samplingIntervalMs ?? AppSettings.defaultIntervalMs }
        )
        panesByDeviceId[device.deviceId] = pane
        pane.startRemoteSession()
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
        deviceSelector.updateInventory(
            savedDevices: localDashboard.settings.savedRemoteDevices,
            discoveredAgents: discoveryService.discoveredAgents,
            openDeviceIds: openIds,
            connectedDeviceIds: connectedIds
        )
    }

    private func persistWorkspaceLayout() {
        localDashboard.settings.workspaceLayout = workspaceState.deepClone()
        settingsStore.save(localDashboard.settings)
    }
}
