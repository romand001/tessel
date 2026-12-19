import Foundation
import TesselCore

/// Deterministic static telemetry provider for `--mock-snapshot` demo mode and tests.
public final class StaticMockTelemetryProvider: TelemetryProviding {
    private let snapshot: SystemTelemetrySnapshot

    public init(snapshot: SystemTelemetrySnapshot) {
        self.snapshot = snapshot
    }

    public func sample() async throws -> SystemTelemetrySnapshot {
        snapshot
    }
}

/// Deterministic static process provider for `--mock-snapshot` demo mode and tests.
public final class StaticMockProcessTelemetryProvider: ProcessTelemetryProviding {
    private let processes: [ProcessMetricsSnapshot]

    public init(processes: [ProcessMetricsSnapshot]) {
        self.processes = processes
    }

    public func sampleProcesses() async throws -> [ProcessMetricsSnapshot] {
        processes
    }

    public func sampleSingleProcess(pid: Int, lastKnown: ProcessMetricsSnapshot?) async throws -> ProcessMetricsSnapshot? {
        if let match = processes.first(where: { $0.pid == pid }) {
            return match
        }
        return lastKnown?.withExited(true)
    }
}
