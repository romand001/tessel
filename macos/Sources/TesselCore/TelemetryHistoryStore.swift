import Foundation

/// Thread-safe 60-second rolling telemetry history store for aggregate and per-core sparklines.
/// Returns immutable array snapshots so background sampling and SwiftUI rendering never race on ring buffers.
public final class TelemetryHistoryStore: @unchecked Sendable {
    private let lock = NSLock()
    private var _samplingIntervalMs: Int
    private var _historyWindowSeconds: Int
    private var _capacity: Int

    private let cpuPercent: RingBuffer<Double?>
    private let gpuPercent: RingBuffer<Double?>
    private let memoryPercent: RingBuffer<Double?>
    private let storageReadBytesPerSec: RingBuffer<Double?>
    private let storageWriteBytesPerSec: RingBuffer<Double?>
    private let networkDownloadBytesPerSec: RingBuffer<Double?>
    private let networkUploadBytesPerSec: RingBuffer<Double?>
    private let npuPercent: RingBuffer<Double?>

    private var logicalThreadSeries: [Int: RingBuffer<Double?>] = [:]
    private var physicalCoreSeries: [Int: RingBuffer<Double?>] = [:]

    public init(
        samplingIntervalMs: Int = AppSettings.defaultIntervalMs,
        historyWindowSeconds: Int = AppSettings.defaultHistoryWindowSeconds
    ) {
        let normalizedInterval = AppSettings.normalizeSamplingIntervalMs(samplingIntervalMs)
        let normalizedWindow = AppSettings.normalizeHistoryWindowSeconds(historyWindowSeconds)
        let cap = Self.computeCapacity(windowSeconds: normalizedWindow, intervalMs: normalizedInterval)
        self._samplingIntervalMs = normalizedInterval
        self._historyWindowSeconds = normalizedWindow
        self._capacity = cap

        self.cpuPercent = RingBuffer<Double?>(capacity: cap)
        self.gpuPercent = RingBuffer<Double?>(capacity: cap)
        self.memoryPercent = RingBuffer<Double?>(capacity: cap)
        self.storageReadBytesPerSec = RingBuffer<Double?>(capacity: cap)
        self.storageWriteBytesPerSec = RingBuffer<Double?>(capacity: cap)
        self.networkDownloadBytesPerSec = RingBuffer<Double?>(capacity: cap)
        self.networkUploadBytesPerSec = RingBuffer<Double?>(capacity: cap)
        self.npuPercent = RingBuffer<Double?>(capacity: cap)
    }

    public var samplingIntervalMs: Int {
        lock.lock()
        defer { lock.unlock() }
        return _samplingIntervalMs
    }

    public var historyWindowSeconds: Int {
        lock.lock()
        defer { lock.unlock() }
        return _historyWindowSeconds
    }

    public var capacity: Int {
        lock.lock()
        defer { lock.unlock() }
        return _capacity
    }

    /// Atomically records a telemetry snapshot across all aggregate, optional, logical-thread, and physical-core series.
    public func recordSnapshot(_ snapshot: SystemTelemetrySnapshot) {
        let logicalThreads = snapshot.cpu.logicalThreads
        let physicalCores = snapshot.cpu.physicalCores.isEmpty
            ? CoreAggregator.aggregatePhysicalCores(logicalThreads: logicalThreads, physicalCoreCount: snapshot.cpu.physicalCoreCount)
            : snapshot.cpu.physicalCores

        lock.lock()
        defer { lock.unlock() }

        cpuPercent.add(Self.sanitizePercent(snapshot.cpu.totalLoadPercent))
        gpuPercent.add(Self.sanitizePercent(snapshot.gpu.utilizationPercent))
        memoryPercent.add(Self.sanitizePercent(snapshot.memory.usedPercent))
        storageReadBytesPerSec.add(Self.sanitizeNonNegative(snapshot.storage.totalReadBytesPerSec))
        storageWriteBytesPerSec.add(Self.sanitizeNonNegative(snapshot.storage.totalWriteBytesPerSec))
        networkDownloadBytesPerSec.add(Self.sanitizeNonNegative(snapshot.network.downloadBytesPerSec))
        networkUploadBytesPerSec.add(Self.sanitizeNonNegative(snapshot.network.uploadBytesPerSec))
        npuPercent.add(snapshot.npu.isAvailable ? Self.sanitizePercent(snapshot.npu.utilizationPercent) : nil)

        Self.recordCoreSeries(&logicalThreadSeries, samples: logicalThreads, capacity: _capacity)
        Self.recordCoreSeries(&physicalCoreSeries, samples: physicalCores, capacity: _capacity)
    }

    /// Resizes all rolling buffers to maintain the active wall-clock history window at the specified cadence.
    public func resizeForInterval(_ samplingIntervalMs: Int) {
        lock.lock()
        defer { lock.unlock() }
        resizeLocked(historyWindowSeconds: _historyWindowSeconds, samplingIntervalMs: samplingIntervalMs)
    }

