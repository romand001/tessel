import Foundation

/// Parsed mock snapshot fixture loaded from `shared/mock-snapshots/*.json`.
public struct MockSnapshotFixture: Sendable {
    public let name: String
    public let description: String
    public let snapshot: SystemTelemetrySnapshot
    public let processes: [ProcessMetricsSnapshot]

    public init(
        name: String,
        description: String,
        snapshot: SystemTelemetrySnapshot,
        processes: [ProcessMetricsSnapshot]
    ) {
        self.name = name
        self.description = description
        self.snapshot = snapshot
        self.processes = processes
    }
}

/// Loads shared deterministic mock telemetry snapshots from `shared/mock-snapshots/`.
public enum MockSnapshotLoader {
    private struct WireFile: Decodable {
        let name: String
        let description: String
        let snapshot: WireSnapshot
        let processes: [WireProcess]
    }

    private struct WireSnapshot: Decodable {
        let timestampUtc: String
        let uptimeSeconds: Double
        let processCount: Int
        let threadCount: Int
        let isElevated: Bool
        let hasHardwareSensors: Bool
        let cpu: CpuTelemetry
        let gpu: GpuTelemetry
        let memory: MemoryTelemetry
        let temperatures: [TemperatureReading]
        let powerCooling: PowerCoolingTelemetry
        let storage: StorageTelemetry
        let network: NetworkTelemetry
        let npu: NpuTelemetry
    }

    private struct WireProcess: Decodable {
        let pid: Int
        let parentPid: Int?
        let name: String
        let cpuPercent: Double
        let workingSetBytes: Int64
        let privateBytes: Int64
        let diskBytesPerSec: Double
        let gpuPercent: Double?
        let threadCount: Int
        let handleCount: Int
        let uptimeSeconds: Double?
        let isExited: Bool
    }

    public static func load(from url: URL) throws -> MockSnapshotFixture {
        let data = try Data(contentsOf: url)
        return try decode(data: data)
    }

    public static func decode(data: Data) throws -> MockSnapshotFixture {
        let wire = try JSONDecoder().decode(WireFile.self, from: data)
        let iso = ISO8601DateFormatter()
        let timestamp = iso.date(from: wire.snapshot.timestampUtc) ?? Date(timeIntervalSince1970: 0)

        let snap = SystemTelemetrySnapshot(
            timestampUtc: timestamp,
            uptimeSeconds: wire.snapshot.uptimeSeconds,
            processCount: wire.snapshot.processCount,
            threadCount: wire.snapshot.threadCount,
            isElevated: wire.snapshot.isElevated,
            hasHardwareSensors: wire.snapshot.hasHardwareSensors,
            cpu: wire.snapshot.cpu,
            gpu: wire.snapshot.gpu,
            memory: wire.snapshot.memory,
            temperatures: wire.snapshot.temperatures,
            powerCooling: wire.snapshot.powerCooling,
            storage: wire.snapshot.storage,
            network: wire.snapshot.network,
            npu: wire.snapshot.npu
        )

        let procs = wire.processes.map { p in
            ProcessMetricsSnapshot(
                pid: p.pid,
                parentPid: p.parentPid,
                name: p.name,
                cpuPercent: p.cpuPercent,
                workingSetBytes: p.workingSetBytes,
                privateBytes: p.privateBytes,
                diskBytesPerSec: p.diskBytesPerSec,
                gpuPercent: p.gpuPercent,
                threadCount: p.threadCount,
                handleCount: p.handleCount,
                uptimeSeconds: p.uptimeSeconds,
                isExited: p.isExited
            )
        }

        return MockSnapshotFixture(name: wire.name, description: wire.description, snapshot: snap, processes: procs)
    }

    /// Resolves a fixture by name (e.g. `peak-npu-load` or `peak-npu-load.json`) from the repo `shared/mock-snapshots/` directory or an explicit path.
    public static func resolveFixtureURL(nameOrPath: String, searchStartDirectory: URL? = nil) -> URL? {
        let explicit = URL(fileURLWithPath: nameOrPath)
        if FileManager.default.fileExists(atPath: explicit.path) {
            return explicit
        }

        let fileName = nameOrPath.hasSuffix(".json") ? nameOrPath : "\(nameOrPath).json"
        var candidates: [URL] = []

        if let start = searchStartDirectory {
            candidates.append(start)
        }
        candidates.append(URL(fileURLWithPath: FileManager.default.currentDirectoryPath))
        if let execURL = Bundle.main.executableURL?.deletingLastPathComponent() {
            candidates.append(execURL)
        }

        for base in candidates {
            var dir = base
            for _ in 0..<8 {
                let target = dir
                    .appendingPathComponent("shared", isDirectory: true)
                    .appendingPathComponent("mock-snapshots", isDirectory: true)
                    .appendingPathComponent(fileName)
                if FileManager.default.fileExists(atPath: target.path) {
                    return target
                }
                let parent = dir.deletingLastPathComponent()
                if parent.path == dir.path { break }
                dir = parent
            }
        }

        return nil
    }
}
