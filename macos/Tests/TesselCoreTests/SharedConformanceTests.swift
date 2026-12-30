import Foundation
import XCTest
@testable import TesselCore

/// Executes 100% of the shared cross-platform JSON truth pack (`shared/design-tokens.json`,
/// `shared/conformance-tests/*.json`, and `shared/mock-snapshots/*.json`) against Swift `TesselCore`.
final class SharedConformanceTests: XCTestCase {
    private static func resolveSharedURL(_ relativeParts: String...) throws -> URL {
        // Walk up from this test source file path to locate the repository root `shared/` directory
        var dir = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        for _ in 0..<8 {
            let candidate = dir.appendingPathComponent("shared", isDirectory: true)
                .appendingPathComponent("design-tokens.json")
            if FileManager.default.fileExists(atPath: candidate.path) {
                var result = dir.appendingPathComponent("shared", isDirectory: true)
                for part in relativeParts {
                    result.appendPathComponent(part)
                }
                return result
            }
            let parent = dir.deletingLastPathComponent()
            if parent.path == dir.path { break }
            dir = parent
        }
        throw NSError(domain: "SharedConformanceTests", code: 1, userInfo: [NSLocalizedDescriptionKey: "Could not locate shared/ directory"])
    }

    private static func loadJSON(_ relativeParts: String...) throws -> [String: Any] {
        var dir = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
        for _ in 0..<8 {
            let candidate = dir.appendingPathComponent("shared/design-tokens.json")
            if FileManager.default.fileExists(atPath: candidate.path) {
                var target = dir.appendingPathComponent("shared", isDirectory: true)
                for p in relativeParts { target.appendPathComponent(p) }
                let data = try Data(contentsOf: target)
                guard let obj = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
                    throw NSError(domain: "SharedConformanceTests", code: 2)
                }
                return obj
            }
            dir = dir.deletingLastPathComponent()
        }
        throw NSError(domain: "SharedConformanceTests", code: 1)
    }

    func testDesignTokensMatchSwiftCore() throws {
        let root = try Self.loadJSON("design-tokens.json")
        let palette = root["palette"] as! [String: Any]
        let severity = root["severity"] as! [String: Any]
        let fillAlpha = root["sparklineFillAlpha"] as! [String: Any]
        let thresholds = root["thresholds"] as! [String: Any]
        let layout = root["layout"] as! [String: Any]
        let density = layout["tileDensity"] as! [String: Any]
        let sampling = root["sampling"] as! [String: Any]
        let heatmap = root["siliconDieHeatmap"] as! [String: Any]

        XCTAssertEqual(ObsidianDesignTokens.canvasHex, palette["canvas"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.cardSurfaceHex, palette["cardSurface"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.secondarySurfaceHex, palette["secondarySurface"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.elevatedSurfaceHex, palette["elevatedSurface"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.hairlineBorderHex, palette["hairlineBorder"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.activeBorderHex, palette["activeBorder"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.primaryTextHex, palette["primaryText"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.secondaryTextHex, palette["secondaryText"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.mutedTextHex, palette["mutedText"] as? String)

        XCTAssertEqual(ObsidianDesignTokens.severityUnknownHex, severity["unknown"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.severityNominalHex, severity["nominal"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.severityWarmHex, severity["warm"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.severityHotHex, severity["hot"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.secondaryAccentHex, severity["secondaryAccent"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.emeraldAccentHex, severity["emeraldAccent"] as? String)

        XCTAssertEqual(ObsidianDesignTokens.themeFillAlphaHex, fillAlpha["themeFillAlphaHex"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.brushUnknownAlphaHex, fillAlpha["brushUnknownAlphaHex"] as? String)
        XCTAssertEqual(ObsidianDesignTokens.brushSeverityAlphaHex, fillAlpha["brushSeverityAlphaHex"] as? String)

        XCTAssertEqual(ThermalThresholdClassifier.warmTempC, thresholds["warmTempC"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ThermalThresholdClassifier.hotTempC, thresholds["hotTempC"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ThermalThresholdClassifier.warmLoadPercent, thresholds["warmLoadPercent"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ThermalThresholdClassifier.hotLoadPercent, thresholds["hotLoadPercent"] as! Double, accuracy: 1e-9)

        XCTAssertEqual(WindowBoundsClamper.minWidth, layout["minWindowWidth"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(WindowBoundsClamper.minHeight, layout["minWindowHeight"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(LayoutModeResolver.miniStripMaxWidth, layout["miniStripMaxWidth"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(LayoutModeResolver.compactMaxWidth, layout["compactMaxWidth"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(LayoutModeResolver.mediumMaxWidth, layout["mediumMaxWidth"] as! Double, accuracy: 1e-9)

        XCTAssertEqual(TileDensityResolver.microMaxWidth, density["microMaxWidth"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(TileDensityResolver.microMaxHeight, density["microMaxHeight"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(TileDensityResolver.thermalsPowerMicroMaxHeight, density["thermalsPowerMicroMaxHeight"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(TileDensityResolver.compactMaxWidth, density["compactMaxWidth"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(TileDensityResolver.compactMaxHeight, density["compactMaxHeight"] as! Double, accuracy: 1e-9)

        XCTAssertEqual(AppSettings.fastIntervalMs, sampling["fastIntervalMs"] as! Int)
        XCTAssertEqual(AppSettings.defaultIntervalMs, sampling["defaultIntervalMs"] as! Int)
        XCTAssertEqual(AppSettings.slowIntervalMs, sampling["slowIntervalMs"] as! Int)
        XCTAssertEqual(HistoryWindowCalculator.defaultHistoryWindowSeconds, sampling["historyWindowSeconds"] as! Double, accuracy: 1e-9)

        // Verify Silicon Die idle and gradient stops
        let idle = SiliconDieHeatmapMapper.map(nil)
        assertRgb(heatmap["idleFill"] as! [Int], idle.fillColor)
        assertRgb(heatmap["idleBorder"] as! [Int], idle.borderColor)
        assertRgb(heatmap["mutedText"] as! [Int], idle.textColor)

        for stop in heatmap["stops"] as! [[String: Any]] {
            let pct = (stop["stop"] as! Double) * 100.0
            let mapped = SiliconDieHeatmapMapper.map(pct)
            assertRgb(stop["fill"] as! [Int], mapped.fillColor)
            assertRgb(stop["border"] as! [Int], mapped.borderColor)
        }
    }

    func testConformanceBentoPacking() throws {
        let root = try Self.loadJSON("conformance-tests", "bento-packing.json")
        let cases = root["cases"] as! [[String: Any]]
        XCTAssertGreaterThanOrEqual(cases.count, 25)

        for tc in cases {
            let name = tc["name"] as! String
            let input = tc["input"] as! [String: Any]
            let expected = tc["expected"] as! [String: Any]

            let actual = BentoGridPackingSolver.solve(
                viewportWidth: input["viewportWidth"] as! Double,
                viewportHeight: input["viewportHeight"] as! Double,
                includeNpu: input["includeNpu"] as! Bool,
                allowMiniStrip: input["allowMiniStrip"] as! Bool
            )

            XCTAssertEqual(actual.disposition.rawValue, expected["disposition"] as? String, "Case \(name)")
            XCTAssertEqual(actual.viewportWidth, expected["viewportWidth"] as! Double, accuracy: 1e-6, "Case \(name)")
            XCTAssertEqual(actual.viewportHeight, expected["viewportHeight"] as! Double, accuracy: 1e-6, "Case \(name)")

            let expPlacements = expected["placements"] as! [[String: Any]]
            XCTAssertEqual(actual.placements.count, expPlacements.count, "Case \(name)")

            for (idx, ep) in expPlacements.enumerated() {
                let ap = actual.placements[idx]
                XCTAssertEqual(ap.tileId.rawValue, ep["tileId"] as? String, "Case \(name)[\(idx)]")
                XCTAssertEqual(ap.x, ep["x"] as! Double, accuracy: 1e-6, "Case \(name)[\(idx)] x")
                XCTAssertEqual(ap.y, ep["y"] as! Double, accuracy: 1e-6, "Case \(name)[\(idx)] y")
                XCTAssertEqual(ap.width, ep["width"] as! Double, accuracy: 1e-6, "Case \(name)[\(idx)] w")
                XCTAssertEqual(ap.height, ep["height"] as! Double, accuracy: 1e-6, "Case \(name)[\(idx)] h")
                XCTAssertEqual(ap.densityTier.rawValue, ep["densityTier"] as? String, "Case \(name)[\(idx)] tier")
            }
        }
    }

    func testConformanceSiliconDieHeatmap() throws {
        let root = try Self.loadJSON("conformance-tests", "silicon-die-heatmap.json")

        for tc in root["mapCases"] as! [[String: Any]] {
            let load = tc["loadPercent"] as? Double
            let expected = tc["expected"] as! [String: Any]
            let actual = SiliconDieHeatmapMapper.map(load)

            XCTAssertEqual(actual.normalizedLoad, expected["normalizedLoad"] as! Double, accuracy: 1e-6)
            XCTAssertEqual(actual.relativeLuminance, expected["relativeLuminance"] as! Double, accuracy: 1e-6)
            assertRgb(expected["fillColor"] as! [Int], actual.fillColor)
            assertRgb(expected["borderColor"] as! [Int], actual.borderColor)
            assertRgb(expected["textColor"] as! [Int], actual.textColor)
            XCTAssertEqual(actual.glowOpacity, expected["glowOpacity"] as! Double, accuracy: 1e-6)
        }

        for gc in root["gridCases"] as! [[String: Any]] {
            let input = gc["input"] as! [String: Any]
            let expected = gc["expected"] as! [String: Any]
            let actual = SiliconDieHeatmapMapper.computeGrid(
                tileCount: input["tileCount"] as! Int,
                availableWidth: input["availableWidth"] as! Double,
                availableHeight: input["availableHeight"] as! Double
            )
            XCTAssertEqual(actual.columns, expected["columns"] as! Int)
            XCTAssertEqual(actual.rows, expected["rows"] as! Int)
        }
    }

    func testConformanceTelemetryFormatterAndTooltips() throws {
        let root = try Self.loadJSON("conformance-tests", "telemetry-formatter.json")

        for c in root["percentCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.percent(c["value"] as? Double, decimals: c["decimals"] as! Int), c["expected"] as? String)
        }
        for c in root["temperatureCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.temperature(c["value"] as? Double), c["expected"] as? String)
        }
        for c in root["wattsCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.watts(c["value"] as? Double), c["expected"] as? String)
        }
        for c in root["gpuPowerCases"] as! [[String: Any]] {
            XCTAssertEqual(
                TelemetryFormatter.gpuPower(
                    c["watts"] as? Double,
                    isSharedPackagePower: c["isSharedPackagePower"] as! Bool,
                    compact: c["compact"] as! Bool
                ),
                c["expected"] as? String
            )
        }
        for c in root["frequencyCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.frequencyMHz(c["value"] as? Double), c["expected"] as? String)
        }
        for c in root["bytesCases"] as! [[String: Any]] {
            let val = (c["value"] as? NSNumber)?.int64Value
            XCTAssertEqual(TelemetryFormatter.bytes(val), c["expected"] as? String)
        }
        for c in root["megabytesCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.megabytes(c["value"] as? Double), c["expected"] as? String)
        }
        for c in root["bytesPerSecCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.bytesPerSec(c["value"] as? Double), c["expected"] as? String)
        }
        for c in root["networkRateCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.networkRate(c["value"] as? Double), c["expected"] as? String)
        }
        for c in root["rpmCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.rpm(c["value"] as? Double), c["expected"] as? String)
        }
        for c in root["uptimeCases"] as! [[String: Any]] {
            XCTAssertEqual(TelemetryFormatter.uptime(c["seconds"] as? Double), c["expected"] as? String)
        }
        for c in root["coreTooltipCases"] as! [[String: Any]] {
            let s = parseCoreSample(c["sample"] as! [String: Any])
            XCTAssertEqual(CoreTooltipFormatter.format(s), c["expected"] as? String)
        }
    }

    func testConformanceClassifiersAndLayout() throws {
        let root = try Self.loadJSON("conformance-tests", "classifiers-and-layout.json")

        for c in root["layoutModeCases"] as! [[String: Any]] {
            XCTAssertEqual(LayoutModeResolver.resolve(width: c["width"] as! Double).rawValue, c["expected"] as? String)
        }
        for c in root["coreMatrixColumnCases"] as! [[String: Any]] {
            XCTAssertEqual(LayoutModeResolver.resolveCoreMatrixColumns(width: c["width"] as! Double, tileCount: c["tileCount"] as! Int), c["expected"] as! Int)
        }
        for c in root["tempSeverityCases"] as! [[String: Any]] {
            XCTAssertEqual(ThermalThresholdClassifier.classifyTemperature(c["tempC"] as? Double).rawValue, c["expected"] as? String)
        }
        for c in root["loadSeverityCases"] as! [[String: Any]] {
            XCTAssertEqual(ThermalThresholdClassifier.classifyLoad(c["percent"] as? Double).rawValue, c["expected"] as? String)
        }
        for c in root["thermalBarRatioCases"] as! [[String: Any]] {
            XCTAssertEqual(ThermalThresholdClassifier.computeThermalBarRatio(c["tempC"] as? Double), c["expected"] as! Double, accuracy: 1e-6)
        }
        for c in root["tileDensityCases"] as! [[String: Any]] {
            let tileId = DashboardTileId(rawValue: c["tileId"] as! String)!
            XCTAssertEqual(TileDensityResolver.resolve(tileId: tileId, width: c["width"] as! Double, height: c["height"] as! Double).rawValue, c["expected"] as? String)
        }
        for c in root["integratedGpuCases"] as! [[String: Any]] {
            let name = c["gpuName"] as? String
            XCTAssertEqual(IntegratedGpuClassifier.isLikelyIntegratedGpu(name), c["expected"] as! Bool, "GPU name: \(name ?? "nil")")
        }
        for c in root["samplingIntervalCases"] as! [[String: Any]] {
            XCTAssertEqual(AppSettings.normalizeSamplingIntervalMs(c["inputMs"] as! Int), c["expectedMs"] as! Int)
        }
        for c in root["titlebarActionsCases"] as! [[String: Any]] {
            XCTAssertEqual(
                LayoutModeResolver.shouldShowTitlebarActions(
                    isWindowMiniStrip: c["isWindowMiniStrip"] as! Bool,
                    availableWidth: (c["availableWidth"] as! NSNumber).doubleValue,
                    requiredWidth: (c["requiredWidth"] as! NSNumber).doubleValue
                ),
                c["expected"] as! Bool
            )
        }
    }

    func testConformanceCoreAggregator() throws {
        let root = try Self.loadJSON("conformance-tests", "core-aggregator.json")

        for tc in root["cases"] as! [[String: Any]] {
            let threads = (tc["logicalThreads"] as! [[String: Any]]).map(parseCoreSample)
            let clocks = parseOptionalDoubles(tc["physicalCoreClocksMHz"])
            let temps = parseOptionalDoubles(tc["physicalCoreTempsC"])
            let powers = parseOptionalDoubles(tc["physicalCorePowersWatts"])
            let actual = CoreAggregator.aggregatePhysicalCores(
                logicalThreads: threads,
                physicalCoreCount: tc["physicalCoreCount"] as! Int,
                physicalCoreClocksMHz: clocks,
                physicalCoreTempsC: temps,
                physicalCorePowersWatts: powers
            )
            let expected = (tc["expected"] as! [[String: Any]]).map(parseCoreSample)
            XCTAssertEqual(actual.count, expected.count)
            for (a, e) in zip(actual, expected) {
                XCTAssertEqual(a.index, e.index)
                XCTAssertEqual(a.label, e.label)
                XCTAssertEqual(a.loadPercent, e.loadPercent, accuracy: 1e-6)
                assertOptionalDoubleEqual(a.clockMHz, e.clockMHz)
                assertOptionalDoubleEqual(a.temperatureC, e.temperatureC)
                assertOptionalDoubleEqual(a.powerWatts, e.powerWatts)
            }
        }
    }

    func testConformanceProcessQuery() throws {
        let root = try Self.loadJSON("conformance-tests", "process-query.json")
        let processes: [ProcessMetricsSnapshot] = (root["processes"] as! [[String: Any]]).map { p in
            ProcessMetricsSnapshot(
                pid: p["pid"] as! Int,
                parentPid: p["parentPid"] as? Int,
                name: p["name"] as! String,
                cpuPercent: p["cpuPercent"] as! Double,
                workingSetBytes: (p["workingSetBytes"] as! NSNumber).int64Value,
                privateBytes: (p["privateBytes"] as! NSNumber).int64Value,
                diskBytesPerSec: p["diskBytesPerSec"] as! Double,
                gpuPercent: p["gpuPercent"] as? Double,
                threadCount: p["threadCount"] as! Int,
                handleCount: p["handleCount"] as! Int,
                uptimeSeconds: p["uptimeSeconds"] as? Double,
                isExited: p["isExited"] as! Bool
            )
        }

        for c in root["cycleCases"] as! [[String: Any]] {
            let current = ProcessSortColumn(rawValue: c["current"] as! String)!
            XCTAssertEqual(ProcessQueryEngine.cycleSort(current, delta: c["delta"] as! Int).rawValue, c["expected"] as? String)
        }
        for c in root["columnMetaCases"] as! [[String: Any]] {
            let col = ProcessSortColumn(rawValue: c["column"] as! String)!
            XCTAssertEqual(ProcessQueryEngine.isDescendingByDefault(col), c["expectedDescending"] as! Bool)
            XCTAssertEqual(ProcessQueryEngine.columnLabel(col), c["expectedLabel"] as? String)
        }
        for c in root["filterSortCases"] as! [[String: Any]] {
            let query = c["query"] as? String
            let sort = ProcessSortColumn(rawValue: c["sortColumn"] as! String)!
            let expectedPids = c["expectedPids"] as! [Int]
            let actualPids = ProcessQueryEngine.filterAndSort(processes: processes, query: query, sortColumn: sort).map(\.pid)
            XCTAssertEqual(actualPids, expectedPids, "Query case \(c["name"] as! String)")
        }
    }

    func testConformanceHistoryStoreAndWindowBounds() throws {
        let hRoot = try Self.loadJSON("conformance-tests", "history-store.json")
        let rbExpected = hRoot["ringBuffer"] as! [String: Any]

        let rb = RingBuffer<Double?>(capacity: 4)
        rb.add(10.0)
        rb.add(20.0)
        rb.add(nil)
        rb.add(40.0)
        rb.add(50.0)
        assertOptionalDoubleArrayEqual(rb.toArray(), parseOptionalDoubles(rbExpected["afterWrap"])!)

        rb.resize(2)
        assertOptionalDoubleArrayEqual(rb.toArray(), parseOptionalDoubles(rbExpected["afterShrinkTo2"])!)

        rb.resize(5)
        rb.add(60.0)
        assertOptionalDoubleArrayEqual(rb.toArray(), parseOptionalDoubles(rbExpected["afterGrowTo5AndAdd60"])!)

        for wc in hRoot["windowCalculatorCases"] as! [[String: Any]] {
            let actual = HistoryWindowCalculator.sampleCountForWindow(
                historyWindowSeconds: wc["windowSeconds"] as! Double,
                samplingIntervalMs: wc["intervalMs"] as! Double
            )
            XCTAssertEqual(actual, wc["expectedCount"] as! Int)
        }

        // Verify TelemetryHistoryStore matches history-store.json sequence
        let store = TelemetryHistoryStore(samplingIntervalMs: 1000)
        let snap1 = SystemTelemetrySnapshot(
            timestampUtc: Date(timeIntervalSince1970: 0),
            uptimeSeconds: 10,
            processCount: 10,
            threadCount: 50,
            isElevated: true,
            hasHardwareSensors: true,
            cpu: CpuTelemetry(
                name: "CPU", totalLoadPercent: 25.0, clockMHz: 4000, packageTempC: 55, powerWatts: 20,
                physicalCoreCount: 2, logicalThreadCount: 2,
                logicalThreads: [CoreSample(index: 0, label: "T0", loadPercent: 30, clockMHz: 4000, temperatureC: 55), CoreSample(index: 1, label: "T1", loadPercent: 20, clockMHz: 4000, temperatureC: 54)],
                physicalCores: [CoreSample(index: 0, label: "C0", loadPercent: 30, clockMHz: 4000, temperatureC: 55), CoreSample(index: 1, label: "C1", loadPercent: 20, clockMHz: 4000, temperatureC: 54)]
            ),
            gpu: GpuTelemetry(name: "GPU", utilizationPercent: 40.0, coreClockMHz: 2000, temperatureC: 50, hotspotTempC: 55, powerWatts: 30, vramUsedMB: 1024, vramTotalMB: 8192, sharedMemoryUsedMB: 256),
            memory: MemoryTelemetry(usedGB: 8, totalGB: 32, availableGB: 24, committedGB: 10, commitLimitGB: 36, cachedGB: 4, usedPercent: 25.0),
            temperatures: [],
            powerCooling: PowerCoolingTelemetry(cpuPowerWatts: 20, gpuPowerWatts: 30, totalSystemWatts: nil, fans: [], battery: BatteryTelemetry(isPresent: false, chargePercent: nil, powerWatts: nil, isCharging: nil, statusText: nil)),
            storage: StorageTelemetry(totalReadBytesPerSec: 1000, totalWriteBytesPerSec: 2000, maxActivePercent: 5, drives: []),
            network: NetworkTelemetry(adapterName: "eth0", downloadBytesPerSec: 500, uploadBytesPerSec: 250, linkSpeedText: "1 Gbps", isConnected: true),
            npu: NpuTelemetry(isAvailable: true, name: "NPU", utilizationPercent: 60.0)
        )
        let snap2 = SystemTelemetrySnapshot(
            timestampUtc: snap1.timestampUtc,
            uptimeSeconds: snap1.uptimeSeconds,
            processCount: snap1.processCount,
            threadCount: snap1.threadCount,
            isElevated: snap1.isElevated,
            hasHardwareSensors: snap1.hasHardwareSensors,
            cpu: CpuTelemetry(
                name: "CPU", totalLoadPercent: 120.0, clockMHz: 4000, packageTempC: 55, powerWatts: 20,
                physicalCoreCount: 2, logicalThreadCount: 1,
                logicalThreads: [CoreSample(index: 0, label: "T0", loadPercent: 85, clockMHz: 4200, temperatureC: 60)],
                physicalCores: [CoreSample(index: 0, label: "C0", loadPercent: 85, clockMHz: 4200, temperatureC: 60)]
            ),
            gpu: GpuTelemetry(name: "GPU", utilizationPercent: nil, coreClockMHz: 2000, temperatureC: 50, hotspotTempC: 55, powerWatts: 30, vramUsedMB: 1024, vramTotalMB: 8192, sharedMemoryUsedMB: 256),
            memory: snap1.memory,
            temperatures: [],
            powerCooling: snap1.powerCooling,
            storage: StorageTelemetry(totalReadBytesPerSec: -5, totalWriteBytesPerSec: 4000, maxActivePercent: 5, drives: []),
            network: snap1.network,
            npu: NpuTelemetry(isAvailable: false, name: nil, utilizationPercent: 99.0)
        )
        store.recordSnapshot(snap1)
        store.recordSnapshot(snap2)

        let hs = hRoot["historyStore"] as! [String: Any]
        let before = hs["beforeResize"] as! [String: Any]
        XCTAssertEqual(store.capacity, before["capacity"] as! Int)
        assertOptionalDoubleArrayEqual(store.getCpuHistory(), parseOptionalDoubles(before["cpu"])!)
        assertOptionalDoubleArrayEqual(store.getGpuHistory(), parseOptionalDoubles(before["gpu"])!)
        assertOptionalDoubleArrayEqual(store.getStorageReadHistory(), parseOptionalDoubles(before["storageRead"])!)
        assertOptionalDoubleArrayEqual(store.getStorageWriteHistory(), parseOptionalDoubles(before["storageWrite"])!)
        assertOptionalDoubleArrayEqual(store.getNpuHistory(), parseOptionalDoubles(before["npu"])!)
        assertOptionalDoubleArrayEqual(store.getPhysicalCoreHistory(0), parseOptionalDoubles(before["physCore0"])!)
        assertOptionalDoubleArrayEqual(store.getPhysicalCoreHistory(1), parseOptionalDoubles(before["physCore1"])!)

        store.resizeForInterval(500)
        XCTAssertEqual(store.capacity, hs["capacityAt500ms"] as! Int)
        store.resizeForInterval(2000)
        XCTAssertEqual(store.capacity, hs["capacityAt2000ms"] as! Int)
        assertOptionalDoubleArrayEqual(store.getCpuHistory(), parseOptionalDoubles(hs["cpuAfterResize"])!)

        let wbRoot = try Self.loadJSON("conformance-tests", "window-bounds.json")
        for c in wbRoot["cases"] as! [[String: Any]] {
            let input = c["input"] as! [String: Any]
            let expected = c["expected"] as! [String: Any]
            let actual = WindowBoundsClamper.clamp(
                savedLeft: input["savedLeft"] as? Double,
                savedTop: input["savedTop"] as? Double,
                savedWidth: input["savedWidth"] as! Double,
                savedHeight: input["savedHeight"] as! Double,
                virtualLeft: input["virtualLeft"] as! Double,
                virtualTop: input["virtualTop"] as! Double,
                virtualWidth: input["virtualWidth"] as! Double,
                virtualHeight: input["virtualHeight"] as! Double
            )
            XCTAssertEqual(actual.left, expected["left"] as! Double, accuracy: 1e-6)
            XCTAssertEqual(actual.top, expected["top"] as! Double, accuracy: 1e-6)
            XCTAssertEqual(actual.width, expected["width"] as! Double, accuracy: 1e-6)
            XCTAssertEqual(actual.height, expected["height"] as! Double, accuracy: 1e-6)
        }
    }

    func testMockSnapshotsLoadCleanly() throws {
        let fixtures: [(String, Bool)] = [
            ("nominal-desktop.json", false),
            ("peak-npu-load.json", true),
            ("missing-sensors.json", false),
            ("apple-silicon-unified.json", true)
        ]

        for (fileName, expectedNpu) in fixtures {
            let url = try Self.resolveSharedURL("mock-snapshots", fileName)
            let loaded = try MockSnapshotLoader.load(from: url)
            XCTAssertEqual(loaded.snapshot.npu.isAvailable, expectedNpu, "Fixture \(fileName)")
            XCTAssertFalse(loaded.processes.isEmpty, "Fixture \(fileName)")
            let plan = BentoGridPackingSolver.solve(viewportWidth: 1240, viewportHeight: 746, includeNpu: loaded.snapshot.npu.isAvailable)
            XCTAssertEqual(plan.placements.count, expectedNpu ? 7 : 6)
        }
    }

    func testConformanceRemoteProtocol() throws {
        let root = try Self.loadJSON("conformance-tests", "remote-protocol.json")
        XCTAssertEqual(TesselWireConstants.protocolVersion, root["protocolVersion"] as? Int)
        XCTAssertEqual(TesselWireConstants.defaultPort, root["defaultPort"] as? Int)
        XCTAssertEqual(TesselWireConstants.maxFramePayloadBytes, root["maxFramePayloadBytes"] as? Int)

        for prim in root["cborPrimitives"] as! [[String: Any]] {
            let kind = prim["kind"] as! String
            let expectedHex = prim["expectedHex"] as! String
            let val: CborValue
            switch kind {
            case "null": val = .null
            case "bool": val = .bool(prim["value"] as! Bool)
            case "uint": val = .uint((prim["value"] as! NSNumber).uint64Value)
            case "int": val = .fromInt64((prim["value"] as! NSNumber).int64Value)
            case "float64": val = .float64((prim["value"] as! NSNumber).doubleValue)
            case "text": val = .text(prim["value"] as! String)
            case "intmap-sorted": val = .intMap([10: .text("b"), 2: .fromInt(7), 0: .bool(true)])
            default:
                XCTFail("Unknown CBOR primitive kind \(kind)")
                return
            }

            let encoded = try CborCodec.encode(val)
            XCTAssertEqual(Self.hexString(encoded), expectedHex, "Primitive \(prim["name"] ?? "")")
            let decoded = try CborCodec.decode(encoded)
            XCTAssertEqual(Self.hexString(try CborCodec.encode(decoded)), expectedHex)
        }

        var parsedManifest: ServerManifestMessage?
        var parsedTick: TelemetryTickMessage?

        for wf in root["wireFrames"] as! [[String: Any]] {
            let expectedHex = wf["frameHex"] as! String
            let raw = Self.dataFromHex(expectedHex)
            let (header, payload) = try TesselWireCodec.decodeFrame(raw)
            XCTAssertEqual(Int(header.rawMessageType), wf["msgType"] as? Int)
            guard let msgType = header.messageType else {
                XCTFail("Unknown message type \(header.rawMessageType)")
                return
            }

            let reEncoded: Data
            switch msgType {
            case .clientHello: reEncoded = try TesselWireCodec.encodeClientHello(try TesselWireCodec.decodeClientHello(payload))
            case .serverManifest:
                let m = try TesselWireCodec.decodeServerManifest(payload)
                parsedManifest = m
                reEncoded = try TesselWireCodec.encodeServerManifest(m)
            case .setCadence: reEncoded = try TesselWireCodec.encodeSetCadence(try TesselWireCodec.decodeSetCadence(payload))
            case .telemetryTick:
                let t = try TesselWireCodec.decodeTelemetryTick(payload)
                parsedTick = t
                reEncoded = try TesselWireCodec.encodeTelemetryTick(t)
            case .processSubscribe: reEncoded = try TesselWireCodec.encodeProcessSubscribe(try TesselWireCodec.decodeProcessSubscribe(payload))
            case .processUnsubscribe:
                _ = try TesselWireCodec.decodeProcessUnsubscribe(payload)
                reEncoded = try TesselWireCodec.encodeProcessUnsubscribe()
            case .processListTick: reEncoded = try TesselWireCodec.encodeProcessListTick(try TesselWireCodec.decodeProcessListTick(payload))
            case .singleProcessTick: reEncoded = try TesselWireCodec.encodeSingleProcessTick(try TesselWireCodec.decodeSingleProcessTick(payload))
            case .ping: reEncoded = try TesselWireCodec.encodePing(try TesselWireCodec.decodePing(payload))
            case .pong: reEncoded = try TesselWireCodec.encodePong(try TesselWireCodec.decodePong(payload))
            case .error: reEncoded = try TesselWireCodec.encodeError(try TesselWireCodec.decodeError(payload))
            }

            XCTAssertEqual(Self.hexString(reEncoded), expectedHex, "Wire frame \(wf["name"] ?? "")")
        }

        let manifest = try XCTUnwrap(parsedManifest)
        let tick = try XCTUnwrap(parsedTick)
        let reassembled = RemoteSnapshotReassembler.reassemble(manifest: manifest, tick: tick)
        XCTAssertEqual(reassembled.cpu.name, "AMD Ryzen 9 7950X")
        XCTAssertEqual(reassembled.cpu.physicalCores.count, 2)
        XCTAssertEqual(reassembled.cpu.physicalCores[0].label, "C0")
        XCTAssertEqual(reassembled.memory.totalGB, 64.0, accuracy: 1e-6)
        XCTAssertEqual(reassembled.storage.drives[0].name, "nvme0n1")
        XCTAssertEqual(reassembled.powerCooling.fans[0].name, "CPU Fan")

        let compat = root["unknownKeyForwardCompat"] as! [String: Any]
        let pong = try TesselWireCodec.decodePong(Self.dataFromHex(compat["payloadHex"] as! String))
        XCTAssertEqual(pong.seq, (compat["expectedSeq"] as! NSNumber).uint64Value)
        XCTAssertEqual(pong.sentUnixMs, (compat["expectedSentUnixMs"] as! NSNumber).int64Value)

        for bad in root["invalidInputs"] as! [[String: Any]] {
            let kind = bad["kind"] as! String
            let bytes = Self.dataFromHex(bad["hex"] as! String)
            if kind == "cbor" {
                XCTAssertThrowsError(try CborCodec.decode(bytes), "Expected CBOR error for \(bad["name"] ?? "")")
            } else {
                XCTAssertThrowsError(try TesselWireCodec.decodeFrame(bytes), "Expected frame error for \(bad["name"] ?? "")")
            }
        }

        for ep in root["endpointCases"] as! [[String: Any]] {
            let parsed = RemoteEndpointHelpers.parseEndpoint(ep["input"] as? String)
            let expectedValid = ep["valid"] as! Bool
            XCTAssertEqual(parsed != nil, expectedValid)
            if let parsed, expectedValid {
                XCTAssertEqual(parsed.host, ep["host"] as? String)
                XCTAssertEqual(parsed.port, ep["port"] as? Int)
            }
        }

        let expectedBackoff = root["reconnectBackoffMs"] as! [Int]
        for (i, exp) in expectedBackoff.enumerated() {
            XCTAssertEqual(RemoteEndpointHelpers.computeReconnectBackoffMs(attempt: i), exp)
        }

        let fp = root["fingerprintNormalize"] as! [String: Any]
        XCTAssertEqual(RemoteEndpointHelpers.normalizeFingerprint(fp["input"] as? String), fp["expected"] as? String)
        XCTAssertEqual(RemoteEndpointHelpers.normalizeFingerprint(fp["compactInput"] as? String), fp["expected"] as? String)
    }

    func testConformancePaneWorkspace() throws {
        let root = try Self.loadJSON("conformance-tests", "pane-workspace.json")
        XCTAssertEqual(PaneWorkspaceEngine.minSplitRatio, root["minSplitRatio"] as! Double, accuracy: 1e-6)
        XCTAssertEqual(PaneWorkspaceEngine.maxSplitRatio, root["maxSplitRatio"] as! Double, accuracy: 1e-6)
        XCTAssertEqual(PaneWorkspaceEngine.splitterThickness, root["splitterThickness"] as! Double, accuracy: 1e-6)
        XCTAssertEqual(PaneWorkspaceEngine.paneHeaderHeight, root["paneHeaderHeight"] as! Double, accuracy: 1e-6)

        for scenario in root["scenarios"] as! [[String: Any]] {
            let w = scenario["viewportWidth"] as! Double
            let h = scenario["viewportHeight"] as! Double
            var state = WorkspaceState.createDefaultLocal()

            for step in scenario["steps"] as! [[String: Any]] {
                let op = step["op"] as! String
                switch op {
                case "init":
                    state = .createDefaultLocal()
                case "open":
                    state = PaneWorkspaceEngine.openOrFocusDevice(
                        state: state,
                        deviceId: step["deviceId"] as! String,
                        viewportWidth: w,
                        viewportHeight: h,
                        invertAxis: step["invertAxis"] as! Bool
                    )
                case "focusDir":
                    let dir = PaneDirection(rawValue: step["direction"] as! String)!
                    state = PaneWorkspaceEngine.focusDirection(state: state, direction: dir, viewportWidth: w, viewportHeight: h)
                case "moveStructural":
                    let dir = PaneDirection(rawValue: step["direction"] as! String)!
                    state = PaneWorkspaceEngine.moveStructural(state: state, direction: dir, viewportWidth: w, viewportHeight: h)
                case "resizeFocused":
                    state = PaneWorkspaceEngine.resizeFocused(state: state, deltaRatio: step["delta"] as! Double)
                case "toggleMaximize":
                    state = PaneWorkspaceEngine.toggleMaximize(state: state)
                case "closeFocused":
                    state = PaneWorkspaceEngine.closeFocusedPane(state: state)
                default:
                    XCTFail("Unknown workspace op \(op)")
                    return
                }

                let expected = step["expected"] as! [String: Any]
                XCTAssertEqual(state.focusedPaneId, expected["focusedPaneId"] as? String)
                XCTAssertEqual(state.maximizedPaneId, expected["maximizedPaneId"] as? String)
                XCTAssertEqual(state.showPaneHeaders, expected["showPaneHeaders"] as? Bool)

                let plan = PaneWorkspaceEngine.computeLayout(state: state, width: w, height: h)
                let expPanes = expected["panes"] as! [[String: Any]]
                XCTAssertEqual(plan.panes.count, expPanes.count)
                for (actual, exp) in zip(plan.panes, expPanes) {
                    XCTAssertEqual(actual.paneId, exp["paneId"] as? String)
                    XCTAssertEqual(actual.deviceId, exp["deviceId"] as? String)
                    XCTAssertEqual(actual.x, exp["x"] as! Double, accuracy: 1e-3)
                    XCTAssertEqual(actual.y, exp["y"] as! Double, accuracy: 1e-3)
                    XCTAssertEqual(actual.width, exp["width"] as! Double, accuracy: 1e-3)
                    XCTAssertEqual(actual.height, exp["height"] as! Double, accuracy: 1e-3)
                    XCTAssertEqual(actual.isFocused, exp["isFocused"] as? Bool)
                    XCTAssertEqual(actual.isMaximized, exp["isMaximized"] as? Bool)
                }

                let expSplitters = expected["splitters"] as! [[String: Any]]
                XCTAssertEqual(plan.splitters.count, expSplitters.count)
                for (actual, exp) in zip(plan.splitters, expSplitters) {
                    XCTAssertEqual(actual.splitId, exp["splitId"] as? String)
                    XCTAssertEqual(actual.axis.rawValue, exp["axis"] as? String)
                    XCTAssertEqual(actual.x, exp["x"] as! Double, accuracy: 1e-3)
                    XCTAssertEqual(actual.y, exp["y"] as! Double, accuracy: 1e-3)
                    XCTAssertEqual(actual.width, exp["width"] as! Double, accuracy: 1e-3)
                    XCTAssertEqual(actual.height, exp["height"] as! Double, accuracy: 1e-3)
                }
            }
        }
    }

    private static func hexString(_ data: Data) -> String {
        data.map { String(format: "%02x", $0) }.joined()
    }

    func testConformanceAgentDeployment() throws {
        let root = try Self.loadJSON("conformance-tests", "agent-deployment.json")

        for c in root["versionUpdateCases"] as! [[String: Any]] {
            XCTAssertEqual(
                AgentVersionComparer.isUpdateAvailable(
                    agentVersion: c["agentVersion"] as? String,
                    appVersion: c["appVersion"] as? String
                ),
                c["expectedUpdateAvailable"] as! Bool
            )
        }

        for c in root["assetNameCases"] as! [[String: Any]] {
            let expected = c["expected"] as? String
            XCTAssertEqual(
                RemoteAgentDeployer.buildReleaseAssetName(
                    osKind: c["osKind"] as! String,
                    arch: c["arch"] as! String,
                    version: c["version"] as! String
                ),
                expected
            )
        }

        for c in root["statusParseCases"] as! [[String: Any]] {
            let actual = try XCTUnwrap(RemoteAgentDeployer.parseAgentStatusOutput(c["stdout"] as! String))
            let exp = c["expected"] as! [String: Any]
            XCTAssertEqual(actual.hostname, exp["hostname"] as? String)
            XCTAssertEqual(actual.agentId, exp["agentId"] as? String)
            XCTAssertEqual(actual.port, exp["port"] as? Int)
            XCTAssertEqual(actual.fingerprintSha256, exp["fingerprintSha256"] as? String)
            XCTAssertEqual(actual.token, exp["token"] as? String)
        }

        for c in root["sha256SumsCases"] as! [[String: Any]] {
            let actual = RemoteAgentDeployer.parseSha256Sums(c["content"] as! String)
            let exp = c["expectedEntries"] as! [String: String]
            for (k, v) in exp {
                XCTAssertEqual(actual[k], v)
            }
        }

        for c in root["authThrottleCases"] as! [[String: Any]] {
            let eval = AuthThrottlePolicy.evaluate(failureCount: c["failureCount"] as! Int)
            XCTAssertEqual(eval.delayMs, c["expectedDelayMs"] as! Int)
            XCTAssertEqual(eval.isRateLimited, c["expectedRateLimited"] as! Bool)
        }

        // Verify POSIX & Windows SSH install script invariants (LF-only, status-before-start, root/sudo/systemd, firewall warning)
        let posixScript = RemoteAgentDeployer.buildPosixSshInstallScript(version: "0.2.0", agentPort: 8483)
        // Inspect UTF-8 bytes directly because Swift treats "\r\n" as a single grapheme cluster in String.contains("\r")
        XCTAssertFalse(posixScript.utf8.contains(UInt8(ascii: "\r")))
        XCTAssertTrue(posixScript.hasSuffix("\n"))
        XCTAssertTrue(posixScript.contains("WORK_DIR=$(mktemp -d)"))
        XCTAssertFalse(posixScript.contains("TMPDIR="))
        XCTAssertTrue(posixScript.contains("[ -d /run/systemd/system ]"))
        XCTAssertTrue(posixScript.contains("CAN_ELEVATE=1"))
        XCTAssertTrue(posixScript.contains("groupadd --system tessel-agent"))
        XCTAssertTrue(posixScript.contains("su -s /bin/sh tessel-agent -c"))
        XCTAssertTrue(posixScript.contains("TESSEL_FIREWALL_BLOCKED="))

        let systemdStatusRange = try XCTUnwrap(posixScript.range(of: "/usr/local/bin/tessel-agent status --port 8483 --config-dir /var/lib/tessel-agent"))
        let systemdRestartRange = try XCTUnwrap(posixScript.range(of: "systemctl restart tessel-agent"))
        XCTAssertLessThan(systemdStatusRange.lowerBound, systemdRestartRange.lowerBound)

        let userStatusRange = try XCTUnwrap(posixScript.range(of: "\"$HOME/.local/bin/tessel-agent\" status --port 8483"))
        let userNohupRange = try XCTUnwrap(posixScript.range(of: "nohup \"$HOME/.local/bin/tessel-agent\" --port 8483"))
        XCTAssertLessThan(userStatusRange.lowerBound, userNohupRange.lowerBound)

        let macUnloadRange = try XCTUnwrap(posixScript.range(of: "launchctl unload \"$PLIST\""))
        let macStatusRange = try XCTUnwrap(posixScript.range(of: "\"$HOME/.local/bin/tessel-agent\" status --port 8483", options: .backwards))
        let macLoadRange = try XCTUnwrap(posixScript.range(of: "launchctl load -w \"$PLIST\""))
        XCTAssertLessThan(macUnloadRange.lowerBound, macStatusRange.lowerBound)
        XCTAssertLessThan(macStatusRange.lowerBound, macLoadRange.lowerBound)

        let winScript = RemoteAgentDeployer.buildWindowsSshPowerShellScript(version: "0.2.0", agentPort: 8483)
        let winStatusRange = try XCTUnwrap(winScript.range(of: "& $exe status --port 8483 --config-dir $configDir"))
        let winTaskRange = try XCTUnwrap(winScript.range(of: "Start-ScheduledTask -TaskName 'TesselHeadlessAgent'"))
        let winProcRange = try XCTUnwrap(winScript.range(of: "Start-Process -FilePath $exe"))
        XCTAssertLessThan(winStatusRange.lowerBound, winTaskRange.lowerBound)
        XCTAssertLessThan(winStatusRange.lowerBound, winProcRange.lowerBound)

        XCTAssertEqual(RemoteAgentDeployer.parseFirewallWarning("ok\nTESSEL_FIREWALL_BLOCKED=ufw\n"), "ufw")
        XCTAssertEqual(RemoteAgentDeployer.parseFirewallWarning("TESSEL_FIREWALL_BLOCKED=firewalld\r\n"), "firewalld")
        XCTAssertNil(RemoteAgentDeployer.parseFirewallWarning("Hostname: box\nAgent ID: linux-1\n"))
    }

    func testDesignTokensThemesAndAccentsMatchThemeCatalog() throws {
        let root = try Self.loadJSON("design-tokens.json")
        let themes = root["themes"] as! [String: [String: Any]]
        let accents = root["accents"] as! [String: [String: Any]]

        for theme in ThemeCatalog.themes {
            let token = themes[theme.tokenKey]!
            XCTAssertEqual(token["displayName"] as! String, theme.displayName)
            XCTAssertEqual(token["isLight"] as! Bool, theme.isLight)
            XCTAssertEqual(token["canvas"] as! String, theme.canvasHex)
            XCTAssertEqual(token["cardSurface"] as! String, theme.cardSurfaceHex)
            XCTAssertEqual(token["secondarySurface"] as! String, theme.secondarySurfaceHex)
            XCTAssertEqual(token["elevatedSurface"] as! String, theme.elevatedSurfaceHex)
            XCTAssertEqual(token["hairlineBorder"] as! String, theme.hairlineBorderHex)
            XCTAssertEqual(token["activeBorder"] as! String, theme.activeBorderHex)
            XCTAssertEqual(token["primaryText"] as! String, theme.primaryTextHex)
            XCTAssertEqual(token["secondaryText"] as! String, theme.secondaryTextHex)
            XCTAssertEqual(token["mutedText"] as! String, theme.mutedTextHex)
            XCTAssertEqual(token["modalScrim"] as! String, theme.modalScrimHex)
            XCTAssertEqual(token["logoInnerAccent"] as! String, theme.logoInnerAccentHex)
        }

        for accent in ThemeCatalog.accents {
            let token = accents[accent.tokenKey]!
            XCTAssertEqual(token["displayName"] as! String, accent.displayName)
            XCTAssertEqual(token["darkHex"] as! String, accent.darkHex)
            XCTAssertEqual(token["darkFillHex"] as! String, accent.darkFillHex)
            XCTAssertEqual(token["lightHex"] as! String, accent.lightHex)
            XCTAssertEqual(token["lightFillHex"] as! String, accent.lightFillHex)
        }

        // Verify canonical interactive control geometry tokens
        let controls = root["controls"] as! [String: [String: Any]]
        let toggleSwitch = controls["toggleSwitch"]!
        XCTAssertEqual(ObsidianDesignTokens.toggleSwitchTrackWidth, toggleSwitch["trackWidth"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ObsidianDesignTokens.toggleSwitchTrackHeight, toggleSwitch["trackHeight"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ObsidianDesignTokens.toggleSwitchTrackCornerRadius, toggleSwitch["trackCornerRadius"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ObsidianDesignTokens.toggleSwitchThumbDiameter, toggleSwitch["thumbDiameter"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ObsidianDesignTokens.toggleSwitchThumbInset, toggleSwitch["thumbInset"] as! Double, accuracy: 1e-9)

        let toggleChip = controls["toggleChip"]!
        XCTAssertEqual(ObsidianDesignTokens.toggleChipCornerRadius, toggleChip["cornerRadius"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ObsidianDesignTokens.toggleChipIndicatorDiameter, toggleChip["indicatorDiameter"] as! Double, accuracy: 1e-9)

        let settingsRow = controls["settingsRow"]!
        XCTAssertEqual(ObsidianDesignTokens.settingsGroupCornerRadius, settingsRow["groupCornerRadius"] as! Double, accuracy: 1e-9)
        XCTAssertEqual(ObsidianDesignTokens.settingsRowCornerRadius, settingsRow["rowCornerRadius"] as! Double, accuracy: 1e-9)
    }

    func testConformanceCommandPalette() throws {
        let root = try Self.loadJSON("conformance-tests", "command-palette.json")
        for tc in root["searchCases"] as! [[String: Any]] {
            let query = tc["query"] as! String
            let recent = tc["recentIds"] as! [String]
            let results = CommandPaletteEngine.search(query: query, recentCommandIds: recent)

            if (tc["expectEmpty"] as? Bool) == true {
                XCTAssertTrue(results.isEmpty)
                continue
            }

            let expectedTop = tc["expectedTopIds"] as! [String]
            XCTAssertGreaterThanOrEqual(results.count, expectedTop.count)
            for (idx, expId) in expectedTop.enumerated() {
                XCTAssertEqual(results[idx].id, expId)
            }
        }
    }

    func testConformanceShortcutsAndSettings() throws {
        let root = try Self.loadJSON("conformance-tests", "shortcuts-and-settings.json")

        for tc in root["shortcutParseCases"] as! [[String: Any]] {
            let input = tc["input"] as! String
            let expectedValid = tc["valid"] as! Bool
            let parsed = ShortcutChord.parse(input)
            XCTAssertEqual(parsed != nil, expectedValid)
            if let chord = parsed {
                XCTAssertEqual(chord.toCanonicalString(), tc["canonical"] as! String)
                XCTAssertEqual(chord.formatForWindows(), tc["windowsDisplay"] as! String)
                XCTAssertEqual(chord.formatForMacOS(), tc["macosDisplay"] as! String)
            }
        }

        let defaults = ShortcutMap.createDefaults()
        for tc in root["shortcutConflictCases"] as! [[String: Any]] {
            let cmdId = tc["commandId"] as! String
            let chord = ShortcutChord.parse(tc["chord"] as! String)!
            let expected = tc["expectedConflictId"] as? String
            XCTAssertEqual(defaults.findConflict(for: cmdId, chord: chord), expected)
        }

        for tc in root["temperatureUnitCases"] as! [[String: Any]] {
            let tempC = tc["tempC"] as? Double
            let unit = TemperatureUnit(rawValue: tc["unit"] as! String)!
            XCTAssertEqual(TelemetryFormatter.temperature(tempC, unit: unit), tc["expected"] as! String)
        }

        for tc in root["networkUnitCases"] as! [[String: Any]] {
            let bps = tc["bytesPerSec"] as? Double
            let unit = NetworkUnit(rawValue: tc["unit"] as! String)!
            XCTAssertEqual(TelemetryFormatter.networkRate(bps, unit: unit), tc["expected"] as! String)
        }

        for tc in root["customThresholdCases"] as! [[String: Any]] {
            let kind = tc["kind"] as! String
            let val = tc["value"] as! Double
            let warm = tc["warm"] as! Double
            let hot = tc["hot"] as! Double
            let expected = MetricSeverity(rawValue: tc["expected"] as! String)!
            let actual = kind == "temp"
                ? ThermalThresholdClassifier.classifyTemperature(val, warmThreshold: warm, hotThreshold: hot)
                : ThermalThresholdClassifier.classifyLoad(val, warmThreshold: warm, hotThreshold: hot)
            XCTAssertEqual(actual, expected)
        }

        for tc in root["visibleTilePackingCases"] as! [[String: Any]] {
            let w = tc["width"] as! Double
            let h = tc["height"] as! Double
            let tiles = (tc["visibleTiles"] as! [String]).map { DashboardTileId(rawValue: $0)! }
            let expectedDisp = PackingDisposition(rawValue: tc["expectedDisposition"] as! String)!
            let plan = BentoGridPackingSolver.solveVisible(viewportWidth: w, viewportHeight: h, visibleTiles: tiles)
            XCTAssertEqual(plan.disposition, expectedDisp)
            XCTAssertEqual(plan.placements.count, tiles.count)

            var totalArea = 0.0
            for i in 0..<plan.placements.count {
                let a = plan.placements[i]
                XCTAssertGreaterThan(a.width, 0)
                XCTAssertGreaterThan(a.height, 0)
                totalArea += a.width * a.height
                for j in (i + 1)..<plan.placements.count {
                    let b = plan.placements[j]
                    let overlaps = a.x < b.x + b.width - 0.001 &&
                                   a.x + a.width > b.x + 0.001 &&
                                   a.y < b.y + b.height - 0.001 &&
                                   a.y + a.height > b.y + 0.001
                    XCTAssertFalse(overlaps)
                }
            }
            XCTAssertEqual(totalArea, w * h, accuracy: 0.5)
        }
    }

    func testConformanceNotificationsAndUpdates() throws {
        let root = try Self.loadJSON("conformance-tests", "notifications-and-updates.json")

        for tc in root["semverCompareCases"] as! [[String: Any]] {
            let actual = ReleaseUpdateEvaluator.compareSemVer(tc["left"] as? String, tc["right"] as? String)
            XCTAssertEqual(actual, tc["expectedSign"] as! Int)
        }

        for tc in root["checksumCases"] as! [[String: Any]] {
            let actual = ReleaseUpdateEvaluator.verifySha256Match(
                manifestText: tc["manifest"] as? String,
                fileName: tc["fileName"] as? String,
                actualSha256Hex: tc["actualSha256"] as? String
            )
            XCTAssertEqual(actual, tc["expectedMatch"] as! Bool)
        }

        for tc in root["assetNameCases"] as! [[String: Any]] {
            let actual = ReleaseUpdateEvaluator.expectedAssetName(
                version: tc["version"] as! String,
                platformKey: tc["platform"] as! String
            )
            XCTAssertEqual(actual, tc["expected"] as! String)
        }

        let baseTime = Date(timeIntervalSince1970: 1_798_545_600)
        for tc in root["notificationCooldownCases"] as! [[String: Any]] {
            let evaluator = NotificationEvaluator()
            var settings = AppSettings()
            settings.notificationsEnabled = tc["enabled"] as! Bool
            settings.notifyOnThermalAlert = tc["ruleEnabled"] as! Bool
            settings.notifyOnRemoteDisconnect = tc["ruleEnabled"] as! Bool
            settings.notificationCooldownSeconds = tc["cooldownSeconds"] as! Int

            for ev in tc["events"] as! [[String: Any]] {
                let kind = ev["kind"] as! String
                let targetId = ev["targetId"] as! String
                let now = baseTime.addingTimeInterval(ev["elapsedSeconds"] as! Double)
                let expectFire = ev["expectFire"] as! Bool

                let emitted: AppNotification?
                if kind == "thermal" {
                    settings.thermalAlertTempC = ev["thresholdC"] as! Double
                    emitted = evaluator.evaluateThermal(
                        settings: settings,
                        deviceId: targetId,
                        deviceDisplayName: "Local",
                        peakTempC: ev["tempC"] as? Double,
                        now: now
                    )
                } else {
                    let prev = parseRemoteState(ev["previousState"] as! String)
                    let next = parseRemoteState(ev["newState"] as! String)
                    emitted = evaluator.evaluateRemoteDisconnect(
                        settings: settings,
                        deviceId: targetId,
                        deviceDisplayName: "Server",
                        previousState: prev,
                        newState: next,
                        now: now
                    )
                }
                XCTAssertEqual(emitted != nil, expectFire)
            }
        }
    }

    private func parseRemoteState(_ raw: String) -> RemoteConnectionState {
        switch raw {
        case "Connected": return .connected
        case "Connecting": return .connecting
        case "Reconnecting": return .reconnecting
        case "AuthFailed": return .authFailed
        case "CertificateMismatch": return .certificateMismatch
        default: return .disconnected
        }
    }

    private static func dataFromHex(_ hex: String) -> Data {
        var bytes: [UInt8] = []
        bytes.reserveCapacity(hex.count / 2)
        var idx = hex.startIndex
        while idx < hex.endIndex {
            let next = hex.index(idx, offsetBy: 2)
            if let b = UInt8(hex[idx..<next], radix: 16) {
                bytes.append(b)
            }
            idx = next
        }
        return Data(bytes)
    }

    private func parseCoreSample(_ dict: [String: Any]) -> CoreSample {
        CoreSample(
            index: dict["index"] as! Int,
            label: dict["label"] as! String,
            loadPercent: dict["loadPercent"] as! Double,
            clockMHz: dict["clockMHz"] as? Double,
            temperatureC: dict["temperatureC"] as? Double,
            powerWatts: dict["powerWatts"] as? Double
        )
    }

    private func parseOptionalDoubles(_ raw: Any?) -> [Double?]? {
        guard let arr = raw as? [Any] else { return nil }
        return arr.map { elem -> Double? in
            if elem is NSNull { return nil }
            return elem as? Double
        }
    }

    private func assertRgb(_ expected: [Int], _ actual: RgbColor) {
        XCTAssertEqual(expected.count, 3)
        XCTAssertEqual(actual.r, UInt8(expected[0]))
        XCTAssertEqual(actual.g, UInt8(expected[1]))
        XCTAssertEqual(actual.b, UInt8(expected[2]))
    }

    private func assertOptionalDoubleEqual(_ a: Double?, _ b: Double?) {
        switch (a, b) {
        case (nil, nil):
            return
        case let (lhs?, rhs?):
            XCTAssertEqual(lhs, rhs, accuracy: 1e-6)
        default:
            XCTFail("Optional double mismatch: \(String(describing: a)) vs \(String(describing: b))")
        }
    }

    func testConformanceNetworkDiscovery() throws {
        let root = try Self.loadJSON("conformance-tests", "network-discovery.json")

        for tc in root["sshConfigCases"] as! [[String: Any]] {
            let actual = SshConfigParser.parse(tc["content"] as? String)
            let expectedArr = tc["expected"] as! [[String: Any]]
            XCTAssertEqual(actual.count, expectedArr.count)
            for (item, exp) in zip(actual, expectedArr) {
                XCTAssertEqual(item.displayName, exp["displayName"] as? String)
                XCTAssertEqual(item.host, exp["host"] as? String)
                XCTAssertEqual(item.username, exp["username"] as? String)
                XCTAssertEqual(item.port, exp["port"] as? Int)
                XCTAssertEqual(item.aliases, exp["aliases"] as! [String])
            }
        }

        for tc in root["sshBannerCases"] as! [[String: Any]] {
            XCTAssertEqual(
                SshBannerClassifier.classifyOsHint(tc["banner"] as? String),
                tc["expectedOsHint"] as! String
            )
        }

        for tc in root["arpTableCases"] as! [[String: Any]] {
            XCTAssertEqual(
                ArpTableParser.parseIpv4Neighbors(tc["output"] as? String),
                tc["expectedIps"] as! [String]
            )
        }

        for tc in root["subnetEnumerationCases"] as! [[String: Any]] {
            let targets = LanSubnetEnumerator.enumerateScanTargets(
                localIpv4: tc["localIp"] as? String,
                subnetMask: tc["subnetMask"] as? String,
                maxHosts: tc["maxHosts"] as! Int
            )
            let expectedCount = tc["expectedCount"] as! Int
            XCTAssertEqual(targets.count, expectedCount)
            if expectedCount > 0 {
                XCTAssertEqual(targets.first, tc["expectedFirst"] as? String)
                XCTAssertEqual(targets.last, tc["expectedLast"] as? String)
                for excluded in tc["mustNotContain"] as! [String] {
                    XCTAssertFalse(targets.contains(excluded))
                }
            }
        }

        for tc in root["manualSshTargetCases"] as! [[String: Any]] {
            let parsed = NetworkDiscoveryHelpers.parseManualSshTarget(tc["input"] as? String)
            let expectedValid = tc["valid"] as! Bool
            XCTAssertEqual(parsed != nil, expectedValid)
            if let p = parsed {
                XCTAssertEqual(p.host, tc["host"] as? String)
                XCTAssertEqual(p.username, tc["username"] as? String)
                XCTAssertEqual(p.sshPort, tc["sshPort"] as? Int)
            }
        }

        for tc in root["workstationNameCases"] as! [[String: Any]] {
            XCTAssertEqual(
                NetworkDiscoveryHelpers.cleanWorkstationName(tc["input"] as? String),
                tc["expected"] as! String
            )
        }

        for tc in root["hostMergeCases"] as! [[String: Any]] {
            let inputs = (tc["inputs"] as! [[String: Any]]).map { d in
                DiscoveredLanHost(
                    hostname: d["hostname"] as! String,
                    host: d["host"] as! String,
                    sshPort: d["sshPort"] as! Int,
                    osHint: d["osHint"] as! String,
                    sshUsername: d["sshUsername"] as? String,
                    source: d["source"] as! String,
                    aliases: d["aliases"] as! [String]
                )
            }
            let merged = LanHostMerger.merge(inputs)
            let expectedArr = tc["expected"] as! [[String: Any]]
            XCTAssertEqual(merged.count, expectedArr.count)
            for (item, exp) in zip(merged, expectedArr) {
                XCTAssertEqual(item.hostname, exp["hostname"] as? String)
                XCTAssertEqual(item.host, exp["host"] as? String)
                XCTAssertEqual(item.sshPort, exp["sshPort"] as? Int)
                XCTAssertEqual(item.osHint, exp["osHint"] as? String)
                XCTAssertEqual(item.sshUsername, exp["sshUsername"] as? String)
                XCTAssertEqual(item.source, exp["source"] as? String)
                XCTAssertEqual(item.aliases, exp["aliases"] as! [String])
            }
        }
    }

    private func assertOptionalDoubleArrayEqual(_ a: [Double?], _ b: [Double?]) {
        XCTAssertEqual(a.count, b.count)
        for (lhs, rhs) in zip(a, b) {
            assertOptionalDoubleEqual(lhs, rhs)
        }
    }
}
