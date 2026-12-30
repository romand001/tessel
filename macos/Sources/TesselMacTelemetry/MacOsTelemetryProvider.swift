import CTesselSensors
import Foundation
import TesselCore

/// Native unprivileged macOS hardware telemetry provider powered by Mach, `sysctl`, `IOKit`,
/// `getifaddrs`, `AppleSMC`, and runtime-resolved Apple Silicon `IOReport` / `IOHID` sensors.
/// Gracefully degrades any unavailable sensor (such as on virtualized CI runners or fanless Macs) to `nil`.
public final class MacOsTelemetryProvider: TelemetryProviding, @unchecked Sendable {
    private let lock = NSLock()
    private var topology = tessel_cpu_topology()
    private var ioreportCtx: OpaquePointer?
    private var initialized: Bool = false

    private var prevCpuTicks: [tessel_cpu_core_ticks] = []
    private var prevStorageByName: [String: (readBytes: UInt64, writeBytes: UInt64, busyNs: UInt64)] = [:]
    private var prevNetByName: [String: (rx: UInt64, tx: UInt64)] = [:]
    private var prevSampleDate: Date?
    private var activeNetAdapter: String?

    private static let virtualNetPrefixes = ["lo", "utun", "awdl", "llw", "bridge", "gif", "stf", "anpi", "ap", "vh", "XHC"]

    public init() {
        // Keep init non-blocking on @MainActor; IOReport dlopen, IOKit storage, and baselines initialize lazily off-main
    }

    deinit {
        if let ctx = ioreportCtx {
            tessel_ioreport_destroy(ctx)
        }
    }

    public func sample() async throws -> SystemTelemetrySnapshot {
        let needsPrime = await Task.detached(priority: .utility) { [self] in
            self.ensureInitializedAndPrimeIfNeeded()
        }.value

        if needsPrime {
            try? await Task.sleep(nanoseconds: 60_000_000)
        }

        return await Task.detached(priority: .utility) { [self] in
            self.sampleSync()
        }.value
    }

    private func ensureInitializedAndPrimeIfNeeded() -> Bool {
        lock.lock()
        defer { lock.unlock() }
        guard !initialized else { return false }
        initialized = true

        var topo = tessel_cpu_topology()
        tessel_read_cpu_topology(&topo)
        self.topology = topo
        self.ioreportCtx = tessel_ioreport_create()

        prevCpuTicks = readCpuTicks()
        for d in readStorageRaw() {
            prevStorageByName[d.name] = (d.bytes_read, d.bytes_written, d.read_time_ns &+ d.write_time_ns)
        }
        for n in readNetworkRaw() {
            prevNetByName[n.name] = (n.rx_bytes, n.tx_bytes)
        }
        prevSampleDate = Date()
        return true
    }

