import Foundation

/// Sampling snapshot for a single physical core or logical thread.
public struct CoreSample: Equatable, Sendable, Codable {
    public let index: Int
    public let label: String
    public let loadPercent: Double
    public let clockMHz: Double?
    public let temperatureC: Double?
    public let powerWatts: Double?

    public init(
        index: Int,
        label: String,
        loadPercent: Double,
        clockMHz: Double? = nil,
        temperatureC: Double? = nil,
        powerWatts: Double? = nil
    ) {
        self.index = index
        self.label = label
        self.loadPercent = loadPercent
        self.clockMHz = clockMHz
        self.temperatureC = temperatureC
        self.powerWatts = powerWatts
    }
}

/// Aggregate and per-core CPU telemetry for a single polling tick.
public struct CpuTelemetry: Equatable, Sendable, Codable {
    public let name: String
    public let totalLoadPercent: Double
    public let clockMHz: Double?
    public let packageTempC: Double?
    public let powerWatts: Double?
    public let physicalCoreCount: Int
    public let logicalThreadCount: Int
    public let logicalThreads: [CoreSample]
    public let physicalCores: [CoreSample]

    public init(
        name: String,
        totalLoadPercent: Double,
        clockMHz: Double?,
        packageTempC: Double?,
        powerWatts: Double?,
        physicalCoreCount: Int,
        logicalThreadCount: Int,
        logicalThreads: [CoreSample],
        physicalCores: [CoreSample]
    ) {
        self.name = name
        self.totalLoadPercent = totalLoadPercent
        self.clockMHz = clockMHz
        self.packageTempC = packageTempC
        self.powerWatts = powerWatts
        self.physicalCoreCount = physicalCoreCount
        self.logicalThreadCount = logicalThreadCount
        self.logicalThreads = logicalThreads
        self.physicalCores = physicalCores
    }
}

/// Primary GPU telemetry for a single polling tick.
public struct GpuTelemetry: Equatable, Sendable, Codable {
    public let name: String
    public let utilizationPercent: Double?
    public let coreClockMHz: Double?
    public let temperatureC: Double?
    public let hotspotTempC: Double?
    public let powerWatts: Double?
    public let vramUsedMB: Double?
    public let vramTotalMB: Double?
    public let sharedMemoryUsedMB: Double?
    public let isSharedPackagePower: Bool

    public init(
        name: String,
        utilizationPercent: Double?,
        coreClockMHz: Double?,
        temperatureC: Double?,
        hotspotTempC: Double?,
        powerWatts: Double?,
        vramUsedMB: Double?,
        vramTotalMB: Double?,
        sharedMemoryUsedMB: Double?,
        isSharedPackagePower: Bool = false
    ) {
        self.name = name
        self.utilizationPercent = utilizationPercent
        self.coreClockMHz = coreClockMHz
        self.temperatureC = temperatureC
        self.hotspotTempC = hotspotTempC
        self.powerWatts = powerWatts
        self.vramUsedMB = vramUsedMB
        self.vramTotalMB = vramTotalMB
        self.sharedMemoryUsedMB = sharedMemoryUsedMB
        self.isSharedPackagePower = isSharedPackagePower
    }
}

/// System RAM utilization and commit/swap/cache breakdown.
public struct MemoryTelemetry: Equatable, Sendable, Codable {
    public let usedGB: Double
    public let totalGB: Double
    public let availableGB: Double
    public let committedGB: Double?
    public let commitLimitGB: Double?
    public let cachedGB: Double?
    public let usedPercent: Double

    public init(
        usedGB: Double,
        totalGB: Double,
        availableGB: Double,
        committedGB: Double?,
        commitLimitGB: Double?,
        cachedGB: Double?,
        usedPercent: Double
    ) {
        self.usedGB = usedGB
        self.totalGB = totalGB
        self.availableGB = availableGB
        self.committedGB = committedGB
        self.commitLimitGB = commitLimitGB
        self.cachedGB = cachedGB
        self.usedPercent = usedPercent
    }
}

