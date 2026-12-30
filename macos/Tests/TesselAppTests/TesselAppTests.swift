import Foundation
import XCTest
@testable import TesselAppKit
@testable import TesselCore

/// Automated tests for macOS ViewModels, SettingsStore atomic persistence, shared mock snapshots,
/// and defensive unprivileged live telemetry provider smoke execution.
final class TesselAppTests: XCTestCase {
    private final class InMemorySettingsStore: SettingsStoring {
        var current: AppSettings
        var saveCount = 0

        init(initial: AppSettings = AppSettings()) {
            self.current = initial
        }

        func load() -> AppSettings { current }
        func save(_ settings: AppSettings) {
            saveCount += 1
            current = settings
        }
    }

    private static func sharedMockURL(_ fileName: String) throws -> URL {
        var dir = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        for _ in 0..<8 {
            let target = dir.appendingPathComponent("shared/mock-snapshots/\(fileName)")
            if FileManager.default.fileExists(atPath: target.path) {
                return target
            }
            dir = dir.deletingLastPathComponent()
        }
        throw NSError(domain: "TesselAppTests", code: 1, userInfo: [NSLocalizedDescriptionKey: "Missing mock snapshot \(fileName)"])
    }

    @MainActor
    func testDashboardViewModelRendersAllSharedMockSnapshots() async throws {
        let cases: [(String, Int, String)] = [
            ("nominal-desktop.json", 6, "128.4 W"),
            ("peak-npu-load.json", 7, "Shared (APU)"),
            ("missing-sensors.json", 6, "—"),
            ("apple-silicon-unified.json", 7, "14.6 W")
        ]

        for (fileName, expectedTileCount, expectedGpuPower) in cases {
            let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL(fileName))
            let settings = InMemorySettingsStore()
            let vm = DashboardViewModel(
                telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
                processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
                settingsStore: settings,
                autoStartPolling: false
            )

            await vm.sampleOnce()

            XCTAssertEqual(vm.hasNpu, expectedTileCount == 7, fileName)
            XCTAssertEqual(vm.currentPackingPlan.placements.count, expectedTileCount, fileName)
            XCTAssertEqual(vm.gpuPowerText, expectedGpuPower, fileName)
        }
    }

    @MainActor
    func testDashboardViewModelCadenceAlwaysOnTopAndProcessModalWorkflow() async throws {
        let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL("nominal-desktop.json"))
        let settings = InMemorySettingsStore()
        let vm = DashboardViewModel(
            telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
            settingsStore: settings,
            autoStartPolling: false
        )

        await vm.sampleOnce()

        // Toggle Always-on-Top
        XCTAssertFalse(vm.alwaysOnTop)
        vm.toggleAlwaysOnTop()
        XCTAssertTrue(vm.alwaysOnTop)
        XCTAssertTrue(settings.current.alwaysOnTop)

        // Switch sampling cadence 1s -> 0.5s -> 2s
        vm.setSamplingInterval(500)
        XCTAssertEqual(vm.samplingIntervalMs, 500)
        XCTAssertEqual(vm.historyStore.capacity, 120)
        vm.setSamplingInterval(2000)
        XCTAssertEqual(vm.samplingIntervalMs, 2000)
        XCTAssertEqual(vm.historyStore.capacity, 30)

        // Switch Physical <-> Logical cores
        XCTAssertEqual(vm.coreTiles.count, 12)
        vm.setCoreDisplayMode(.logical)
        XCTAssertEqual(vm.coreTiles.count, 24)

        // Open Process Picker (default Name sort), cycle sort, search, inspect detail, close
        await vm.openProcessPicker()
        XCTAssertTrue(vm.isPickerOpen)
        XCTAssertEqual(vm.processPicker.sortColumn, .name)
        XCTAssertEqual(vm.processPicker.filteredProcesses.map(\.name), ["Chrome", "Code", "dotnet"])

        vm.processPicker.cycleSortRight()
        XCTAssertEqual(vm.processPicker.sortColumn, .cpu)
        XCTAssertEqual(vm.processPicker.filteredProcesses.first?.name, "dotnet")

        vm.processPicker.searchQuery = "code"
        XCTAssertEqual(vm.processPicker.filteredProcesses.count, 1)
        let pid = vm.processPicker.filteredProcesses[0].pid

        await vm.openProcessDetail(pid: pid)
        XCTAssertFalse(vm.isPickerOpen)
        XCTAssertTrue(vm.isDetailOpen)
        XCTAssertEqual(vm.processDetail.name, "Code")
        XCTAssertEqual(vm.processDetail.statusText, "RUNNING")

        // Inspecting an exited PID marks status EXITED cleanly
        await vm.openProcessDetail(pid: 999_999)
        XCTAssertEqual(vm.processDetail.statusText, "EXITED")

        vm.closeActiveModal()
        XCTAssertFalse(vm.isAnyModalOpen)
    }

    func testSettingsStoreAtomicSaveLoadClampAndCorruptRecovery() throws {
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("tessel-settings-test-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let settingsURL = tempDir.appendingPathComponent("settings.json")
        let store = SettingsStore(
            fileURL: settingsURL,
            virtualScreenBoundsProvider: { WindowBounds(left: 0, top: 0, width: 1440, height: 900) }
        )

        // Missing file returns defaults
        let initial = store.load()
        XCTAssertEqual(initial.samplingIntervalMs, 1000)
        XCTAssertFalse(initial.alwaysOnTop)

        // Save out-of-bounds values and confirm clamping on reload
        store.save(AppSettings(
            windowLeft: 5000,
            windowTop: -300,
            windowWidth: 900,
            windowHeight: 700,
            alwaysOnTop: true,
            samplingIntervalMs: 500,
            coreDisplayMode: .logical
        ))
        let reloaded = store.load()
        XCTAssertTrue(reloaded.alwaysOnTop)
        XCTAssertEqual(reloaded.samplingIntervalMs, 500)
        XCTAssertEqual(reloaded.coreDisplayMode, .logical)
        XCTAssertLessThanOrEqual(reloaded.windowLeft ?? 9999, 1440 - 80)
        XCTAssertGreaterThanOrEqual(reloaded.windowTop ?? -1, 0)

        // Corrupt JSON recovers safely to defaults without throwing
        try "{ not valid json".write(to: settingsURL, atomically: true, encoding: .utf8)
        let recovered = store.load()
        XCTAssertEqual(recovered.samplingIntervalMs, 1000)
        XCTAssertFalse(recovered.alwaysOnTop)
    }

    func testUnprivilegedLiveTelemetryAndProcessProvidersSmoke() async throws {
        let hwProvider = MacOsTelemetryProvider()
        try await Task.sleep(nanoseconds: 120_000_000)
        let snapshot = try await hwProvider.sample()

        XCTAssertFalse(snapshot.cpu.name.isEmpty)
        XCTAssertGreaterThanOrEqual(snapshot.cpu.physicalCoreCount, 1)
        XCTAssertGreaterThanOrEqual(snapshot.cpu.logicalThreads.count, 1)
        XCTAssertGreaterThan(snapshot.memory.totalGB, 0.0)
        XCTAssertGreaterThanOrEqual(snapshot.uptimeSeconds, 0.0)

        let procProvider = MacOsProcessTelemetryProvider()
        let procs = try await procProvider.sampleProcesses()
        XCTAssertFalse(procs.isEmpty)

        // Current test process should always be visible with valid metrics
        let myPid = Int(ProcessInfo.processInfo.processIdentifier)
        let selfSnap = try await procProvider.sampleSingleProcess(pid: myPid, lastKnown: nil)
        XCTAssertNotNil(selfSnap)
        XCTAssertEqual(selfSnap?.pid, myPid)
        XCTAssertEqual(selfSnap?.isExited, false)

        // Non-existent PID transitions cleanly to EXITED
        let ghost = ProcessMetricsSnapshot(
            pid: 999_999, parentPid: 1, name: "ghost", cpuPercent: 1.0,
            workingSetBytes: 1024, privateBytes: 1024, diskBytesPerSec: 0,
            gpuPercent: nil, threadCount: 1, handleCount: 1, uptimeSeconds: 10
        )
        let exited = try await procProvider.sampleSingleProcess(pid: 999_999, lastKnown: ghost)
        XCTAssertEqual(exited?.isExited, true)
    }

    private final class StubDiscovery: DeviceDiscoveryProviding {
        var discoveredAgents: [DiscoveredAgent] = []
        var discoveredLanHosts: [DiscoveredLanHost] = []
        var onDiscoveredAgentsChanged: (([DiscoveredAgent]) -> Void)?
        func start() {}
        func stop() {}
        func publish(_ agents: [DiscoveredAgent]) {
            discoveredAgents = agents
            onDiscoveredAgentsChanged?(agents)
        }
        func publishLanHosts(_ hosts: [DiscoveredLanHost]) {
            discoveredLanHosts = hosts
            onDiscoveredAgentsChanged?(discoveredAgents)
        }
    }

    private final class StubDeployer: RemoteAgentDeployerServing, @unchecked Sendable {
        var requests: [RemoteDeployRequest] = []
        func deployViaSsh(request: RemoteDeployRequest, onProgress: (@Sendable (String) -> Void)?) async -> RemoteDeployResult {
            requests.append(request)
            onProgress?("Deploying to \(request.host)...")
            return RemoteDeployResult(
                success: true,
                summary: "Deployed",
                status: ParsedAgentStatus(
                    hostname: request.host,
                    agentId: "linux-ssh01",
                    port: request.agentPort,
                    fingerprintSha256: Array(repeating: "CC", count: 32).joined(separator: ":"),
                    token: "TESL-SSH1-2222-3333-4444"
                ),
                rawOutput: "ok"
            )
        }
    }

    private final class StubRemoteClient: RemoteAgentClientProtocol {
        var state: RemoteConnectionState = .disconnected
        var manifest: ServerManifestMessage?
        var latencyMs: Int?
        var lastError: String?
        var subscribeAllCount = 0
        var subscribeSingleCount = 0
        var unsubscribeCount = 0

        var onStateChanged: ((RemoteConnectionState) -> Void)?
        var onManifestReceived: ((ServerManifestMessage) -> Void)?
        var onTelemetryReceived: ((SystemTelemetrySnapshot) -> Void)?
        var onProcessListReceived: (([ProcessMetricsSnapshot]) -> Void)?
        var onSingleProcessReceived: ((ProcessMetricsSnapshot?) -> Void)?
        var onLatencyUpdated: ((Int?) -> Void)?

        func probeCertificate(host: String, port: Int) async throws -> TlsProbeResult {
            TlsProbeResult(host: host, port: port, certificateFingerprintSha256: Array(repeating: "AA", count: 32).joined(separator: ":"))
        }

        func connect(device: SavedRemoteDevice, token: String, intervalMs: Int) async throws -> ServerManifestMessage {
            let m = ServerManifestMessage(
                protocolVersion: 1, agentId: "nas-01", hostname: "homelab-nas", osKind: "linux",
                osVersion: "Ubuntu 24.04", arch: "x86_64", agentVersion: "1.0.0", cpuName: "AMD EPYC",
                physicalCoreCount: 4, logicalThreadCount: 8,
                physicalCoreLabels: ["C0", "C1", "C2", "C3"],
                logicalThreadLabels: ["T0", "T1", "T2", "T3", "T4", "T5", "T6", "T7"],
                gpuName: "GPU", gpuVramTotalMB: nil, memoryTotalGB: 64.0,
                driveNames: ["nvme0"], fanNames: [], npuName: nil,
                hasBattery: false, isElevated: false, hasHardwareSensors: true
            )
            manifest = m
            state = .connected
            onStateChanged?(.connected)
            onManifestReceived?(m)
            latencyMs = 2
            onLatencyUpdated?(2)
            return m
        }

        func setCadence(intervalMs: Int) async throws {}
        func subscribeProcesses(mode: ProcessSubscriptionMode, pid: Int?) async throws {
            if mode == .all {
                subscribeAllCount += 1
                onProcessListReceived?([ProcessMetricsSnapshot(
                    pid: 777, parentPid: 1, name: "remote-nginx", cpuPercent: 14.2,
                    workingSetBytes: 64_000_000, privateBytes: 32_000_000, diskBytesPerSec: 0,
                    gpuPercent: nil, threadCount: 4, handleCount: 24, uptimeSeconds: 1800
                )])
            } else {
                subscribeSingleCount += 1
                onSingleProcessReceived?(ProcessMetricsSnapshot(
                    pid: pid ?? 777, parentPid: 1, name: "remote-nginx", cpuPercent: 14.2,
                    workingSetBytes: 64_000_000, privateBytes: 32_000_000, diskBytesPerSec: 0,
                    gpuPercent: nil, threadCount: 4, handleCount: 24, uptimeSeconds: 1800
                ))
            }
        }
        func unsubscribeProcesses() async throws { unsubscribeCount += 1 }
        func disconnect() async {
            state = .disconnected
            onStateChanged?(.disconnected)
        }
    }

    private final class StubFactory: RemoteAgentClientFactory {
        var created: [StubRemoteClient] = []
        func createClient() -> RemoteAgentClientProtocol {
            let c = StubRemoteClient()
            created.append(c)
            return c
        }
    }

    @MainActor
    func testWorkspaceViewModelMultiPanePairingShortcutsAndPersistence() async throws {
        let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL("nominal-desktop.json"))
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("tessel-mac-ws-test-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let settingsURL = tempDir.appendingPathComponent("settings.json")
        let settingsStore = SettingsStore(
            fileURL: settingsURL,
            virtualScreenBoundsProvider: { WindowBounds(left: 0, top: 0, width: 1440, height: 900) }
        )
        let creds = InMemoryCredentialStore()
        let discovery = StubDiscovery()
        let factory = StubFactory()

        let localDash = DashboardViewModel(
            telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
            settingsStore: settingsStore,
            autoStartPolling: false
        )
        await localDash.sampleOnce()

        let workspace = WorkspaceViewModel(
            localDashboard: localDash,
            settingsStore: settingsStore,
            credentialStore: creds,
            discoveryService: discovery,
            clientFactory: factory,
            startDiscovery: false,
            restoreSavedLayout: false
        )

        // Single-local-pane visual invariance
        XCTAssertFalse(workspace.showPaneHeaders)
        XCTAssertTrue(workspace.isSingleLocalPane)

        // Open Cmd+N Device Selector, discover agent, inline TOFU pair
        discovery.publish([DiscoveredAgent(agentId: "nas-01", displayName: "homelab-nas", host: "192.168.1.50", port: 7483, osKind: "linux", fingerprintPrefix: "AABB")])
        workspace.openDeviceSelector()
        XCTAssertTrue(workspace.isDeviceSelectorOpen)
        let nas = try XCTUnwrap(workspace.deviceSelector.filteredItems.first(where: { $0.displayName == "homelab-nas" }))
        await workspace.activateDeviceSelectorItem(nas)
        XCTAssertTrue(workspace.deviceSelector.isPairingMode)

        workspace.deviceSelector.pairingTokenInput = "TESL-MAC-SECRET"
        let ok = await workspace.confirmInlinePairing()
        XCTAssertTrue(ok)
        XCTAssertTrue(workspace.showPaneHeaders)
        XCTAssertEqual(workspace.focusedPane.deviceId, "remote:nas-01")

        // Wait briefly for remote pane background connect
        try await Task.sleep(nanoseconds: 80_000_000)
        let remoteClient = try XCTUnwrap(factory.created.last)
        XCTAssertEqual(remoteClient.state, .connected)

        // Focused remote pane Cmd+P subscribes on demand and shows remote device badge
        await workspace.openProcessPicker()
        XCTAssertEqual(workspace.processPicker.targetDeviceBadgeText, "PROCESSES · homelab-nas")
        XCTAssertEqual(workspace.processPicker.filteredProcesses.first?.name, "remote-nginx")
        workspace.closeActiveModal()
        try await Task.sleep(nanoseconds: 30_000_000)
        XCTAssertGreaterThanOrEqual(remoteClient.unsubscribeCount, 1)

        // Structural move, resize, maximize, unmaximize via direction, persistence check (zero plaintext tokens!)
        workspace.moveFocusedPane(.up)
        XCTAssertEqual(workspace.workspaceState.root.axis, .vertical)
        workspace.resizeFocusedPane(deltaRatio: 0.05)
        XCTAssertEqual(workspace.workspaceState.root.ratio, 0.55, accuracy: 1e-4)

        workspace.toggleMaximizeFocusedPane()
        XCTAssertNotNil(workspace.workspaceState.maximizedPaneId)
        workspace.focusDirection(.down)
        XCTAssertNil(workspace.workspaceState.maximizedPaneId)
        XCTAssertEqual(workspace.focusedPane.deviceId, PaneWorkspaceEngine.localDeviceId)

        let rawSettings = try String(contentsOf: settingsURL, encoding: .utf8)
        XCTAssertFalse(rawSettings.contains("TESL-MAC-SECRET"))
        let reloaded = settingsStore.load()
        XCTAssertEqual(reloaded.savedRemoteDevices.count, 1)
        XCTAssertNotNil(reloaded.workspaceLayout)

        // Close Local -> lone remote keeps header -> Close lone remote falls back to Local without header
        workspace.closeFocusedPane()
        XCTAssertEqual(workspace.focusedPane.deviceId, "remote:nas-01")
        XCTAssertTrue(workspace.showPaneHeaders)
        workspace.closeFocusedPane()
        XCTAssertEqual(workspace.focusedPane.deviceId, PaneWorkspaceEngine.localDeviceId)
        XCTAssertFalse(workspace.showPaneHeaders)

        workspace.stopAll()
    }

    func testMacAgentServerAndClientTlsLoopback() async throws {
        let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL("nominal-desktop.json"))
        let tempDir = FileManager.default.temporaryDirectory
            .appendingPathComponent("tessel-mac-tls-loopback-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        let id1 = try MacAgentIdentity.loadOrCreate(configDir: tempDir)
        let id2 = try MacAgentIdentity.loadOrCreate(configDir: tempDir)
        XCTAssertEqual(id1.agentId, id2.agentId)
        XCTAssertEqual(id1.token, id2.token)
        XCTAssertEqual(id1.fingerprintSha256, id2.fingerprintSha256)

        let server = MacAgentServer(
            identity: id1,
            telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes)
        )
        let port = try await server.start(port: 0, advertiseBonjour: false)
        defer { server.stop() }

        let client = MacRemoteAgentClient()
        let probe = try await client.probeCertificate(host: "127.0.0.1", port: Int(port))
        XCTAssertEqual(probe.certificateFingerprintSha256, id1.fingerprintSha256)

        // Pin mismatch rejects BEFORE authenticating
        let badPinDevice = SavedRemoteDevice(
            deviceId: "remote:\(id1.agentId)",
            displayName: "loopback",
            host: "127.0.0.1",
            port: Int(port),
            certificateFingerprintSha256: Array(repeating: "00", count: 32).joined(separator: ":")
        )
        do {
            _ = try await client.connect(device: badPinDevice, token: id1.token, intervalMs: 500)
            XCTFail("Expected pin mismatch failure")
        } catch {
            XCTAssertEqual(client.state, .certificateMismatch)
        }

        // Valid pin + valid token receives ServerManifest and live TelemetryTick
        let goodDevice = SavedRemoteDevice(
            deviceId: "remote:\(id1.agentId)",
            displayName: "loopback",
            host: "127.0.0.1",
            port: Int(port),
            certificateFingerprintSha256: probe.certificateFingerprintSha256
        )
        final class SyncFlag: @unchecked Sendable {
            private let lock = NSLock()
            private var done = false
            func trySet() -> Bool {
                lock.lock(); defer { lock.unlock() }
                if done { return false }
                done = true
                return true
            }
        }

        let tickExpectation = expectation(description: "Received TelemetryTick over TLS 1.3")
        let fulfilled = SyncFlag()
        client.onTelemetryReceived = { snap in
            if !snap.cpu.name.isEmpty && fulfilled.trySet() {
                tickExpectation.fulfill()
            }
        }

        let manifest = try await client.connect(device: goodDevice, token: id1.token, intervalMs: 500)
        XCTAssertEqual(manifest.agentId, id1.agentId)
        XCTAssertEqual(client.state, .connected)

        await fulfillment(of: [tickExpectation], timeout: 5.0)
        await client.disconnect()
    }

    @MainActor
    func testTitlebarMiniStripAndDynamicActionVisibilityAcrossWidths() async throws {
        let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL("nominal-desktop.json"))
        let settings = InMemorySettingsStore(initial: AppSettings(windowWidth: 1200, windowHeight: 760))
        let localDash = DashboardViewModel(
            telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
            settingsStore: settings,
            autoStartPolling: false
        )
        await localDash.sampleOnce()

        let workspace = WorkspaceViewModel(
            localDashboard: localDash,
            settingsStore: settings,
            credentialStore: InMemoryCredentialStore(),
            discoveryService: StubDiscovery(),
            clientFactory: StubFactory(),
            startDiscovery: false,
            restoreSavedLayout: false
        )

        // Wide, narrow non-MiniStrip, and MiniStrip widths toggle isWindowMiniStrip cleanly
        workspace.updateWindowViewportSize(width: 800, height: 720)
        XCTAssertFalse(workspace.isWindowMiniStrip)
        XCTAssertTrue(LayoutModeResolver.shouldShowTitlebarActions(isWindowMiniStrip: workspace.isWindowMiniStrip, availableWidth: 420, requiredWidth: 200))

        workspace.updateWindowViewportSize(width: 440, height: 720)
        XCTAssertFalse(workspace.isWindowMiniStrip)
        XCTAssertFalse(LayoutModeResolver.shouldShowTitlebarActions(isWindowMiniStrip: workspace.isWindowMiniStrip, availableWidth: 140, requiredWidth: 200))

        workspace.updateWindowViewportSize(width: 320, height: 720)
        XCTAssertTrue(workspace.isWindowMiniStrip)
        XCTAssertFalse(LayoutModeResolver.shouldShowTitlebarActions(isWindowMiniStrip: workspace.isWindowMiniStrip, availableWidth: 240, requiredWidth: 200))

        // Keyboard-driven modals remain usable regardless of narrow titlebar state
        workspace.openDeviceSelector()
        XCTAssertTrue(workspace.isDeviceSelectorOpen)
        workspace.closeActiveModal()
        XCTAssertFalse(workspace.isDeviceSelectorOpen)

        await workspace.openProcessPicker()
        XCTAssertTrue(workspace.isPickerOpen)
        workspace.closeActiveModal()
        XCTAssertFalse(workspace.isPickerOpen)

        // Verify MainWindowView constructs cleanly with dynamic titlebar layout
        _ = MainWindowView(workspace: workspace)
        workspace.stopAll()
    }

    @MainActor
    func testDeviceManagementForgetRepairAndSshDeployWorkflow() async throws {
        let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL("nominal-desktop.json"))
        let settings = InMemorySettingsStore(initial: AppSettings(windowWidth: 1200, windowHeight: 800))
        let creds = InMemoryCredentialStore()
        let discovery = StubDiscovery()
        let factory = StubFactory()
        let deployer = StubDeployer()

        let localDash = DashboardViewModel(
            telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
            settingsStore: settings,
            autoStartPolling: false
        )
        await localDash.sampleOnce()

        let workspace = WorkspaceViewModel(
            localDashboard: localDash,
            settingsStore: settings,
            credentialStore: creds,
            discoveryService: discovery,
            clientFactory: factory,
            startDiscovery: false,
            restoreSavedLayout: false,
            deployerService: deployer,
            appVersion: "1.2.0"
        )

        // 1. Discovered _ssh._tcp LAN host -> SSH install & auto-pair
        discovery.publishLanHosts([DiscoveredLanHost(hostname: "rpi-cluster", host: "192.168.1.90", sshPort: 22, osHint: "SSH")])
        workspace.openDeviceSelector()
        let sshItem = try XCTUnwrap(workspace.deviceSelector.filteredItems.first(where: { $0.kind == .discoveredLanSsh }))
        XCTAssertEqual(sshItem.statusBadge, "INSTALL")

        await workspace.activateDeviceSelectorItem(sshItem)
        XCTAssertTrue(workspace.deviceSelector.isDeployMode)
        workspace.deviceSelector.deployUsername = "pi-admin"
        workspace.deviceSelector.deploySshPortText = "2222"
        let deployed = await workspace.confirmSshDeploy()
        XCTAssertTrue(deployed)
        XCTAssertEqual(deployer.requests.count, 1)
        XCTAssertEqual(creds.getToken(deviceId: "remote:linux-ssh01"), "TESL-SSH1-2222-3333-4444")
        XCTAssertEqual(workspace.focusedPane.deviceId, "remote:linux-ssh01")

        let persisted = try XCTUnwrap(localDash.settings.savedRemoteDevices.first(where: { $0.deviceId == "remote:linux-ssh01" }))
        XCTAssertEqual(persisted.sshUsername, "pi-admin")
        XCTAssertEqual(persisted.sshPort, 2222)

        // 2. Older agent manifest ("1.0.0" < "1.2.0") flags update available and pre-fills saved SSH metadata
        try await Task.sleep(nanoseconds: 80_000_000)
        let remotePane = try XCTUnwrap(workspace.pane(forDeviceId: "remote:linux-ssh01"))
        XCTAssertTrue(remotePane.isUpdateAvailable)

        workspace.openSshUpdateForDevice("remote:linux-ssh01")
        XCTAssertTrue(workspace.deviceSelector.isDeployMode)
        XCTAssertTrue(workspace.deviceSelector.deployIsUpdate)
        XCTAssertEqual(workspace.deviceSelector.deployUsername, "pi-admin")
        XCTAssertEqual(workspace.deviceSelector.deploySshPortText, "2222")
        workspace.closeActiveModal()
        XCTAssertFalse(workspace.deviceSelector.isDeployMode)

        // 3. Inline two-step Forget confirmation ("✕" -> "Sure?") before deleting saved device
        XCTAssertFalse(workspace.deviceSelector.requestOrConfirmForget("remote:linux-ssh01"))
        let armedRow = try XCTUnwrap(workspace.deviceSelector.filteredItems.first(where: { $0.deviceId == "remote:linux-ssh01" }))
        XCTAssertTrue(armedRow.isPendingForget)
        XCTAssertEqual(armedRow.forgetButtonText, "Sure?")
        XCTAssertTrue(workspace.deviceSelector.requestOrConfirmForget("remote:linux-ssh01"))

        workspace.forgetSavedRemoteDevice("remote:linux-ssh01")
        XCTAssertNil(creds.getToken(deviceId: "remote:linux-ssh01"))
        XCTAssertFalse(localDash.settings.savedRemoteDevices.contains(where: { $0.deviceId == "remote:linux-ssh01" }))

        workspace.stopAll()
    }

    @MainActor
    func testCommandPaletteSettingsThemesShortcutsNotificationsAndUpdater() async throws {
        defer {
            ThemeManager.shared.apply(themeId: .obsidianDark, accentId: .cyan, uiScale: .standard, showSparklineFill: true)
        }

        final class RecordingNotifications: NotificationProviding {
            var sent: [AppNotification] = []
            func send(_ notification: AppNotification) { sent.append(notification) }
        }
        final class RecordingStartup: StartupRegistrationProviding {
            var isSupported: Bool { true }
            var enabled = false
            func isEnabled() -> Bool { enabled }
            func setEnabled(_ enabled: Bool) -> Result<Void, Error> { self.enabled = enabled; return .success(()) }
        }
        @MainActor
        final class RecordingTray: TrayIconProviding {
            var isVisible = false
            var onShowWindow: (() -> Void)?
            var onCommandPalette: (() -> Void)?
            var onSettings: (() -> Void)?
            var onToggleAlwaysOnTop: (() -> Void)?
            var onRestart: (() -> Void)?
            var onQuit: (() -> Void)?
            func setVisible(_ visible: Bool) { isVisible = visible }
            func updateAlwaysOnTopState(_ alwaysOnTop: Bool) {}
        }
        final class RecordingLifecycle: AppLifecycleProviding {
            var restartCount = 0
            var lastClipboard = ""
            func restartApplication() { restartCount += 1 }
            func quitApplication() {}
            func openFolderInFileManager(path: String) {}
            func openUrlInBrowser(_ url: String) {}
            func copyTextToClipboard(_ text: String) { lastClipboard = text }
        }

        let tempDir = FileManager.default.temporaryDirectory.appendingPathComponent("tessel-mac-settings-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: tempDir, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: tempDir) }

        // 1. Legacy minimal settings.json loads cleanly with new defaults
        let legacyURL = tempDir.appendingPathComponent("settings.json")
        let legacyJSON = """
        { "windowWidth": 1100, "windowHeight": 700, "alwaysOnTop": true, "samplingIntervalMs": 500, "coreDisplayMode": "Logical" }
        """
        try legacyJSON.data(using: .utf8)!.write(to: legacyURL)
        let store = SettingsStore(fileURL: legacyURL)
        let loaded = store.load()
        XCTAssertTrue(loaded.alwaysOnTop)
        XCTAssertEqual(loaded.samplingIntervalMs, 500)
        XCTAssertEqual(loaded.coreDisplayMode, .logical)
        XCTAssertEqual(loaded.themeId, .obsidianDark)
        XCTAssertEqual(loaded.historyWindowSeconds, 60)

        // 2. Command Palette + 6-tab Settings live-apply
        let hotFixtureURL = try XCTUnwrap(MockSnapshotLoader.resolveFixtureURL(nameOrPath: "peak-npu-load"))
        let hotFixture = try MockSnapshotLoader.load(from: hotFixtureURL)
        let notifications = RecordingNotifications()
        let startup = RecordingStartup()
        let tray = RecordingTray()
        let lifecycle = RecordingLifecycle()

        let localDash = DashboardViewModel(
            telemetryProvider: StaticMockTelemetryProvider(snapshot: hotFixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: hotFixture.processes),
            settingsStore: store,
            autoStartPolling: false
        )
        let workspace = WorkspaceViewModel(
            localDashboard: localDash,
            settingsStore: store,
            credentialStore: InMemoryCredentialStore(),
            discoveryService: NullDeviceDiscoveryService(),
            clientFactory: DefaultMacRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: false,
            notificationService: notifications,
            startupService: startup,
            trayIconService: tray,
            lifecycleService: lifecycle,
            settingsFilePath: legacyURL.path
        )

        workspace.openCommandPalette()
        XCTAssertTrue(workspace.isCommandPaletteOpen)
        workspace.commandPalette.searchText = "noti"
        XCTAssertEqual(workspace.commandPalette.selectedItem?.id, CommandIds.settingsNotifications)
        await workspace.executeCommand(CommandIds.settingsNotifications, recordMru: true)
        XCTAssertTrue(workspace.isSettingsOpen)
        XCTAssertEqual(workspace.settingsModal.activeTab, .notifications)
        XCTAssertEqual(workspace.localDashboard.settings.recentCommandIds.first, CommandIds.settingsNotifications)

        // Appearance live switch
        workspace.settingsModal.setTheme(.daylightLight)
        workspace.settingsModal.setAccent(.emerald)
        workspace.settingsModal.setShowSparklineFill(false)
        XCTAssertEqual(ThemeManager.shared.palette.themeId, .daylightLight)
        XCTAssertEqual(ThemeManager.shared.palette.accentId, .emerald)
        XCTAssertFalse(ObsidianTheme.showSparklineFill)

        // General startup + tray
        workspace.settingsModal.setLaunchOnStartup(true)
        workspace.settingsModal.setMinimizeToTray(true)
        XCTAssertTrue(startup.enabled)
        XCTAssertTrue(tray.isVisible)

        // Telemetry units, history window, and >=1 core tile visibility guard
        workspace.settingsModal.setTemperatureUnit(.fahrenheit)
        workspace.settingsModal.setNetworkUnit(.bytesPerSecond)
        workspace.settingsModal.setHistoryWindow(120)
        XCTAssertEqual(localDash.historyStore.historyWindowSeconds, 120)
        workspace.settingsModal.setTileVisible(.storage, visible: false)
        XCTAssertFalse(localDash.visibleTiles.contains(.storage))
        for t in [DashboardTileId.gpu, .memory, .thermalsPower, .network, .cpu] {
            workspace.settingsModal.setTileVisible(t, visible: false)
        }
        XCTAssertFalse(workspace.settingsModal.tileGuardMessage.isEmpty)
        XCTAssertGreaterThanOrEqual(localDash.visibleTiles.count, 1)

        // Notifications thermal trigger + cooldown
        workspace.settingsModal.setNotificationsEnabled(true)
        workspace.settingsModal.setNotifyOnThermalAlert(true)
        workspace.settingsModal.setThermalAlertTempC(60.0)
        await localDash.sampleOnce()
        await localDash.sampleOnce()
        XCTAssertEqual(notifications.sent.count, 1)
        XCTAssertEqual(notifications.sent[0].category, .thermal)

        // Shortcuts conflict rejection + valid remap + reset
        workspace.settingsModal.beginRecording(CommandIds.openSettings)
        XCTAssertFalse(workspace.settingsModal.tryApplyRecordedChord(ShortcutChord.parse("Primary+P")!))
        XCTAssertFalse(workspace.settingsModal.shortcutConflictWarning.isEmpty)
        XCTAssertTrue(workspace.settingsModal.tryApplyRecordedChord(ShortcutChord.parse("Primary+Shift+K")!))
        XCTAssertEqual(workspace.settingsShortcutText, "⌘⇧K")
        workspace.settingsModal.resetAllShortcuts()
        XCTAssertEqual(workspace.settingsShortcutText, "⌘,")

        await workspace.executeCommand(CommandIds.copySnapshot)
        XCTAssertTrue(lifecycle.lastClipboard.contains("CPU:"))
        await workspace.executeCommand(CommandIds.restartApp)
        XCTAssertEqual(lifecycle.restartCount, 1)

        // 3. GitHub Release updater SHA-256 strict verification (positive match + mismatch rejection)
        let payload = Data("mock-tessel-dmg-bytes".utf8)
        let goodSha = "5661cf99b83b00804dfc99c931c67838ebcf3f9b2524e05239599814fd494160"
        let assetName = "Tessel-v0.9.0-macOS-arm64.dmg"
        let assetUrl = "https://github.com/romand001/tessel/releases/download/v0.9.0/\(assetName)"
        let sumsUrl = "https://github.com/romand001/tessel/releases/download/v0.9.0/SHA256SUMS.txt"
        let updateInfo = ReleaseUpdateInfo(
            currentVersion: "0.2.0", latestVersion: "0.9.0", tagName: "v0.9.0",
            isUpdateAvailable: true, isPrerelease: false, releaseNotes: "Notes",
            releasePageUrl: "https://github.com/romand001/tessel/releases/tag/v0.9.0",
            assetName: assetName, assetDownloadUrl: assetUrl, checksumsDownloadUrl: sumsUrl
        )

        var goodLaunchedURL: URL?
        let goodUpdater = MacGitHubReleaseUpdateService(
            dataLoader: { req in
                let url = req.url?.absoluteString ?? ""
                let resp = HTTPURLResponse(url: req.url!, statusCode: 200, httpVersion: nil, headerFields: nil)!
                if url == sumsUrl {
                    return (Data("\(goodSha)  \(assetName)\n".utf8), resp)
                }
                return (payload, resp)
            },
            launchFile: { url in goodLaunchedURL = url; return true }
        )
        let okResult = await goodUpdater.downloadVerifyAndLaunch(updateInfo: updateInfo) { _ in }
        XCTAssertTrue(okResult.succeeded)
        XCTAssertNotNil(goodLaunchedURL)
        if let path = goodLaunchedURL { try? FileManager.default.removeItem(at: path) }

        var badLaunched = false
        let badUpdater = MacGitHubReleaseUpdateService(
            dataLoader: { req in
                let url = req.url?.absoluteString ?? ""
                let resp = HTTPURLResponse(url: req.url!, statusCode: 200, httpVersion: nil, headerFields: nil)!
                if url == sumsUrl {
                    return (Data("\(String(repeating: "0", count: 64))  \(assetName)\n".utf8), resp)
                }
                return (payload, resp)
            },
            launchFile: { _ in badLaunched = true; return true }
        )
        let failResult = await badUpdater.downloadVerifyAndLaunch(updateInfo: updateInfo) { _ in }
        XCTAssertFalse(failResult.succeeded)
        XCTAssertFalse(badLaunched)
        XCTAssertTrue(failResult.message.contains("SHA-256"))

        // Verify modern Obsidian Settings modal & custom toggle styles construct cleanly
        _ = SettingsModal(viewModel: workspace.settingsModal, onClose: {})
        _ = ObsidianToggleSwitchStyle()
        _ = ObsidianToggleChipStyle()

        workspace.stopAll()
    }

    @MainActor
    func testLayeredNetworkDiscoveryAndScanLanWorkflow() async throws {
        final class RecordingDiscovery: DeviceDiscoveryProviding {
            var discoveredAgents: [DiscoveredAgent] = []
            var discoveredLanHosts: [DiscoveredLanHost] = []
            var isScanning: Bool = false
            var scanStatusText: String? = nil
            var onDiscoveredAgentsChanged: (([DiscoveredAgent]) -> Void)?
            var refreshCalls: [Bool] = []

            func start() {}
            func stop() {}

            func refreshDiscovery(fullSubnetScan: Bool) async {
                refreshCalls.append(fullSubnetScan)
                isScanning = true
                scanStatusText = fullSubnetScan ? "Scanning local network..." : "Checking nearby devices..."
                onDiscoveredAgentsChanged?(discoveredAgents)
                if fullSubnetScan {
                    discoveredLanHosts.append(DiscoveredLanHost(
                        hostname: "192.168.2.225", host: "192.168.2.225", sshPort: 22, osHint: "LINUX", sshUsername: nil, source: "LAN"
                    ))
                }
                isScanning = false
                scanStatusText = nil
                onDiscoveredAgentsChanged?(discoveredAgents)
            }
        }

        let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL("nominal-desktop.json"))
        let settings = InMemorySettingsStore(initial: AppSettings(windowWidth: 1200, windowHeight: 800))
        let discovery = RecordingDiscovery()
        discovery.discoveredLanHosts = [
            DiscoveredLanHost(hostname: "pve", host: "192.168.2.50", sshPort: 2222, osHint: "LINUX", sshUsername: "root", source: "SSH Config • LAN", aliases: ["pve", "proxmox", "192.168.2.50"]),
            DiscoveredLanHost(hostname: "compute.local", host: "192.168.2.228", sshPort: 22, osHint: "LINUX", sshUsername: nil, source: "LAN", aliases: ["compute.local", "voice-gpu"])
        ]

        let localDash = DashboardViewModel(
            telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
            settingsStore: settings,
            autoStartPolling: false
        )
        let workspace = WorkspaceViewModel(
            localDashboard: localDash,
            settingsStore: settings,
            credentialStore: InMemoryCredentialStore(),
            discoveryService: discovery,
            clientFactory: StubFactory(),
            startDiscovery: false,
            restoreSavedLayout: false
        )

        // 1. Opening Cmd+N triggers fast discovery refresh
        workspace.openDeviceSelector()
        try await Task.sleep(nanoseconds: 50_000_000)
        XCTAssertTrue(discovery.refreshCalls.contains(false))
        XCTAssertFalse(discovery.refreshCalls.contains(true))

        // 2. Alias search finds pve and pre-fills root + port 2222
        workspace.deviceSelector.searchQuery = "proxmox"
        let pve = try XCTUnwrap(workspace.deviceSelector.filteredItems.first(where: { $0.kind == .discoveredLanSsh }))
        XCTAssertEqual(pve.displayName, "pve")
        await workspace.activateDeviceSelectorItem(pve)
        XCTAssertEqual(workspace.deviceSelector.deployHost, "192.168.2.50")
        XCTAssertEqual(workspace.deviceSelector.deployUsername, "root")
        XCTAssertEqual(workspace.deviceSelector.deploySshPortText, "2222")

        // 3. Reset deployUsername when opening deploy for host without sshUsername
        workspace.deviceSelector.cancelDeployStep()
        workspace.deviceSelector.searchQuery = "voice-gpu"
        let compute = try XCTUnwrap(workspace.deviceSelector.filteredItems.first(where: { $0.kind == .discoveredLanSsh }))
        await workspace.activateDeviceSelectorItem(compute)
        XCTAssertEqual(workspace.deviceSelector.deployUsername, NSUserName())
        workspace.deviceSelector.cancelDeployStep()

        // 4. Bare alias and user@host:port manual SSH install rows
        workspace.deviceSelector.searchQuery = "homelab"
        XCTAssertNotNil(workspace.deviceSelector.filteredItems.first(where: { $0.kind == .manualSshInstall && $0.host == "homelab" }))

        workspace.deviceSelector.searchQuery = "admin@nas:2200"
        let customSsh = try XCTUnwrap(workspace.deviceSelector.filteredItems.first(where: { $0.kind == .manualSshInstall }))
        await workspace.activateDeviceSelectorItem(customSsh)
        XCTAssertEqual(workspace.deviceSelector.deployHost, "nas")
        XCTAssertEqual(workspace.deviceSelector.deployUsername, "admin")
        XCTAssertEqual(workspace.deviceSelector.deploySshPortText, "2200")
        workspace.deviceSelector.cancelDeployStep()

        // 5. Explicit scanLan triggers fullSubnetScan=true
        workspace.deviceSelector.searchQuery = ""
        await workspace.scanLan()
        XCTAssertTrue(discovery.refreshCalls.contains(true))
        XCTAssertTrue(workspace.deviceSelector.filteredItems.contains(where: { $0.host == "192.168.2.225" }))

        // 6. Alias-aware suppression hides redundant INSTALL rows once a discovered agent matches an alias
        discovery.discoveredAgents = [DiscoveredAgent(agentId: "pve-agent", displayName: "proxmox", host: "10.99.0.50", port: 7483, osKind: "linux", fingerprintPrefix: "AABBCCDDEEFF0011")]
        discovery.onDiscoveredAgentsChanged?(discovery.discoveredAgents)
        try await Task.sleep(nanoseconds: 50_000_000)
        XCTAssertFalse(workspace.deviceSelector.filteredItems.contains(where: { $0.kind == .discoveredLanSsh && $0.displayName == "pve" }))

        workspace.stopAll()
    }

    @MainActor
    func testStartupProfilerAndNonBlockingDeferredWorkspaceServices() async throws {
        // 1. StartupProfiler records monotonic milestones and formats JSON cleanly
        StartupProfiler.markProcessMain()
        StartupProfiler.markAppInitialized()
        StartupProfiler.markWindowCreated()
        StartupProfiler.markWindowShown()
        StartupProfiler.markFirstFrameRendered()
        StartupProfiler.markFirstTelemetryApplied()

        let report = StartupProfiler.snapshot()
        XCTAssertNotNil(report.appInitMs)
        XCTAssertNotNil(report.windowCreatedMs)
        XCTAssertNotNil(report.windowShownMs)
        XCTAssertNotNil(report.timeToFirstFrameMs)
        XCTAssertNotNil(report.timeToFirstTelemetryMs)
        XCTAssertGreaterThanOrEqual(report.timeToFirstFrameMs ?? -1, 0)
        XCTAssertGreaterThanOrEqual(report.timeToFirstTelemetryMs ?? -1, report.timeToFirstFrameMs ?? 0)
        XCTAssertTrue(report.toJson().contains("\"timeToFirstFrameMs\""))

        let parsedNone = StartupProfiler.parseBenchmarkArgument(["--mock-snapshot", "nominal-desktop"])
        XCTAssertFalse(parsedNone.enabled)
        XCTAssertFalse(parsedNone.waitForTelemetry)

        let parsedFrame = StartupProfiler.parseBenchmarkArgument(["--benchmark-startup"])
        XCTAssertTrue(parsedFrame.enabled)
        XCTAssertFalse(parsedFrame.waitForTelemetry)

        let parsedFull = StartupProfiler.parseBenchmarkArgument(["--benchmark-startup=telemetry"])
        XCTAssertTrue(parsedFull.enabled)
        XCTAssertTrue(parsedFull.waitForTelemetry)

        // 2. MacOsTelemetryProvider construction stays non-blocking on @MainActor
        let startNs = DispatchTime.now().uptimeNanoseconds
        let liveProvider = MacOsTelemetryProvider()
        let ctorMs = Double(DispatchTime.now().uptimeNanoseconds - startNs) / 1_000_000.0
        XCTAssertLessThan(ctorMs, 50.0, "MacOsTelemetryProvider.init should defer IOReport/IOKit off @MainActor")
        _ = liveProvider

        // 3. WorkspaceViewModel defers polling & discovery until startDeferredServices() runs
        let fixture = try MockSnapshotLoader.load(from: try Self.sharedMockURL("nominal-desktop.json"))
        let settings = InMemorySettingsStore()
        let localDash = DashboardViewModel(
            telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
            processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
            settingsStore: settings,
            autoStartPolling: false
        )
        let workspace = WorkspaceViewModel(
            localDashboard: localDash,
            settingsStore: settings,
            credentialStore: InMemoryCredentialStore(),
            discoveryService: NullDeviceDiscoveryService(),
            clientFactory: DefaultMacRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: false,
            checkUpdatesOnStart: false,
            deferRemoteConnect: true
        )

        XCTAssertFalse(workspace.focusedPane.displayName.isEmpty)
        XCTAssertEqual(localDash.cpuLoadText, TelemetryFormatter.unavailable)
        workspace.startDeferredServices(startLocalPolling: true, startDiscovery: false, checkUpdates: false)
        try await Task.sleep(nanoseconds: 50_000_000)
        XCTAssertNotEqual(localDash.cpuLoadText, TelemetryFormatter.unavailable)
        XCTAssertEqual(localDash.cpuName, fixture.snapshot.cpu.name)

        // 4. Progressive Cmd+P process picker populates immediately without blocking and cancels follow-up cleanly
        await workspace.openProcessPicker()
        XCTAssertTrue(workspace.isPickerOpen)
        XCTAssertFalse(workspace.processPicker.filteredProcesses.isEmpty)
        workspace.closeActiveModal()
        XCTAssertFalse(workspace.isPickerOpen)

        workspace.stopAll()
    }
}