    private func sampleSync() -> SystemTelemetrySnapshot {
        lock.lock()
        defer { lock.unlock() }
        if !initialized {
            initialized = true
            var topo = tessel_cpu_topology()
            tessel_read_cpu_topology(&topo)
            self.topology = topo
            self.ioreportCtx = tessel_ioreport_create()
        }

        let now = Date()
        let dt = prevSampleDate.map { max(0.05, now.timeIntervalSince($0)) } ?? 1.0
        prevSampleDate = now

        // 1. CPU Load & Topology
        let currentTicks = readCpuTicks()
        let (totalLoad, logicalThreads, physicalCores) = computeCpuSamples(currentTicks: currentTicks)
        prevCpuTicks = currentTicks

        // 2. Memory & Uptime
        var rawMem = tessel_memory_stats()
        tessel_read_memory_stats(&rawMem)
        let gb = 1024.0 * 1024.0 * 1024.0
        let totalGB = rawMem.total_bytes > 0 ? Double(rawMem.total_bytes) / gb : 0.0
        let usedGB = Double(rawMem.used_bytes) / gb
        let availGB = Double(rawMem.available_bytes) / gb
        let cachedGB: Double? = rawMem.valid ? (Double(rawMem.cached_bytes) / gb) : nil
        let swapUsedGB: Double? = rawMem.swap_total_bytes > 0 ? (Double(rawMem.swap_used_bytes) / gb) : nil
        let swapTotalGB: Double? = rawMem.swap_total_bytes > 0 ? (Double(rawMem.swap_total_bytes) / gb) : nil
        let memPercent = totalGB > 0 ? min(max((usedGB / totalGB) * 100.0, 0.0), 100.0) : 0.0

        let memory = MemoryTelemetry(
            usedGB: usedGB,
            totalGB: totalGB,
            availableGB: availGB,
            committedGB: swapUsedGB,
            commitLimitGB: swapTotalGB,
            cachedGB: cachedGB,
            usedPercent: memPercent
        )

        // 3. GPU, SMC, HID Temperatures, IOReport Energy
        var rawGpu = tessel_gpu_stats()
        tessel_read_gpu_stats(&rawGpu)

        var rawSmc = tessel_smc_stats()
        tessel_read_smc_stats(&rawSmc)

        let hidTemps = readHidTemperatures()

        var rawIoReport = tessel_ioreport_sample()
        if let ctx = ioreportCtx {
            tessel_ioreport_sample_delta(ctx, &rawIoReport)
        }

        // Summarize temperatures cleanly (avoid cluttering with 40 raw die sensors)
        let (temps, cpuTempC, gpuTempC, ssdTempC) = summarizeTemperatures(hidTemps: hidTemps, smc: rawSmc)

        let cpuWatts: Double? = rawIoReport.has_cpu_watts ? rawIoReport.cpu_watts : nil
        let gpuWatts: Double? = rawIoReport.has_gpu_watts ? rawIoReport.gpu_watts : nil
        let cpuClockMHz: Double? = topology.has_nominal_freq ? topology.nominal_freq_mhz : nil
        let cpuName = cString(topology.brand_name)

        let cpu = CpuTelemetry(
            name: cpuName,
            totalLoadPercent: totalLoad,
            clockMHz: cpuClockMHz,
            packageTempC: cpuTempC,
            powerWatts: cpuWatts,
            physicalCoreCount: Int(topology.physical_cores),
            logicalThreadCount: logicalThreads.count,
            logicalThreads: logicalThreads,
            physicalCores: physicalCores
        )

        let gpuName = cString(rawGpu.name)
        let mb = 1024.0 * 1024.0
        let vramUsedMB: Double? = rawGpu.has_in_use_mem ? Double(rawGpu.in_use_system_bytes) / mb : nil
        let vramTotalMB: Double? = rawGpu.has_vram_total ? Double(rawGpu.vram_total_bytes) / mb : nil
        let sharedMemMB: Double? = rawGpu.has_alloc_mem ? Double(rawGpu.alloc_system_bytes) / mb : nil
        let isSharedPackagePower = gpuWatts == nil
            && (cpuWatts ?? 0.0) > 0.0
            && IntegratedGpuClassifier.isLikelyIntegratedGpu(gpuName)

        let gpu = GpuTelemetry(
            name: gpuName,
            utilizationPercent: rawGpu.has_utilization ? rawGpu.utilization_percent : nil,
            coreClockMHz: nil,
            temperatureC: gpuTempC,
            hotspotTempC: nil,
            powerWatts: gpuWatts,
            vramUsedMB: vramUsedMB,
            vramTotalMB: vramTotalMB,
            sharedMemoryUsedMB: sharedMemMB,
            isSharedPackagePower: isSharedPackagePower
        )

        // 4. Storage I/O deltas
        let storage = sampleStorage(dt: dt, ssdTempC: ssdTempC)

        // 5. Network I/O deltas
        let network = sampleNetwork(dt: dt)

        // 6. Battery & Fans
        var rawBat = tessel_battery_stats()
        tessel_read_battery_stats(&rawBat)
        let battery = BatteryTelemetry(
            isPresent: rawBat.is_present,
            chargePercent: rawBat.has_charge ? rawBat.charge_percent : nil,
            powerWatts: rawBat.has_power_watts ? rawBat.power_watts : nil,
            isCharging: rawBat.has_is_charging ? rawBat.is_charging : nil,
            statusText: rawBat.is_present ? cString(rawBat.status_text) : nil
        )

        var fans: [FanReading] = []
        if rawSmc.fan_count > 0 {
            withUnsafePointer(to: rawSmc.fans) { ptr in
                ptr.withMemoryRebound(to: tessel_fan_raw.self, capacity: Int(TESSEL_MAX_FANS)) { buf in
                    for i in 0..<Int(rawSmc.fan_count) {
                        fans.append(FanReading(name: cString(buf[i].name), rpm: buf[i].rpm))
                    }
                }
            }
        }

        let totalSystemWatts: Double? = rawSmc.has_system_watts
            ? rawSmc.system_watts
            : ((battery.isPresent && battery.isCharging == false) ? battery.powerWatts : nil)

        let powerCooling = PowerCoolingTelemetry(
            cpuPowerWatts: cpuWatts,
            gpuPowerWatts: gpuWatts,
            totalSystemWatts: totalSystemWatts,
            fans: fans,
            battery: battery
        )

        // 7. Apple Neural Engine (NPU) via IOReport ANE energy rail
        let npu: NpuTelemetry
        if rawIoReport.has_ane_watts {
            // Estimate normalized utilization from ANE power against a conservative 8W thermal envelope
            let estPct = min(max((rawIoReport.ane_watts / 8.0) * 100.0, 0.0), 100.0)
            npu = NpuTelemetry(isAvailable: true, name: "Apple Neural Engine", utilizationPercent: estPct)
        } else {
            npu = NpuTelemetry(isAvailable: false, name: nil, utilizationPercent: nil)
        }

        // Process count via libproc
        var pids = [Int32](repeating: 0, count: 4096)
        let procCount = Int(tessel_list_pids(&pids, Int32(pids.count)))

        let hasHardwareSensors = !temps.isEmpty || cpuWatts != nil || !fans.isEmpty || rawGpu.has_utilization

        return SystemTelemetrySnapshot(
            timestampUtc: now,
            uptimeSeconds: rawMem.uptime_seconds,
            processCount: procCount,
            threadCount: 0,
            isElevated: geteuid() == 0,
            hasHardwareSensors: hasHardwareSensors,
            cpu: cpu,
            gpu: gpu,
            memory: memory,
            temperatures: temps,
            powerCooling: powerCooling,
            storage: storage,
            network: network,
            npu: npu
        )
    }