/// Per-drive storage telemetry including optional SSD temperature.
public struct StorageDriveTelemetry: Equatable, Sendable, Codable {
    public let name: String
    public let temperatureC: Double?
    public let readBytesPerSec: Double?
    public let writeBytesPerSec: Double?
    public let activePercent: Double?

    public init(
        name: String,
        temperatureC: Double?,
        readBytesPerSec: Double?,
        writeBytesPerSec: Double?,
        activePercent: Double?
    ) {
        self.name = name
        self.temperatureC = temperatureC
        self.readBytesPerSec = readBytesPerSec
        self.writeBytesPerSec = writeBytesPerSec
        self.activePercent = activePercent
    }
}

/// Aggregate storage I/O and drive sensors.
public struct StorageTelemetry: Equatable, Sendable, Codable {
    public let totalReadBytesPerSec: Double
    public let totalWriteBytesPerSec: Double
    public let maxActivePercent: Double?
    public let drives: [StorageDriveTelemetry]

    public init(
        totalReadBytesPerSec: Double,
        totalWriteBytesPerSec: Double,
        maxActivePercent: Double?,
        drives: [StorageDriveTelemetry]
    ) {
        self.totalReadBytesPerSec = totalReadBytesPerSec
        self.totalWriteBytesPerSec = totalWriteBytesPerSec
        self.maxActivePercent = maxActivePercent
        self.drives = drives
    }
}

/// Active network adapter throughput summary.
public struct NetworkTelemetry: Equatable, Sendable, Codable {
    public let adapterName: String
    public let downloadBytesPerSec: Double
    public let uploadBytesPerSec: Double
    public let linkSpeedText: String?
    public let isConnected: Bool

    public init(
        adapterName: String,
        downloadBytesPerSec: Double,
        uploadBytesPerSec: Double,
        linkSpeedText: String?,
        isConnected: Bool
    ) {
        self.adapterName = adapterName
        self.downloadBytesPerSec = downloadBytesPerSec
        self.uploadBytesPerSec = uploadBytesPerSec
        self.linkSpeedText = linkSpeedText
        self.isConnected = isConnected
    }
}

/// Individual fan tachometer reading.
public struct FanReading: Equatable, Sendable, Codable {
    public let name: String
    public let rpm: Double

    public init(name: String, rpm: Double) {
        self.name = name
        self.rpm = rpm
    }
}

/// Laptop battery charge and discharge telemetry when present.
public struct BatteryTelemetry: Equatable, Sendable, Codable {
    public let isPresent: Bool
    public let chargePercent: Double?
    public let powerWatts: Double?
    public let isCharging: Bool?
    public let statusText: String?

    public init(
        isPresent: Bool,
        chargePercent: Double?,
        powerWatts: Double?,
        isCharging: Bool?,
        statusText: String?
    ) {
        self.isPresent = isPresent
        self.chargePercent = chargePercent
        self.powerWatts = powerWatts
        self.isCharging = isCharging
        self.statusText = statusText
    }
}

/// Power draw, cooling fans, and battery metrics.
public struct PowerCoolingTelemetry: Equatable, Sendable, Codable {
    public let cpuPowerWatts: Double?
    public let gpuPowerWatts: Double?
    public let totalSystemWatts: Double?
    public let fans: [FanReading]
    public let battery: BatteryTelemetry

    public init(
        cpuPowerWatts: Double?,
        gpuPowerWatts: Double?,
        totalSystemWatts: Double?,
        fans: [FanReading],
        battery: BatteryTelemetry
    ) {
        self.cpuPowerWatts = cpuPowerWatts
        self.gpuPowerWatts = gpuPowerWatts
        self.totalSystemWatts = totalSystemWatts
        self.fans = fans
        self.battery = battery
    }
}

/// Named hardware temperature sensor reading.
public struct TemperatureReading: Equatable, Sendable, Codable {
    public let source: String
    public let label: String
    public let temperatureC: Double

    public init(source: String, label: String, temperatureC: Double) {
        self.source = source
        self.label = label
        self.temperatureC = temperatureC
    }
}

/// Dynamic NPU / AI accelerator telemetry (shown only when exposed by the host OS).
public struct NpuTelemetry: Equatable, Sendable, Codable {
    public let isAvailable: Bool
    public let name: String?
    public let utilizationPercent: Double?

