import AppKit
import SwiftUI
import TesselAppKit
import TesselCore

/// Native macOS SwiftUI entry point supporting both live unprivileged telemetry and `--mock-snapshot <name>` mode.
@main
struct TesselMacApp: App {
    @StateObject private var viewModel: DashboardViewModel

    init() {
        let args = CommandLine.arguments
        if let idx = args.firstIndex(of: "--mock-snapshot"), idx + 1 < args.count {
            let nameOrPath = args[idx + 1]
            if let url = MockSnapshotLoader.resolveFixtureURL(nameOrPath: nameOrPath),
               let fixture = try? MockSnapshotLoader.load(from: url) {
                let vm = DashboardViewModel(
                    telemetryProvider: StaticMockTelemetryProvider(snapshot: fixture.snapshot),
                    processProvider: StaticMockProcessTelemetryProvider(processes: fixture.processes),
                    settingsStore: SettingsStore(),
                    autoStartPolling: false
                )
                vm.applyTelemetrySnapshot(fixture.snapshot)
                _viewModel = StateObject(wrappedValue: vm)
                return
            }
        }

        let vm = DashboardViewModel(
            telemetryProvider: MacOsTelemetryProvider(),
            processProvider: MacOsProcessTelemetryProvider(),
            settingsStore: SettingsStore(),
            autoStartPolling: true
        )
        _viewModel = StateObject(wrappedValue: vm)
    }

    var body: some Scene {
        WindowGroup(ObsidianDesignTokens.appName) {
            MainWindowView(viewModel: viewModel)
        }
        .windowStyle(.hiddenTitleBar)
        .commands {
            CommandMenu("Tessel") {
                Button("Open Process Picker") {
                    Task { await viewModel.openProcessPicker() }
                }
                .keyboardShortcut("p", modifiers: .command)

                Button(viewModel.alwaysOnTop ? "Disable Always on Top" : "Enable Always on Top") {
                    viewModel.toggleAlwaysOnTop()
                }
                .keyboardShortcut("t", modifiers: .command)

                Divider()

                Button("Sampling: 0.5s") { viewModel.setSamplingInterval(AppSettings.fastIntervalMs) }
                Button("Sampling: 1s") { viewModel.setSamplingInterval(AppSettings.defaultIntervalMs) }
                Button("Sampling: 2s") { viewModel.setSamplingInterval(AppSettings.slowIntervalMs) }
            }
        }
    }
}
