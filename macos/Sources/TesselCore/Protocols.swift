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