    public init(isAvailable: Bool, name: String?, utilizationPercent: Double?) {
        self.isAvailable = isAvailable
        self.name = name
        self.utilizationPercent = utilizationPercent
    }
}

/// Immutable snapshot of all live hardware telemetry produced on each sampling tick.
public struct SystemTelemetrySnapshot: Equatable, Sendable {
    public let timestampUtc: Date
    public let uptimeSeconds: TimeInterval
    public let processCount: Int
    public let threadCount: Int
    public let isElevated: Bool
    public let hasHardwareSensors: Bool
    public let cpu: CpuTelemetry
    public let gpu: GpuTelemetry
    public let memory: MemoryTelemetry
    public let temperatures: [TemperatureReading]
    public let powerCooling: PowerCoolingTelemetry
    public let storage: StorageTelemetry
    public let network: NetworkTelemetry
    public let npu: NpuTelemetry

    public init(
        timestampUtc: Date,
        uptimeSeconds: TimeInterval,
        processCount: Int,
        threadCount: Int,
        isElevated: Bool,
        hasHardwareSensors: Bool,
        cpu: CpuTelemetry,
        gpu: GpuTelemetry,
        memory: MemoryTelemetry,
        temperatures: [TemperatureReading],
        powerCooling: PowerCoolingTelemetry,
        storage: StorageTelemetry,
        network: NetworkTelemetry,
        npu: NpuTelemetry
    ) {
        self.timestampUtc = timestampUtc
        self.uptimeSeconds = uptimeSeconds
        self.processCount = processCount
        self.threadCount = threadCount
        self.isElevated = isElevated
        self.hasHardwareSensors = hasHardwareSensors
        self.cpu = cpu
        self.gpu = gpu
        self.memory = memory
        self.temperatures = temperatures
        self.powerCooling = powerCooling
        self.storage = storage
        self.network = network
        self.npu = npu
    }
}

/// Live per-process telemetry shown in the Process Picker and Process Detail modals.
public struct ProcessMetricsSnapshot: Equatable, Sendable {
    public let pid: Int
    public let parentPid: Int?
    public let name: String
    public let cpuPercent: Double
    public let workingSetBytes: Int64
    public let privateBytes: Int64
    public let diskBytesPerSec: Double
    public let gpuPercent: Double?
    public let threadCount: Int
    public let handleCount: Int
    public let uptimeSeconds: TimeInterval?
    public let isExited: Bool
    public let createTimeUtc: Date?

    public init(
        pid: Int,
        parentPid: Int?,
        name: String,
        cpuPercent: Double,
        workingSetBytes: Int64,
        privateBytes: Int64,
        diskBytesPerSec: Double,
        gpuPercent: Double?,
        threadCount: Int,
        handleCount: Int,
        uptimeSeconds: TimeInterval?,
        isExited: Bool = false,
        createTimeUtc: Date? = nil
    ) {
        self.pid = pid
        self.parentPid = parentPid
        self.name = name
        self.cpuPercent = cpuPercent
        self.workingSetBytes = workingSetBytes
        self.privateBytes = privateBytes
        self.diskBytesPerSec = diskBytesPerSec
        self.gpuPercent = gpuPercent
        self.threadCount = threadCount
        self.handleCount = handleCount
        self.uptimeSeconds = uptimeSeconds
        self.isExited = isExited
        self.createTimeUtc = createTimeUtc
    }

    public func withExited(_ exited: Bool) -> ProcessMetricsSnapshot {
        ProcessMetricsSnapshot(
            pid: pid,
            parentPid: parentPid,
            name: name,
            cpuPercent: cpuPercent,
            workingSetBytes: workingSetBytes,
            privateBytes: privateBytes,
            diskBytesPerSec: diskBytesPerSec,
            gpuPercent: gpuPercent,
            threadCount: threadCount,
            handleCount: handleCount,
            uptimeSeconds: uptimeSeconds,
            isExited: exited,
            createTimeUtc: createTimeUtc
        )
    }
}
