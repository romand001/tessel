import AppKit
import SwiftUI
import TesselAppKit
import TesselCore

/// Native macOS SwiftUI entry point supporting live multi-pane monitoring, Bonjour discovery,
/// Keychain credential storage, and `--mock-snapshot <name>` deterministic verification mode.
@main
struct TesselMacApp: App {
    @StateObject private var workspace: WorkspaceViewModel

    private static func resolveAppVersion() -> String {
        if let short = (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String)?
            .trimmingCharacters(in: .whitespacesAndNewlines),
           !short.isEmpty {
            return short
        }
        return RemoteAgentDeployer.defaultAppVersion
    }

    init() {
        let appVersion = Self.resolveAppVersion()
        let settingsStore = SettingsStore()
        let args = CommandLine.arguments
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
                vm.applyTelemetrySnapshot(fixture.snapshot)
                let ws = WorkspaceViewModel(
                    localDashboard: vm,
                    settingsStore: settingsStore,
                    credentialStore: InMemoryCredentialStore(),
                    discoveryService: NullDeviceDiscoveryService(),
                    clientFactory: DefaultMacRemoteAgentClientFactory(),
                    startDiscovery: false,
                    restoreSavedLayout: false,
                    appVersion: appVersion
                )
                _workspace = StateObject(wrappedValue: ws)
                return
            }
        }

        let vm = DashboardViewModel(
            telemetryProvider: MacOsTelemetryProvider(),
            processProvider: MacOsProcessTelemetryProvider(),
            settingsStore: settingsStore,
            autoStartPolling: true
        )
        let ws = WorkspaceViewModel(
            localDashboard: vm,
            settingsStore: settingsStore,
            credentialStore: KeychainCredentialStore(),
            discoveryService: BonjourDeviceDiscoveryService(),
            clientFactory: DefaultMacRemoteAgentClientFactory(),
            startDiscovery: true,
            restoreSavedLayout: true,
            appVersion: appVersion,
            notificationService: MacNotificationService(),
            startupService: MacStartupRegistrationService(),
            trayIconService: MacTrayService(),
            updateService: MacGitHubReleaseUpdateService(),
            lifecycleService: MacAppLifecycleService(),
            settingsFilePath: settingsStore.fileURL.path,
            checkUpdatesOnStart: true
        )
        _workspace = StateObject(wrappedValue: ws)
    }

    var body: some Scene {
        WindowGroup(ObsidianDesignTokens.appName) {
            MainWindowView(workspace: workspace)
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
}