    private func readCpuTicks() -> [tessel_cpu_core_ticks] {
        var buf = [tessel_cpu_core_ticks](repeating: tessel_cpu_core_ticks(), count: Int(TESSEL_MAX_CORES))
        let count = Int(tessel_read_cpu_ticks(&buf, TESSEL_MAX_CORES))
        return count > 0 ? Array(buf.prefix(count)) : []
    }

    private func computeCpuSamples(currentTicks: [tessel_cpu_core_ticks]) -> (Double, [CoreSample], [CoreSample]) {
        guard !currentTicks.isEmpty else {
            return (0.0, [], [])
        }

        let noSmt = Int(topology.physical_cores) == currentTicks.count
        let eCount = Int(topology.efficiency_cores)
        let pCount = Int(topology.perf_cores)
        let hasHeterogeneousLabels = noSmt && eCount > 0 && pCount > 0 && (eCount + pCount) == currentTicks.count

        var logical: [CoreSample] = []
        logical.reserveCapacity(currentTicks.count)
        var loadSum = 0.0

        for i in 0..<currentTicks.count {
            let cur = currentTicks[i]
            var pct = 0.0
            if i < prevCpuTicks.count {
                let prev = prevCpuTicks[i]
                let dUser = cur.user &- prev.user
                let dSys = cur.system &- prev.system
                let dIdle = cur.idle &- prev.idle
                let dNice = cur.nice &- prev.nice
                let active = dUser &+ dSys &+ dNice
                let total = active &+ dIdle
                if total > 0 {
                    pct = min(max((Double(active) / Double(total)) * 100.0, 0.0), 100.0)
                }
            }
            loadSum += pct
            let label: String
            if hasHeterogeneousLabels {
                label = i < eCount ? "E\(i)" : "P\(i - eCount)"
            } else {
                label = noSmt ? "C\(i)" : "T\(i)"
            }
            logical.append(CoreSample(index: i, label: label, loadPercent: pct))
        }

        let avgLoad = loadSum / Double(currentTicks.count)
        let physical = noSmt
            ? logical
            : CoreAggregator.aggregatePhysicalCores(logicalThreads: logical, physicalCoreCount: Int(topology.physical_cores))

        return (avgLoad, logical, physical)
    }

