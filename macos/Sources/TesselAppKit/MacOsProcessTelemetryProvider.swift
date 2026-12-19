import CTesselSensors
import Foundation
import TesselCore

/// On-demand unprivileged macOS per-process telemetry provider using `libproc`
/// (`proc_listallpids`, `proc_pidinfo`, `proc_pid_rusage`) and `IOAccelerator` `AppUsage`.
/// Gracefully degrades restricted root/system daemon fields without throwing errors.
public final class MacOsProcessTelemetryProvider: ProcessTelemetryProviding, @unchecked Sendable {
    private struct Baseline {
        let createTimeEpoch: Double?
        let cpuTimeNs: UInt64
        let diskIoBytes: UInt64
        let gpuTimeNs: UInt64?
        let timestamp: Date
    }

    private let lock = NSLock()
    private var baselines: [Int: Baseline] = [:]
    private var lastSampleDate: Date?
    private let logicalCpuCount: Int

    public init() {
        var topo = tessel_cpu_topology()
        tessel_read_cpu_topology(&topo)
        self.logicalCpuCount = max(1, Int(topo.logical_cores))
    }

    public func sampleProcesses() async throws -> [ProcessMetricsSnapshot] {
        let needsPrime: Bool = lock.withLock {
            guard let last = lastSampleDate else { return true }
            return Date().timeIntervalSince(last) > 15.0 || baselines.isEmpty
        }

        if needsPrime {
            primeBaselinesSync()
            try await Task.sleep(nanoseconds: 150_000_000)
        }

        return try await Task.detached(priority: .utility) { [self] in
            self.sampleAllSync()
        }.value
    }

    public func sampleSingleProcess(pid: Int, lastKnown: ProcessMetricsSnapshot?) async throws -> ProcessMetricsSnapshot? {
        try await Task.detached(priority: .utility) { [self] in
            self.sampleSingleSync(pid: pid, lastKnown: lastKnown)
        }.value
    }

    private func primeBaselinesSync() {
        lock.lock()
        defer { lock.unlock() }

        let now = Date()
        let gpuMap = readGpuTimeByPid()
        var pids = [Int32](repeating: 0, count: 4096)
        let count = Int(tessel_list_pids(&pids, Int32(pids.count)))

        baselines.removeAll(keepingCapacity: true)
        for i in 0..<count {
            let pid = Int(pids[i])
            if pid <= 0 { continue }
            var raw = tessel_proc_raw()
            guard tessel_read_process(Int32(pid), &raw) else { continue }
            baselines[pid] = Baseline(
                createTimeEpoch: raw.has_create_time ? raw.create_time_epoch_sec : nil,
                cpuTimeNs: raw.cpu_time_ns,
                diskIoBytes: raw.disk_io_bytes,
                gpuTimeNs: gpuMap[pid],
                timestamp: now
            )
        }
        lastSampleDate = now
    }

    private func sampleAllSync() -> [ProcessMetricsSnapshot] {
        lock.lock()
        defer { lock.unlock() }

        let now = Date()
        let gpuMap = readGpuTimeByPid()
        var pids = [Int32](repeating: 0, count: 4096)
        let count = Int(tessel_list_pids(&pids, Int32(pids.count)))

        var snapshots: [ProcessMetricsSnapshot] = []
        snapshots.reserveCapacity(count)
        var seen = Set<Int>()
        seen.reserveCapacity(count)

        for i in 0..<count {
            let pid = Int(pids[i])
            if pid <= 0 || !seen.insert(pid).inserted { continue }
            var raw = tessel_proc_raw()
            guard tessel_read_process(Int32(pid), &raw) else { continue }
            snapshots.append(buildSnapshotAndUpdateBaseline(raw: raw, now: now, gpuNs: gpuMap[pid]))
        }

        // Prune exited PIDs from baseline cache
        baselines = baselines.filter { seen.contains($0.key) }
        lastSampleDate = now
        return snapshots
    }