    /// Resizes all rolling buffers for a new wall-clock history window duration and sampling cadence.
    public func resizeForWindow(historyWindowSeconds: Int, samplingIntervalMs: Int) {
        lock.lock()
        defer { lock.unlock() }
        resizeLocked(historyWindowSeconds: historyWindowSeconds, samplingIntervalMs: samplingIntervalMs)
    }

    private func resizeLocked(historyWindowSeconds: Int, samplingIntervalMs: Int) {
        let normalizedWindow = AppSettings.normalizeHistoryWindowSeconds(historyWindowSeconds)
        let normalizedInterval = AppSettings.normalizeSamplingIntervalMs(samplingIntervalMs)
        let newCapacity = Self.computeCapacity(windowSeconds: normalizedWindow, intervalMs: normalizedInterval)

        _historyWindowSeconds = normalizedWindow
        _samplingIntervalMs = normalizedInterval
        if newCapacity == _capacity {
            return
        }

        _capacity = newCapacity
        cpuPercent.resize(newCapacity)
        gpuPercent.resize(newCapacity)
        memoryPercent.resize(newCapacity)
        storageReadBytesPerSec.resize(newCapacity)
        storageWriteBytesPerSec.resize(newCapacity)
        networkDownloadBytesPerSec.resize(newCapacity)
        networkUploadBytesPerSec.resize(newCapacity)
        npuPercent.resize(newCapacity)

        for buffer in logicalThreadSeries.values {
            buffer.resize(newCapacity)
        }
        for buffer in physicalCoreSeries.values {
            buffer.resize(newCapacity)
        }
    }

    public func clear() {
        lock.lock()
        defer { lock.unlock() }

        cpuPercent.clear()
        gpuPercent.clear()
        memoryPercent.clear()
        storageReadBytesPerSec.clear()
        storageWriteBytesPerSec.clear()
        networkDownloadBytesPerSec.clear()
        networkUploadBytesPerSec.clear()
        npuPercent.clear()

        for buffer in logicalThreadSeries.values { buffer.clear() }
        for buffer in physicalCoreSeries.values { buffer.clear() }
    }

    public func getCpuHistory() -> [Double?] { lock.withLock { cpuPercent.toArray() } }
    public func getGpuHistory() -> [Double?] { lock.withLock { gpuPercent.toArray() } }
    public func getMemoryHistory() -> [Double?] { lock.withLock { memoryPercent.toArray() } }
    public func getStorageReadHistory() -> [Double?] { lock.withLock { storageReadBytesPerSec.toArray() } }
    public func getStorageWriteHistory() -> [Double?] { lock.withLock { storageWriteBytesPerSec.toArray() } }
    public func getNetworkDownloadHistory() -> [Double?] { lock.withLock { networkDownloadBytesPerSec.toArray() } }
    public func getNetworkUploadHistory() -> [Double?] { lock.withLock { networkUploadBytesPerSec.toArray() } }
    public func getNpuHistory() -> [Double?] { lock.withLock { npuPercent.toArray() } }

    public func getLogicalCoreHistory(_ coreIndex: Int) -> [Double?] {
        lock.withLock { logicalThreadSeries[coreIndex]?.toArray() ?? [] }
    }

    public func getPhysicalCoreHistory(_ coreIndex: Int) -> [Double?] {
        lock.withLock { physicalCoreSeries[coreIndex]?.toArray() ?? [] }
    }

    public func getCoreHistory(mode: CoreDisplayMode, coreIndex: Int) -> [Double?] {
        mode == .physical ? getPhysicalCoreHistory(coreIndex) : getLogicalCoreHistory(coreIndex)
    }

    private static func computeCapacity(windowSeconds: Int, intervalMs: Int) -> Int {
        HistoryWindowCalculator.sampleCountForWindow(
            historyWindowSeconds: Double(windowSeconds),
            samplingIntervalMs: Double(intervalMs)
        )
    }

    private static func recordCoreSeries(
        _ seriesMap: inout [Int: RingBuffer<Double?>],
        samples: [CoreSample],
        capacity: Int
    ) {
        if samples.isEmpty && seriesMap.isEmpty {
            return
        }

        var updatedIndices = Set<Int>()
        updatedIndices.reserveCapacity(samples.count)

        for sample in samples {
            guard updatedIndices.insert(sample.index).inserted else { continue }
            let buffer: RingBuffer<Double?>
            if let existing = seriesMap[sample.index] {
                buffer = existing
            } else {
                buffer = RingBuffer<Double?>(capacity: capacity)
                seriesMap[sample.index] = buffer
            }
            buffer.add(sanitizePercent(sample.loadPercent))
        }

        // Preserve time alignment for any previously seen core omitted from this tick
        for (index, buffer) in seriesMap where !updatedIndices.contains(index) {
            buffer.add(nil)
        }
    }

    private static func sanitizePercent(_ value: Double?) -> Double? {
        guard let v = value, v.isFinite else { return nil }
        return min(max(v, 0.0), 100.0)
    }

    private static func sanitizeNonNegative(_ value: Double?) -> Double? {
        guard let v = value, v.isFinite, v >= 0.0 else { return nil }
        return v
    }
}
