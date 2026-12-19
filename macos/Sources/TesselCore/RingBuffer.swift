import Foundation

/// Fixed-capacity circular buffer for rolling telemetry history sparklines.
public final class RingBuffer<T> {
    private var buffer: [T?]
    private var head: Int = 0
    private var itemCount: Int = 0

    public init(capacity: Int) {
        precondition(capacity >= 1, "Capacity must be at least 1.")
        self.buffer = Array(repeating: nil, count: capacity)
    }

    public var capacity: Int { buffer.count }
    public var count: Int { itemCount }

    /// Appends a new sample, overwriting the oldest sample when full.
    public func add(_ item: T) {
        buffer[head] = item
        head = (head + 1) % buffer.count
        if itemCount < buffer.count {
            itemCount += 1
        }
    }

    /// Copies samples in chronological order (oldest first, newest last).
    public func toArray() -> [T] {
        if itemCount == 0 {
            return []
        }

        var result: [T] = []
        result.reserveCapacity(itemCount)
        let start = (head - itemCount + buffer.count) % buffer.count
        for i in 0..<itemCount {
            if let value = buffer[(start + i) % buffer.count] {
                result.append(value)
            }
        }
        return result
    }

    /// Resizes the rolling capacity while keeping the most recent samples intact.
    public func resize(_ newCapacity: Int) {
        precondition(newCapacity >= 1, "Capacity must be at least 1.")
        if newCapacity == buffer.count {
            return
        }

        let existing = toArray()
        let keepCount = min(existing.count, newCapacity)
        let offset = existing.count - keepCount

        var nextBuffer: [T?] = Array(repeating: nil, count: newCapacity)
        for i in 0..<keepCount {
            nextBuffer[i] = existing[offset + i]
        }

        buffer = nextBuffer
        itemCount = keepCount
        head = keepCount % newCapacity
    }

    /// Clears all buffered samples without reallocating storage.
    public func clear() {
        for i in 0..<buffer.count {
            buffer[i] = nil
        }
        head = 0
        itemCount = 0
    }
}

/// Computes rolling buffer capacity for a fixed wall-clock history window.
public enum HistoryWindowCalculator {
    public static let defaultHistoryWindowSeconds: TimeInterval = 60.0

    /// Returns the number of samples required to cover the requested history window at the given cadence.
    public static func sampleCountForWindow(historyWindowSeconds: TimeInterval, samplingIntervalMs: Double) -> Int {
        precondition(samplingIntervalMs > 0.0, "Interval must be positive.")
        let windowMs = historyWindowSeconds * 1000.0
        let count = Int(ceil(windowMs / samplingIntervalMs))
        return max(2, count)
    }
}