    private func sampleSingleSync(pid: Int, lastKnown: ProcessMetricsSnapshot?) -> ProcessMetricsSnapshot? {
        lock.lock()
        defer { lock.unlock() }

        let now = Date()
        var raw = tessel_proc_raw()
        guard tessel_read_process(Int32(pid), &raw) else {
            baselines.removeValue(forKey: pid)
            return lastKnown?.withExited(true)
        }

        // Guard against PID reuse by checking process start timestamp
        if let knownCreate = lastKnown?.createTimeUtc, raw.has_create_time {
            let observedCreate = Date(timeIntervalSince1970: raw.create_time_epoch_sec)
            if abs(observedCreate.timeIntervalSince(knownCreate)) > 2.0 {
                baselines.removeValue(forKey: pid)
                return lastKnown?.withExited(true)
            }
        }

        let gpuMap = readGpuTimeByPid()
        return buildSnapshotAndUpdateBaseline(raw: raw, now: now, gpuNs: gpuMap[pid])
    }

    private func buildSnapshotAndUpdateBaseline(
        raw: tessel_proc_raw,
        now: Date,
        gpuNs: UInt64?
    ) -> ProcessMetricsSnapshot {
        let pid = Int(raw.pid)
        let createEpoch: Double? = raw.has_create_time ? raw.create_time_epoch_sec : nil
        let createDate: Date? = createEpoch.map { Date(timeIntervalSince1970: $0) }
        let uptime: TimeInterval? = createDate.map { max(0.0, now.timeIntervalSince($0)) }

        var cpuPct = 0.0
        var diskRate = 0.0
        var gpuPct: Double? = nil

        if let prev = baselines[pid] {
            let sameInstance: Bool
            if let a = prev.createTimeEpoch, let b = createEpoch {
                sameInstance = abs(a - b) <= 2.0
            } else {
                sameInstance = true
            }

            let dt = now.timeIntervalSince(prev.timestamp)
            if sameInstance && dt >= 0.05 {
                if raw.has_detailed_metrics && raw.cpu_time_ns >= prev.cpuTimeNs {
                    let deltaNs = Double(raw.cpu_time_ns - prev.cpuTimeNs)
                    // Normalize against total logical cores to match Windows Task Manager 0..100% scale
                    cpuPct = min(max((deltaNs / (dt * 1e9 * Double(logicalCpuCount))) * 100.0, 0.0), 100.0)
                }

                if raw.has_detailed_metrics && raw.disk_io_bytes >= prev.diskIoBytes {
                    diskRate = Double(raw.disk_io_bytes - prev.diskIoBytes) / dt
                }

                if let curGpu = gpuNs, let prevGpu = prev.gpuTimeNs, curGpu >= prevGpu {
                    let deltaGpuNs = Double(curGpu - prevGpu)
                    gpuPct = min(max((deltaGpuNs / (dt * 1e9)) * 100.0, 0.0), 100.0)
                }
            }
        }

        baselines[pid] = Baseline(
            createTimeEpoch: createEpoch,
            cpuTimeNs: raw.cpu_time_ns,
            diskIoBytes: raw.disk_io_bytes,
            gpuTimeNs: gpuNs,
            timestamp: now
        )

        let nameStr = withUnsafePointer(to: raw.name) { ptr in
            ptr.withMemoryRebound(to: CChar.self, capacity: MemoryLayout.size(ofValue: raw.name)) {
                String(cString: $0)
            }
        }

        return ProcessMetricsSnapshot(
            pid: pid,
            parentPid: raw.has_parent_pid ? Int(raw.parent_pid) : nil,
            name: nameStr.isEmpty ? "pid-\(pid)" : nameStr,
            cpuPercent: cpuPct,
            workingSetBytes: raw.phys_footprint_bytes,
            privateBytes: raw.resident_bytes,
            diskBytesPerSec: diskRate,
            gpuPercent: gpuPct,
            threadCount: Int(raw.thread_count),
            handleCount: Int(raw.fd_count),
            uptimeSeconds: uptime,
            isExited: false,
            createTimeUtc: createDate
        )
    }

    private func readGpuTimeByPid() -> [Int: UInt64] {
        let maxEntries = 512
        var pids = [Int32](repeating: 0, count: maxEntries)
        var times = [UInt64](repeating: 0, count: maxEntries)
        let count = Int(tessel_read_gpu_usage_by_pid(&pids, &times, Int32(maxEntries)))
        guard count > 0 else { return [:] }
        var map: [Int: UInt64] = [:]
        map.reserveCapacity(count)
        for i in 0..<count {
            map[Int(pids[i])] = times[i]
        }
        return map
    }
}
