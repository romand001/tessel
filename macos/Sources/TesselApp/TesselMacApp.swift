import AppKit
import SwiftUI
import TesselAppKit
import TesselCore

/// Native macOS SwiftUI entry point supporting live multi-pane monitoring, Bonjour discovery,
/// Keychain credential storage, and `--mock-snapshot <name>` deterministic verification mode.
@main
struct TesselMacApp: App {
    @StateObject private var workspace: WorkspaceViewModel
    private let isMockMode: Bool
    private let isBenchmarkMode: Bool
    private let benchmarkWaitTelemetry: Bool

    private static func resolveAppVersion() -> String {
        if let short = (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String)?
            .trimmingCharacters(in: .whitespacesAndNewlines),
           !short.isEmpty {
            return short
        }
        return RemoteAgentDeployer.defaultAppVersion
    }

    init() {
        StartupProfiler.markProcessMain()
        let appVersion = Self.resolveAppVersion()
        let settingsStore = SettingsStore()
        let args = CommandLine.arguments
        let bench = StartupProfiler.parseBenchmarkArgument(args)
        self.isBenchmarkMode = bench.enabled
        self.benchmarkWaitTelemetry = bench.waitForTelemetry

        if let idx = args.firstIndex(of: "--mock-snapshot"), idx + 1 < args.count {
            let nameOrPath = args[idx + 1]
            if let url = MockSnapshotLoader.resolveFixtureURL(nameOrPath: nameOrPath),
               let fixture = try? MockSnapshotLoader.load(from: url) {
                let vm = DashboardViewModel(
                    telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
                    processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
                    settingsStore: settingsStore,
                    autoStartPolling: false
                )
                let ws = WorkspaceViewModel(
                    localDashboard: vm,
                    settingsStore: settingsStore,
                    credentialStore: InMemoryCredentialStore(),
                    discoveryService: NullDeviceDiscoveryService(),
                    clientFactory: DefaultMacRemoteAgentClientFactory(),
                    startDiscovery: false,
                    restoreSavedLayout: false,
                    appVersion: appVersion,
                    deferRemoteConnect: true
                )
                self.isMockMode = true
                _workspace = StateObject(wrappedValue: ws)
                StartupProfiler.markAppInitialized()
                return
            }
        }

        let vm = DashboardViewModel(
            telemetryProvider: MacOsTelemetryProvider(),
            processProvider: MacOsProcessTelemetryProvider(),
            settingsStore: settingsStore,
            autoStartPolling: false
        )
        let ws = WorkspaceViewModel(
            localDashboard: vm,
            settingsStore: settingsStore,
            credentialStore: KeychainCredentialStore(),
            discoveryService: BonjourDeviceDiscoveryService(),
            clientFactory: DefaultMacRemoteAgentClientFactory(),
            startDiscovery: false,
            restoreSavedLayout: true,
            appVersion: appVersion,
            notificationService: MacNotificationService(),
            startupService: MacStartupRegistrationService(),
            trayIconService: MacTrayService(),
            updateService: MacGitHubReleaseUpdateService(),
            lifecycleService: MacAppLifecycleService(),
            settingsFilePath: settingsStore.fileURL.path,
            checkUpdatesOnStart: false,
            deferRemoteConnect: true
        )
        self.isMockMode = false
        _workspace = StateObject(wrappedValue: ws)
        StartupProfiler.markAppInitialized()
    }

    var body: some Scene {
        WindowGroup(ObsidianDesignTokens.appName) {
            MainWindowView(workspace: workspace, onFirstFrameReady: handleFirstFrameReady)
        }
        .windowStyle(.hiddenTitleBar)
        .commands {
            // Note: Keyboard shortcuts are handled centrally by MainWindowView's local NSEvent monitor
            // to avoid double-firing menu shortcuts while preserving menu-bar discoverability.
            CommandMenu("Tessel") {
                Button("Command Palette (⌘⇧P)") {
                    workspace.openCommandPalette()
                }
                Button("Settings… (⌘,)") {
                    workspace.openSettings(.general)
                }

                Divider()

                Button("Open Device Selector (⌘N)") {
                    workspace.openDeviceSelector()
                }
                Button("Open Process Picker (⌘P)") {
                    Task { await workspace.openProcessPicker() }
                }
                Button(workspace.alwaysOnTop ? "Disable Always on Top (⌘T)" : "Enable Always on Top (⌘T)") {
                    workspace.toggleAlwaysOnTop()
                }
                Button("Toggle Maximize Focused Pane (⌘E)") {
                    workspace.toggleMaximizeFocusedPane()
                }
                Button("Close Focused Pane (⌘W)") {
                    if workspace.isAnyModalOpen {
                        workspace.closeActiveModal()
                    } else {
                        workspace.closeFocusedPane()
                    }
                }

                Divider()

                Button("Sampling: 0.5s") { workspace.setSamplingInterval(AppSettings.fastIntervalMs) }
                Button("Sampling: 1s") { workspace.setSamplingInterval(AppSettings.defaultIntervalMs) }
                Button("Sampling: 2s") { workspace.setSamplingInterval(AppSettings.slowIntervalMs) }

                Divider()

                Button("Check for Updates…") {
                    Task { await workspace.executeCommand(CommandIds.checkForUpdates) }
                }
                Button("Restart Tessel") {
                    Task { await workspace.executeCommand(CommandIds.restartApp) }
                }
            }
        }
    }

    @MainActor
    private func handleFirstFrameReady() {
        StartupProfiler.markFirstFrameRendered()

        if isMockMode {
            Task { @MainActor in
                await workspace.localDashboard.sampleOnce()
                if isBenchmarkMode && benchmarkWaitTelemetry {
                    print(StartupProfiler.snapshot().toJson())
                    NSApplication.shared.terminate(nil)
                }
            }
        } else {
            workspace.startDeferredServices(
                startLocalPolling: true,
                startDiscovery: !isBenchmarkMode,
                checkUpdates: !isBenchmarkMode
            )
            if isBenchmarkMode && benchmarkWaitTelemetry {
                Task { @MainActor in
                    for _ in 0..<200 {
                        let report = StartupProfiler.snapshot()
                        if report.timeToFirstTelemetryMs != nil {
                            print(report.toJson())
                            NSApplication.shared.terminate(nil)
                            return
                        }
                        try? await Task.sleep(nanoseconds: 25_000_000)
                    }
                    print(StartupProfiler.snapshot().toJson())
                    NSApplication.shared.terminate(nil)
                }
            }
        }

        if isBenchmarkMode && !benchmarkWaitTelemetry {
            print(StartupProfiler.snapshot().toJson())
            NSApplication.shared.terminate(nil)
        }
    }
}