    private func readStorageRaw() -> [(name: String, bytes_read: UInt64, bytes_written: UInt64, read_time_ns: UInt64, write_time_ns: UInt64)] {
        var buf = [tessel_storage_drive_raw](repeating: tessel_storage_drive_raw(), count: Int(TESSEL_MAX_DRIVES))
        let count = Int(tessel_read_storage_stats(&buf, TESSEL_MAX_DRIVES))
        guard count > 0 else { return [] }
        return buf.prefix(count).map { (cString($0.name), $0.bytes_read, $0.bytes_written, $0.read_time_ns, $0.write_time_ns) }
    }

    private func sampleStorage(dt: Double, ssdTempC: Double?) -> StorageTelemetry {
        let rawDrives = readStorageRaw()
        var totalRead = 0.0
        var totalWrite = 0.0
        var maxActive: Double? = nil
        var drives: [StorageDriveTelemetry] = []

        for (idx, d) in rawDrives.enumerated() {
            let busyNs = d.read_time_ns &+ d.write_time_ns
            var readRate = 0.0
            var writeRate = 0.0
            var activePct: Double? = nil

            if let prev = prevStorageByName[d.name] {
                let dRead = d.bytes_read >= prev.readBytes ? (d.bytes_read - prev.readBytes) : 0
                let dWrite = d.bytes_written >= prev.writeBytes ? (d.bytes_written - prev.writeBytes) : 0
                let dBusy = busyNs >= prev.busyNs ? (busyNs - prev.busyNs) : 0
                readRate = Double(dRead) / dt
                writeRate = Double(dWrite) / dt
                activePct = min(max((Double(dBusy) / (dt * 1e9)) * 100.0, 0.0), 100.0)
            }
            prevStorageByName[d.name] = (d.bytes_read, d.bytes_written, busyNs)

            totalRead += readRate
            totalWrite += writeRate
            if let a = activePct {
                maxActive = max(maxActive ?? 0.0, a)
            }

            drives.append(StorageDriveTelemetry(
                name: d.name,
                temperatureC: idx == 0 ? ssdTempC : nil,
                readBytesPerSec: readRate,
                writeBytesPerSec: writeRate,
                activePercent: activePct
            ))
        }

        return StorageTelemetry(
            totalReadBytesPerSec: totalRead,
            totalWriteBytesPerSec: totalWrite,
            maxActivePercent: maxActive,
            drives: drives
        )
    }

    private func readNetworkRaw() -> [(name: String, rx_bytes: UInt64, tx_bytes: UInt64, baudrate_bps: UInt64, is_up: Bool, is_running: Bool, is_loopback: Bool)] {
        var buf = [tessel_net_iface_raw](repeating: tessel_net_iface_raw(), count: Int(TESSEL_MAX_NET_IFACES))
        let count = Int(tessel_read_network_stats(&buf, TESSEL_MAX_NET_IFACES))
        guard count > 0 else { return [] }
        return buf.prefix(count).map { (cString($0.name), $0.rx_bytes, $0.tx_bytes, $0.baudrate_bps, $0.is_up, $0.is_running, $0.is_loopback) }
    }

