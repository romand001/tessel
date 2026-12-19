import Foundation

/// Aggregates per-logical-thread CPU readings into physical core tiles for SMT and hybrid CPUs.
public enum CoreAggregator {
    /// Groups logical processor samples into physical core samples by averaging loads, clocks,
    /// and per-core wattage while taking the peak temperature across sibling threads.
    public static func aggregatePhysicalCores(
        logicalThreads: [CoreSample],
        physicalCoreCount: Int,
        physicalCoreClocksMHz: [Double?]? = nil,
        physicalCoreTempsC: [Double?]? = nil,
        physicalCorePowersWatts: [Double?]? = nil
    ) -> [CoreSample] {
        if logicalThreads.isEmpty {
            return []
        }

        let targetCores = physicalCoreCount > 0
            ? min(physicalCoreCount, logicalThreads.count)
            : logicalThreads.count

        // Fast path when there is no SMT (1 thread per physical core)
        if targetCores == logicalThreads.count {
            var direct: [CoreSample] = []
            direct.reserveCapacity(targetCores)
            for i in 0..<targetCores {
                let src = logicalThreads[i]
                let clock = getAt(physicalCoreClocksMHz, i) ?? src.clockMHz
                let temp = getAt(physicalCoreTempsC, i) ?? src.temperatureC
                let power = getAt(physicalCorePowersWatts, i) ?? src.powerWatts
                direct.append(CoreSample(index: i, label: "C\(i)", loadPercent: src.loadPercent, clockMHz: clock, temperatureC: temp, powerWatts: power))
            }
            return direct
        }

        // Distribute logical threads evenly across physical cores (handles 2x SMT and hybrid splits)
        var result: [CoreSample] = []
        result.reserveCapacity(targetCores)
        let baseGroupSize = logicalThreads.count / targetCores
        let remainder = logicalThreads.count % targetCores
        var cursor = 0

        for coreIdx in 0..<targetCores {
            let groupSize = baseGroupSize + (coreIdx < remainder ? 1 : 0)
            var loadSum = 0.0
            var clockSum = 0.0
            var clockCount = 0
            var powerSum = 0.0
            var powerCount = 0
            var maxTemp: Double? = nil

            var j = 0
            while j < groupSize && cursor < logicalThreads.count {
                let thread = logicalThreads[cursor]
                loadSum += thread.loadPercent

                if let c = thread.clockMHz, c > 0 {
                    clockSum += c
                    clockCount += 1
                }

                if let p = thread.powerWatts, p.isFinite, p > 0 {
                    powerSum += p
                    powerCount += 1
                }

                if let t = thread.temperatureC {
                    maxTemp = maxTemp.map { max($0, t) } ?? t
                }

                j += 1
                cursor += 1
            }

            let avgLoad = groupSize > 0 ? min(max(loadSum / Double(groupSize), 0.0), 100.0) : 0.0
            let clock = getAt(physicalCoreClocksMHz, coreIdx) ?? (clockCount > 0 ? clockSum / Double(clockCount) : nil)
            let temp = getAt(physicalCoreTempsC, coreIdx) ?? maxTemp
            let power = getAt(physicalCorePowersWatts, coreIdx) ?? (powerCount > 0 ? powerSum / Double(powerCount) : nil)

            result.append(CoreSample(index: coreIdx, label: "C\(coreIdx)", loadPercent: avgLoad, clockMHz: clock, temperatureC: temp, powerWatts: power))
        }

        return result
    }

    private static func getAt(_ list: [Double?]?, _ index: Int) -> Double? {
        guard let list = list, index >= 0, index < list.count else {
            return nil
        }
        return list[index]
    }
}
