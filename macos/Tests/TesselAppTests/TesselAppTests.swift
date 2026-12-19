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
}