    private func sampleNetwork(dt: Double) -> NetworkTelemetry {
        let ifaces = readNetworkRaw()
        var bestName = activeNetAdapter ?? "en0"
        var bestRxRate = 0.0
        var bestTxRate = 0.0
        var bestBaud: UInt64 = 0
        var bestConnected = false
        var bestScore = -1.0

        for iface in ifaces {
            if iface.is_loopback || Self.virtualNetPrefixes.contains(where: { iface.name.hasPrefix($0) }) {
                continue
            }

            var rxRate = 0.0
            var txRate = 0.0
            if let prev = prevNetByName[iface.name] {
                let dRx = iface.rx_bytes >= prev.rx ? (iface.rx_bytes - prev.rx) : 0
                let dTx = iface.tx_bytes >= prev.tx ? (iface.tx_bytes - prev.tx) : 0
                rxRate = Double(dRx) / dt
                txRate = Double(dTx) / dt
            }
            prevNetByName[iface.name] = (iface.rx_bytes, iface.tx_bytes)

            let connected = iface.is_up && iface.is_running
            let traffic = rxRate + txRate
            let preferredBonus = (iface.name == "en0" ? 10.0 : 0.0) + (connected ? 100.0 : 0.0)
            let score = preferredBonus + traffic
            if score > bestScore {
                bestScore = score
                bestName = iface.name
                bestRxRate = rxRate
                bestTxRate = txRate
                bestBaud = iface.baudrate_bps
                bestConnected = connected
            }
        }

        activeNetAdapter = bestName
        let linkText: String? = bestBaud > 0 ? formatLinkSpeed(bps: bestBaud) : nil
        return NetworkTelemetry(
            adapterName: bestName,
            downloadBytesPerSec: bestRxRate,
            uploadBytesPerSec: bestTxRate,
            linkSpeedText: linkText,
            isConnected: bestConnected
        )
    }

    private func readHidTemperatures() -> [(source: String, label: String, temp: Double)] {
        var buf = [tessel_temp_raw](repeating: tessel_temp_raw(), count: Int(TESSEL_MAX_TEMPS))
        let count = Int(tessel_read_hid_temperatures(&buf, TESSEL_MAX_TEMPS))
        guard count > 0 else { return [] }
        return buf.prefix(count).map { (cString($0.source), cString($0.label), $0.temp_c) }
    }

    private func summarizeTemperatures(
        hidTemps: [(source: String, label: String, temp: Double)],
        smc: tessel_smc_stats
    ) -> ([TemperatureReading], Double?, Double?, Double?) {
        let cpuTemps = hidTemps.filter { $0.source == "CPU" }.map(\.temp)
        let gpuTemps = hidTemps.filter { $0.source == "GPU" }.map(\.temp)
        let ssdTemps = hidTemps.filter { $0.source == "SSD" }.map(\.temp)
        let batTemps = hidTemps.filter { $0.source == "Battery" }.map(\.temp)

        let cpuTemp = cpuTemps.max() ?? (smc.has_cpu_temp ? smc.cpu_temp_c : nil)
        let gpuTemp = gpuTemps.max() ?? (smc.has_gpu_temp ? smc.gpu_temp_c : nil)
        let ssdTemp = ssdTemps.max()
        let batTemp = batTemps.max()

        var readings: [TemperatureReading] = []
        if let t = cpuTemp { readings.append(TemperatureReading(source: "SoC", label: "CPU Die", temperatureC: t)) }
        if let t = gpuTemp { readings.append(TemperatureReading(source: "SoC", label: "GPU Die", temperatureC: t)) }
        if let t = ssdTemp { readings.append(TemperatureReading(source: "SSD", label: "NAND", temperatureC: t)) }
        if let t = batTemp { readings.append(TemperatureReading(source: "Battery", label: "Pack", temperatureC: t)) }

        return (readings, cpuTemp, gpuTemp, ssdTemp)
    }

    private func formatLinkSpeed(bps: UInt64) -> String {
        let d = Double(bps)
        if d >= 1e9 { return "\(TelemetryFormatter.formatFixedAwayFromZero(d / 1e9, decimals: 1)) Gbps" }
        if d >= 1e6 { return "\(TelemetryFormatter.formatFixedAwayFromZero(d / 1e6, decimals: 0)) Mbps" }
        return "\(TelemetryFormatter.formatFixedAwayFromZero(d / 1e3, decimals: 0)) Kbps"
    }

    private func cString<T>(_ tuple: T) -> String {
        withUnsafePointer(to: tuple) { ptr in
            ptr.withMemoryRebound(to: CChar.self, capacity: MemoryLayout<T>.size) { cstr in
                String(cString: cstr)
            }
        }
    }
}
