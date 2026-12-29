import Foundation

/// Canonical constants for the tessel-wire/1 remote telemetry protocol.
public enum TesselWireConstants {
    public static let defaultPort: Int = 7483
    public static let protocolVersion: Int = 1
    public static let frameHeaderBytes: Int = 5
    public static let maxFramePayloadBytes: Int = 4 * 1024 * 1024
    public static let mdnsServiceType: String = "_tessel._tcp"
    public static let mdnsFullServiceName: String = "_tessel._tcp.local."
}

/// Wire message type codes carried in byte 4 of every tessel-wire/1 frame.
public enum WireMessageType: UInt8, Equatable, Sendable {
    case clientHello = 0x01
    case serverManifest = 0x02
    case setCadence = 0x03
    case telemetryTick = 0x04
    case processSubscribe = 0x05
    case processUnsubscribe = 0x06
    case processListTick = 0x07
    case singleProcessTick = 0x08
    case ping = 0x09
    case pong = 0x0A
    case error = 0x7F
}

/// Structured protocol error codes returned by an agent in Error (0x7F) frames.
public enum WireErrorCode: UInt32, Equatable, Sendable {
    case authFailed = 1
    case unsupportedVersion = 2
    case badFrame = 3
    case rateLimited = 4
    case internalError = 5
}

/// Demand-driven read-only process streaming mode requested in ProcessSubscribe (0x05).
public enum ProcessSubscriptionMode: UInt32, Equatable, Sendable {
    case all = 1
    case single = 2
}

/// Decoded 5-byte wire frame header.
public struct WireFrameHeader: Equatable, Sendable {
    public let rawMessageType: UInt8
    public let messageType: WireMessageType?
    public let payloadLength: Int

    public init(rawMessageType: UInt8, payloadLength: Int) {
        self.rawMessageType = rawMessageType
        self.messageType = WireMessageType(rawValue: rawMessageType)
        self.payloadLength = payloadLength
    }
}

public struct ClientHelloMessage: Equatable, Sendable {
    public let protocolVersion: Int
    public let token: String
    public let clientName: String
    public let intervalMs: Int

    public init(protocolVersion: Int, token: String, clientName: String, intervalMs: Int) {
        self.protocolVersion = protocolVersion
        self.token = token
        self.clientName = clientName
        self.intervalMs = intervalMs
    }
}

public struct ServerManifestMessage: Equatable, Sendable {
    public let protocolVersion: Int
    public let agentId: String
    public let hostname: String
    public let osKind: String
    public let osVersion: String
    public let arch: String
    public let agentVersion: String
    public let cpuName: String
    public let physicalCoreCount: Int
    public let logicalThreadCount: Int
    public let physicalCoreLabels: [String]
    public let logicalThreadLabels: [String]
    public let gpuName: String
    public let gpuVramTotalMB: Double?
    public let memoryTotalGB: Double
    public let driveNames: [String]
    public let fanNames: [String]
    public let npuName: String?
    public let hasBattery: Bool
    public let isElevated: Bool
    public let hasHardwareSensors: Bool

    public init(
        protocolVersion: Int,
        agentId: String,
        hostname: String,
        osKind: String,
        osVersion: String,
        arch: String,
        agentVersion: String,
        cpuName: String,
        physicalCoreCount: Int,
        logicalThreadCount: Int,
        physicalCoreLabels: [String],
        logicalThreadLabels: [String],
        gpuName: String,
        gpuVramTotalMB: Double?,
        memoryTotalGB: Double,
        driveNames: [String],
        fanNames: [String],
        npuName: String?,
        hasBattery: Bool,
        isElevated: Bool,
        hasHardwareSensors: Bool
    ) {
        self.protocolVersion = protocolVersion
        self.agentId = agentId
        self.hostname = hostname
        self.osKind = osKind
        self.osVersion = osVersion
        self.arch = arch
        self.agentVersion = agentVersion
        self.cpuName = cpuName
        self.physicalCoreCount = physicalCoreCount
        self.logicalThreadCount = logicalThreadCount
        self.physicalCoreLabels = physicalCoreLabels
        self.logicalThreadLabels = logicalThreadLabels
        self.gpuName = gpuName
        self.gpuVramTotalMB = gpuVramTotalMB
        self.memoryTotalGB = memoryTotalGB
        self.driveNames = driveNames
        self.fanNames = fanNames
        self.npuName = npuName
        self.hasBattery = hasBattery
        self.isElevated = isElevated
        self.hasHardwareSensors = hasHardwareSensors
    }

    public static func fromSnapshot(
        agentId: String,
        hostname: String,
        osKind: String,
        osVersion: String,
        arch: String,
        agentVersion: String,
        snapshot: SystemTelemetrySnapshot
    ) -> ServerManifestMessage {
        ServerManifestMessage(
            protocolVersion: TesselWireConstants.protocolVersion,
            agentId: agentId,
            hostname: hostname,
            osKind: osKind,
            osVersion: osVersion,
            arch: arch,
            agentVersion: agentVersion,
            cpuName: snapshot.cpu.name,
            physicalCoreCount: snapshot.cpu.physicalCoreCount,
            logicalThreadCount: snapshot.cpu.logicalThreadCount,
            physicalCoreLabels: snapshot.cpu.physicalCores.map(\.label),
            logicalThreadLabels: snapshot.cpu.logicalThreads.map(\.label),
            gpuName: snapshot.gpu.name,
            gpuVramTotalMB: snapshot.gpu.vramTotalMB,
            memoryTotalGB: snapshot.memory.totalGB,
            driveNames: snapshot.storage.drives.map(\.name),
            fanNames: snapshot.powerCooling.fans.map(\.name),
            npuName: snapshot.npu.name,
            hasBattery: snapshot.powerCooling.battery.isPresent,
            isElevated: snapshot.isElevated,
            hasHardwareSensors: snapshot.hasHardwareSensors
        )
    }
}

public struct SetCadenceMessage: Equatable, Sendable {
    public let intervalMs: Int
    public init(intervalMs: Int) { self.intervalMs = intervalMs }
}

public struct WireCoreMetrics: Equatable, Sendable {
    public let loadPercent: Double
    public let clockMHz: Double?
    public let temperatureC: Double?
    public let powerWatts: Double?

    public init(loadPercent: Double, clockMHz: Double?, temperatureC: Double?, powerWatts: Double?) {
        self.loadPercent = loadPercent
        self.clockMHz = clockMHz
        self.temperatureC = temperatureC
        self.powerWatts = powerWatts
    }
}

public struct WireGpuMetrics: Equatable, Sendable {
    public let utilizationPercent: Double?
    public let coreClockMHz: Double?
    public let temperatureC: Double?
    public let hotspotTempC: Double?
    public let powerWatts: Double?
    public let vramUsedMB: Double?
    public let sharedMemoryUsedMB: Double?
    public let isSharedPackagePower: Bool

    public init(
        utilizationPercent: Double?,
        coreClockMHz: Double?,
        temperatureC: Double?,
        hotspotTempC: Double?,
        powerWatts: Double?,
        vramUsedMB: Double?,
        sharedMemoryUsedMB: Double?,
        isSharedPackagePower: Bool
    ) {
        self.utilizationPercent = utilizationPercent
        self.coreClockMHz = coreClockMHz
        self.temperatureC = temperatureC
        self.hotspotTempC = hotspotTempC
        self.powerWatts = powerWatts
        self.vramUsedMB = vramUsedMB
        self.sharedMemoryUsedMB = sharedMemoryUsedMB
        self.isSharedPackagePower = isSharedPackagePower
    }
}

public struct WireMemoryMetrics: Equatable, Sendable {
    public let usedGB: Double
    public let availableGB: Double
    public let committedGB: Double?
    public let commitLimitGB: Double?
    public let cachedGB: Double?
    public let usedPercent: Double

    public init(
        usedGB: Double,
        availableGB: Double,
        committedGB: Double?,
        commitLimitGB: Double?,
        cachedGB: Double?,
        usedPercent: Double
    ) {
        self.usedGB = usedGB
        self.availableGB = availableGB
        self.committedGB = committedGB
        self.commitLimitGB = commitLimitGB
        self.cachedGB = cachedGB
        self.usedPercent = usedPercent
    }
}

public struct WireDriveMetrics: Equatable, Sendable {
    public let temperatureC: Double?
    public let readBytesPerSec: Double?
    public let writeBytesPerSec: Double?
    public let activePercent: Double?

    public init(
        temperatureC: Double?,
        readBytesPerSec: Double?,
        writeBytesPerSec: Double?,
        activePercent: Double?
    ) {
        self.temperatureC = temperatureC
        self.readBytesPerSec = readBytesPerSec
        self.writeBytesPerSec = writeBytesPerSec
        self.activePercent = activePercent
    }
}

public struct WirePowerMetrics: Equatable, Sendable {
    public let cpuPowerWatts: Double?
    public let gpuPowerWatts: Double?
    public let totalSystemWatts: Double?
    public let fanRpms: [Double]
    public let battery: BatteryTelemetry

    public init(
        cpuPowerWatts: Double?,
        gpuPowerWatts: Double?,
        totalSystemWatts: Double?,
        fanRpms: [Double],
        battery: BatteryTelemetry
    ) {
        self.cpuPowerWatts = cpuPowerWatts
        self.gpuPowerWatts = gpuPowerWatts
        self.totalSystemWatts = totalSystemWatts
        self.fanRpms = fanRpms
        self.battery = battery
    }
}

public struct WireStorageMetrics: Equatable, Sendable {
    public let totalReadBytesPerSec: Double
    public let totalWriteBytesPerSec: Double
    public let maxActivePercent: Double?
    public let drives: [WireDriveMetrics]

    public init(
        totalReadBytesPerSec: Double,
        totalWriteBytesPerSec: Double,
        maxActivePercent: Double?,
        drives: [WireDriveMetrics]
    ) {
        self.totalReadBytesPerSec = totalReadBytesPerSec
        self.totalWriteBytesPerSec = totalWriteBytesPerSec
        self.maxActivePercent = maxActivePercent
        self.drives = drives
    }
}

public struct WireNpuMetrics: Equatable, Sendable {
    public let isAvailable: Bool
    public let utilizationPercent: Double?

    public init(isAvailable: Bool, utilizationPercent: Double?) {
        self.isAvailable = isAvailable
        self.utilizationPercent = utilizationPercent
    }
}

public struct TelemetryTickMessage: Equatable, Sendable {
    public let timestampUnixMs: Int64
    public let uptimeSeconds: Double
    public let processCount: Int
    public let threadCount: Int
    public let cpuTotalLoadPercent: Double
    public let cpuClockMHz: Double?
    public let cpuPackageTempC: Double?
    public let cpuPowerWatts: Double?
    public let physicalCoreMetrics: [WireCoreMetrics]
    public let logicalThreadMetrics: [WireCoreMetrics]
    public let gpu: WireGpuMetrics
    public let memory: WireMemoryMetrics
    public let temperatures: [TemperatureReading]
    public let power: WirePowerMetrics
    public let storage: WireStorageMetrics
    public let network: NetworkTelemetry
    public let npu: WireNpuMetrics

    public init(
        timestampUnixMs: Int64,
        uptimeSeconds: Double,
        processCount: Int,
        threadCount: Int,
        cpuTotalLoadPercent: Double,
        cpuClockMHz: Double?,
        cpuPackageTempC: Double?,
        cpuPowerWatts: Double?,
        physicalCoreMetrics: [WireCoreMetrics],
        logicalThreadMetrics: [WireCoreMetrics],
        gpu: WireGpuMetrics,
        memory: WireMemoryMetrics,
        temperatures: [TemperatureReading],
        power: WirePowerMetrics,
        storage: WireStorageMetrics,
        network: NetworkTelemetry,
        npu: WireNpuMetrics
    ) {
        self.timestampUnixMs = timestampUnixMs
        self.uptimeSeconds = uptimeSeconds
        self.processCount = processCount
        self.threadCount = threadCount
        self.cpuTotalLoadPercent = cpuTotalLoadPercent
        self.cpuClockMHz = cpuClockMHz
        self.cpuPackageTempC = cpuPackageTempC
        self.cpuPowerWatts = cpuPowerWatts
        self.physicalCoreMetrics = physicalCoreMetrics
        self.logicalThreadMetrics = logicalThreadMetrics
        self.gpu = gpu
        self.memory = memory
        self.temperatures = temperatures
        self.power = power
        self.storage = storage
        self.network = network
        self.npu = npu
    }

    public static func fromSnapshot(_ snapshot: SystemTelemetrySnapshot) -> TelemetryTickMessage {
        TelemetryTickMessage(
            timestampUnixMs: Int64((snapshot.timestampUtc.timeIntervalSince1970 * 1000.0).rounded()),
            uptimeSeconds: max(0.0, snapshot.uptimeSeconds),
            processCount: snapshot.processCount,
            threadCount: snapshot.threadCount,
            cpuTotalLoadPercent: snapshot.cpu.totalLoadPercent,
            cpuClockMHz: snapshot.cpu.clockMHz,
            cpuPackageTempC: snapshot.cpu.packageTempC,
            cpuPowerWatts: snapshot.cpu.powerWatts,
            physicalCoreMetrics: snapshot.cpu.physicalCores.map {
                WireCoreMetrics(loadPercent: $0.loadPercent, clockMHz: $0.clockMHz, temperatureC: $0.temperatureC, powerWatts: $0.powerWatts)
            },
            logicalThreadMetrics: snapshot.cpu.logicalThreads.map {
                WireCoreMetrics(loadPercent: $0.loadPercent, clockMHz: $0.clockMHz, temperatureC: $0.temperatureC, powerWatts: $0.powerWatts)
            },
            gpu: WireGpuMetrics(
                utilizationPercent: snapshot.gpu.utilizationPercent,
                coreClockMHz: snapshot.gpu.coreClockMHz,
                temperatureC: snapshot.gpu.temperatureC,
                hotspotTempC: snapshot.gpu.hotspotTempC,
                powerWatts: snapshot.gpu.powerWatts,
                vramUsedMB: snapshot.gpu.vramUsedMB,
                sharedMemoryUsedMB: snapshot.gpu.sharedMemoryUsedMB,
                isSharedPackagePower: snapshot.gpu.isSharedPackagePower
            ),
            memory: WireMemoryMetrics(
                usedGB: snapshot.memory.usedGB,
                availableGB: snapshot.memory.availableGB,
                committedGB: snapshot.memory.committedGB,
                commitLimitGB: snapshot.memory.commitLimitGB,
                cachedGB: snapshot.memory.cachedGB,
                usedPercent: snapshot.memory.usedPercent
            ),
            temperatures: snapshot.temperatures,
            power: WirePowerMetrics(
                cpuPowerWatts: snapshot.powerCooling.cpuPowerWatts,
                gpuPowerWatts: snapshot.powerCooling.gpuPowerWatts,
                totalSystemWatts: snapshot.powerCooling.totalSystemWatts,
                fanRpms: snapshot.powerCooling.fans.map(\.rpm),
                battery: snapshot.powerCooling.battery
            ),
            storage: WireStorageMetrics(
                totalReadBytesPerSec: snapshot.storage.totalReadBytesPerSec,
                totalWriteBytesPerSec: snapshot.storage.totalWriteBytesPerSec,
                maxActivePercent: snapshot.storage.maxActivePercent,
                drives: snapshot.storage.drives.map {
                    WireDriveMetrics(
                        temperatureC: $0.temperatureC,
                        readBytesPerSec: $0.readBytesPerSec,
                        writeBytesPerSec: $0.writeBytesPerSec,
                        activePercent: $0.activePercent
                    )
                }
            ),
            network: snapshot.network,
            npu: WireNpuMetrics(isAvailable: snapshot.npu.isAvailable, utilizationPercent: snapshot.npu.utilizationPercent)
        )
    }
}

public struct ProcessSubscribeMessage: Equatable, Sendable {
    public let mode: ProcessSubscriptionMode
    public let pid: Int?

    public init(mode: ProcessSubscriptionMode, pid: Int? = nil) {
        self.mode = mode
        self.pid = pid
    }
}

public struct ProcessUnsubscribeMessage: Equatable, Sendable {
    public init() {}
}

public struct ProcessListTickMessage: Equatable, Sendable {
    public let timestampUnixMs: Int64
    public let processes: [ProcessMetricsSnapshot]

    public init(timestampUnixMs: Int64, processes: [ProcessMetricsSnapshot]) {
        self.timestampUnixMs = timestampUnixMs
        self.processes = processes
    }
}

public struct SingleProcessTickMessage: Equatable, Sendable {
    public let timestampUnixMs: Int64
    public let process: ProcessMetricsSnapshot?

    public init(timestampUnixMs: Int64, process: ProcessMetricsSnapshot?) {
        self.timestampUnixMs = timestampUnixMs
        self.process = process
    }
}

public struct PingMessage: Equatable, Sendable {
    public let seq: UInt64
    public let sentUnixMs: Int64

    public init(seq: UInt64, sentUnixMs: Int64) {
        self.seq = seq
        self.sentUnixMs = sentUnixMs
    }
}

public struct PongMessage: Equatable, Sendable {
    public let seq: UInt64
    public let sentUnixMs: Int64

    public init(seq: UInt64, sentUnixMs: Int64) {
        self.seq = seq
        self.sentUnixMs = sentUnixMs
    }
}

public struct WireErrorMessage: Equatable, Sendable {
    public let code: WireErrorCode
    public let message: String

    public init(code: WireErrorCode, message: String) {
        self.code = code
        self.message = message
    }
}

/// Canonical encoder, decoder, and framing utilities for the tessel-wire/1 binary protocol.
public enum TesselWireCodec {
    public static func encodeFrame(type: WireMessageType, payload: Data) throws -> Data {
        guard payload.count <= TesselWireConstants.maxFramePayloadBytes else {
            throw CborFormatError.invalidData("Frame payload length \(payload.count) exceeds max \(TesselWireConstants.maxFramePayloadBytes).")
        }
        var out = Data(capacity: TesselWireConstants.frameHeaderBytes + payload.count)
        var lenBe = UInt32(payload.count).bigEndian
        withUnsafeBytes(of: &lenBe) { out.append(contentsOf: $0) }
        out.append(type.rawValue)
        out.append(payload)
        return out
    }

    public static func decodeFrameHeader(_ header: Data) throws -> WireFrameHeader {
        guard header.count >= TesselWireConstants.frameHeaderBytes else {
            throw CborFormatError.invalidData("Truncated tessel-wire/1 frame header.")
        }
        let b = [UInt8](header.prefix(5))
        let len = (UInt32(b[0]) << 24) | (UInt32(b[1]) << 16) | (UInt32(b[2]) << 8) | UInt32(b[3])
        guard Int(len) <= TesselWireConstants.maxFramePayloadBytes else {
            throw CborFormatError.invalidData("Frame length \(len) exceeds maximum allowed \(TesselWireConstants.maxFramePayloadBytes) bytes.")
        }
        return WireFrameHeader(rawMessageType: b[4], payloadLength: Int(len))
    }

    public static func decodeFrame(_ frame: Data) throws -> (WireFrameHeader, Data) {
        let header = try decodeFrameHeader(frame)
        let expected = TesselWireConstants.frameHeaderBytes + header.payloadLength
        guard frame.count == expected else {
            throw CborFormatError.invalidData("Frame byte length \(frame.count) does not match declared length \(expected).")
        }
        let payload = frame.subdata(in: TesselWireConstants.frameHeaderBytes..<expected)
        return (header, payload)
    }

    // ---- Encoders ----

    public static func encodeClientHello(_ msg: ClientHelloMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .fromInt(msg.protocolVersion),
            1: .text(msg.token),
            2: .text(msg.clientName),
            3: .fromInt(AppSettings.normalizeSamplingIntervalMs(msg.intervalMs))
        ]))
        return try encodeFrame(type: .clientHello, payload: payload)
    }

    public static func encodeServerManifest(_ msg: ServerManifestMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .fromInt(msg.protocolVersion),
            1: .text(msg.agentId),
            2: .text(msg.hostname),
            3: .text(msg.osKind),
            4: .text(msg.osVersion),
            5: .text(msg.arch),
            6: .text(msg.agentVersion),
            7: .text(msg.cpuName),
            8: .fromInt(msg.physicalCoreCount),
            9: .fromInt(msg.logicalThreadCount),
            10: .array(msg.physicalCoreLabels.map { .text($0) }),
            11: .array(msg.logicalThreadLabels.map { .text($0) }),
            12: .text(msg.gpuName),
            13: .fromNullableDouble(msg.gpuVramTotalMB),
            14: safeFloat(msg.memoryTotalGB),
            15: .array(msg.driveNames.map { .text($0) }),
            16: .array(msg.fanNames.map { .text($0) }),
            17: .fromNullableString(msg.npuName),
            18: .bool(msg.hasBattery),
            19: .bool(msg.isElevated),
            20: .bool(msg.hasHardwareSensors)
        ]))
        return try encodeFrame(type: .serverManifest, payload: payload)
    }

    public static func encodeSetCadence(_ msg: SetCadenceMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .fromInt(AppSettings.normalizeSamplingIntervalMs(msg.intervalMs))
        ]))
        return try encodeFrame(type: .setCadence, payload: payload)
    }

    public static func encodeTelemetryTick(_ msg: TelemetryTickMessage) throws -> Data {
        let map: [UInt64: CborValue] = [
            0: .fromInt64(msg.timestampUnixMs),
            1: safeFloat(msg.uptimeSeconds),
            2: .fromInt(max(0, msg.processCount)),
            3: .fromInt(max(0, msg.threadCount)),
            4: safeFloat(msg.cpuTotalLoadPercent),
            5: .fromNullableDouble(msg.cpuClockMHz),
            6: .fromNullableDouble(msg.cpuPackageTempC),
            7: .fromNullableDouble(msg.cpuPowerWatts),
            8: .array(msg.physicalCoreMetrics.map(encodeCore)),
            9: .array(msg.logicalThreadMetrics.map(encodeCore)),
            10: .array([
                .fromNullableDouble(msg.gpu.utilizationPercent),
                .fromNullableDouble(msg.gpu.coreClockMHz),
                .fromNullableDouble(msg.gpu.temperatureC),
                .fromNullableDouble(msg.gpu.hotspotTempC),
                .fromNullableDouble(msg.gpu.powerWatts),
                .fromNullableDouble(msg.gpu.vramUsedMB),
                .fromNullableDouble(msg.gpu.sharedMemoryUsedMB),
                .bool(msg.gpu.isSharedPackagePower)
            ]),
            11: .array([
                safeFloat(msg.memory.usedGB),
                safeFloat(msg.memory.availableGB),
                .fromNullableDouble(msg.memory.committedGB),
                .fromNullableDouble(msg.memory.commitLimitGB),
                .fromNullableDouble(msg.memory.cachedGB),
                safeFloat(msg.memory.usedPercent)
            ]),
            12: .array(msg.temperatures.map {
                .array([.text($0.source), .text($0.label), safeFloat($0.temperatureC)])
            }),
            13: .array([
                .fromNullableDouble(msg.power.cpuPowerWatts),
                .fromNullableDouble(msg.power.gpuPowerWatts),
                .fromNullableDouble(msg.power.totalSystemWatts),
                .array(msg.power.fanRpms.map(safeFloat)),
                .array([
                    .bool(msg.power.battery.isPresent),
                    .fromNullableDouble(msg.power.battery.chargePercent),
                    .fromNullableDouble(msg.power.battery.powerWatts),
                    .fromNullableBool(msg.power.battery.isCharging),
                    .fromNullableString(msg.power.battery.statusText)
                ])
            ]),
            14: .array([
                safeFloat(msg.storage.totalReadBytesPerSec),
                safeFloat(msg.storage.totalWriteBytesPerSec),
                .fromNullableDouble(msg.storage.maxActivePercent),
                .array(msg.storage.drives.map {
                    .array([
                        .fromNullableDouble($0.temperatureC),
                        .fromNullableDouble($0.readBytesPerSec),
                        .fromNullableDouble($0.writeBytesPerSec),
                        .fromNullableDouble($0.activePercent)
                    ])
                })
            ]),
            15: .array([
                .text(msg.network.adapterName),
                safeFloat(msg.network.downloadBytesPerSec),
                safeFloat(msg.network.uploadBytesPerSec),
                .fromNullableString(msg.network.linkSpeedText),
                .bool(msg.network.isConnected)
            ]),
            16: .array([
                .bool(msg.npu.isAvailable),
                .fromNullableDouble(msg.npu.utilizationPercent)
            ])
        ]
        return try encodeFrame(type: .telemetryTick, payload: try CborCodec.encode(.intMap(map)))
    }

    public static func encodeProcessSubscribe(_ msg: ProcessSubscribeMessage) throws -> Data {
        var map: [UInt64: CborValue] = [0: .uint(UInt64(msg.mode.rawValue))]
        if let pid = msg.pid {
            map[1] = .fromInt(pid)
        }
        return try encodeFrame(type: .processSubscribe, payload: try CborCodec.encode(.intMap(map)))
    }

    public static func encodeProcessUnsubscribe() throws -> Data {
        try encodeFrame(type: .processUnsubscribe, payload: try CborCodec.encode(.intMap([:])))
    }

    public static func encodeProcessListTick(_ msg: ProcessListTickMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .fromInt64(msg.timestampUnixMs),
            1: .array(msg.processes.map(encodeProcess))
        ]))
        return try encodeFrame(type: .processListTick, payload: payload)
    }

    public static func encodeSingleProcessTick(_ msg: SingleProcessTickMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .fromInt64(msg.timestampUnixMs),
            1: msg.process.map(encodeProcess) ?? .null
        ]))
        return try encodeFrame(type: .singleProcessTick, payload: payload)
    }

    public static func encodePing(_ msg: PingMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .uint(msg.seq),
            1: .fromInt64(msg.sentUnixMs)
        ]))
        return try encodeFrame(type: .ping, payload: payload)
    }

    public static func encodePong(_ msg: PongMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .uint(msg.seq),
            1: .fromInt64(msg.sentUnixMs)
        ]))
        return try encodeFrame(type: .pong, payload: payload)
    }

    public static func encodeError(_ msg: WireErrorMessage) throws -> Data {
        let payload = try CborCodec.encode(.intMap([
            0: .uint(UInt64(msg.code.rawValue)),
            1: .text(msg.message)
        ]))
        return try encodeFrame(type: .error, payload: payload)
    }

    // ---- Decoders ----

    public static func decodeClientHello(_ payload: Data) throws -> ClientHelloMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        return ClientHelloMessage(
            protocolVersion: try requireKey(map, 0).asInt(),
            token: try requireKey(map, 1).asText(),
            clientName: try requireKey(map, 2).asText(),
            intervalMs: AppSettings.normalizeSamplingIntervalMs(try requireKey(map, 3).asInt())
        )
    }

    public static func decodeServerManifest(_ payload: Data) throws -> ServerManifestMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        return ServerManifestMessage(
            protocolVersion: try requireKey(map, 0).asInt(),
            agentId: try requireKey(map, 1).asText(),
            hostname: try requireKey(map, 2).asText(),
            osKind: try requireKey(map, 3).asText(),
            osVersion: try requireKey(map, 4).asText(),
            arch: try requireKey(map, 5).asText(),
            agentVersion: try requireKey(map, 6).asText(),
            cpuName: try requireKey(map, 7).asText(),
            physicalCoreCount: try requireKey(map, 8).asInt(),
            logicalThreadCount: try requireKey(map, 9).asInt(),
            physicalCoreLabels: try requireKey(map, 10).asArray().map { try $0.asText() },
            logicalThreadLabels: try requireKey(map, 11).asArray().map { try $0.asText() },
            gpuName: try requireKey(map, 12).asText(),
            gpuVramTotalMB: try map[13]?.asNullableDouble(),
            memoryTotalGB: try requireKey(map, 14).asDouble(),
            driveNames: try requireKey(map, 15).asArray().map { try $0.asText() },
            fanNames: try requireKey(map, 16).asArray().map { try $0.asText() },
            npuName: try map[17]?.asNullableText(),
            hasBattery: try requireKey(map, 18).asBool(),
            isElevated: try requireKey(map, 19).asBool(),
            hasHardwareSensors: try requireKey(map, 20).asBool()
        )
    }

    public static func decodeSetCadence(_ payload: Data) throws -> SetCadenceMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        return SetCadenceMessage(intervalMs: AppSettings.normalizeSamplingIntervalMs(try requireKey(map, 0).asInt()))
    }

    public static func decodeTelemetryTick(_ payload: Data) throws -> TelemetryTickMessage {
        let map = try CborCodec.decode(payload).asIntMap()

        let gpuArr = try requireArrayLen(requireKey(map, 10), 8)
        let gpu = WireGpuMetrics(
            utilizationPercent: try gpuArr[0].asNullableDouble(),
            coreClockMHz: try gpuArr[1].asNullableDouble(),
            temperatureC: try gpuArr[2].asNullableDouble(),
            hotspotTempC: try gpuArr[3].asNullableDouble(),
            powerWatts: try gpuArr[4].asNullableDouble(),
            vramUsedMB: try gpuArr[5].asNullableDouble(),
            sharedMemoryUsedMB: try gpuArr[6].asNullableDouble(),
            isSharedPackagePower: try gpuArr[7].asBool()
        )

        let memArr = try requireArrayLen(requireKey(map, 11), 6)
        let mem = WireMemoryMetrics(
            usedGB: try memArr[0].asDouble(),
            availableGB: try memArr[1].asDouble(),
            committedGB: try memArr[2].asNullableDouble(),
            commitLimitGB: try memArr[3].asNullableDouble(),
            cachedGB: try memArr[4].asNullableDouble(),
            usedPercent: try memArr[5].asDouble()
        )

        let temps = try requireKey(map, 12).asArray().map { item -> TemperatureReading in
            let a = try requireArrayLen(item, 3)
            return TemperatureReading(source: try a[0].asText(), label: try a[1].asText(), temperatureC: try a[2].asDouble())
        }

        let pwrArr = try requireArrayLen(requireKey(map, 13), 5)
        let batArr = try requireArrayLen(pwrArr[4], 5)
        let power = WirePowerMetrics(
            cpuPowerWatts: try pwrArr[0].asNullableDouble(),
            gpuPowerWatts: try pwrArr[1].asNullableDouble(),
            totalSystemWatts: try pwrArr[2].asNullableDouble(),
            fanRpms: try pwrArr[3].asArray().map { try $0.asDouble() },
            battery: BatteryTelemetry(
                isPresent: try batArr[0].asBool(),
                chargePercent: try batArr[1].asNullableDouble(),
                powerWatts: try batArr[2].asNullableDouble(),
                isCharging: try batArr[3].asNullableBool(),
                statusText: try batArr[4].asNullableText()
            )
        )

        let stoArr = try requireArrayLen(requireKey(map, 14), 4)
        let drives = try stoArr[3].asArray().map { item -> WireDriveMetrics in
            let a = try requireArrayLen(item, 4)
            return WireDriveMetrics(
                temperatureC: try a[0].asNullableDouble(),
                readBytesPerSec: try a[1].asNullableDouble(),
                writeBytesPerSec: try a[2].asNullableDouble(),
                activePercent: try a[3].asNullableDouble()
            )
        }
        let storage = WireStorageMetrics(
            totalReadBytesPerSec: try stoArr[0].asDouble(),
            totalWriteBytesPerSec: try stoArr[1].asDouble(),
            maxActivePercent: try stoArr[2].asNullableDouble(),
            drives: drives
        )

        let netArr = try requireArrayLen(requireKey(map, 15), 5)
        let network = NetworkTelemetry(
            adapterName: try netArr[0].asText(),
            downloadBytesPerSec: try netArr[1].asDouble(),
            uploadBytesPerSec: try netArr[2].asDouble(),
            linkSpeedText: try netArr[3].asNullableText(),
            isConnected: try netArr[4].asBool()
        )

        let npuArr = try requireArrayLen(requireKey(map, 16), 2)
        let npu = WireNpuMetrics(isAvailable: try npuArr[0].asBool(), utilizationPercent: try npuArr[1].asNullableDouble())

        return TelemetryTickMessage(
            timestampUnixMs: try requireKey(map, 0).asInt64(),
            uptimeSeconds: try requireKey(map, 1).asDouble(),
            processCount: try requireKey(map, 2).asInt(),
            threadCount: try requireKey(map, 3).asInt(),
            cpuTotalLoadPercent: try requireKey(map, 4).asDouble(),
            cpuClockMHz: try map[5]?.asNullableDouble(),
            cpuPackageTempC: try map[6]?.asNullableDouble(),
            cpuPowerWatts: try map[7]?.asNullableDouble(),
            physicalCoreMetrics: try requireKey(map, 8).asArray().map(decodeCore),
            logicalThreadMetrics: try requireKey(map, 9).asArray().map(decodeCore),
            gpu: gpu,
            memory: mem,
            temperatures: temps,
            power: power,
            storage: storage,
            network: network,
            npu: npu
        )
    }

    public static func decodeProcessSubscribe(_ payload: Data) throws -> ProcessSubscribeMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        let raw = try requireKey(map, 0).asUInt64()
        guard let u32 = UInt32(exactly: raw), let mode = ProcessSubscriptionMode(rawValue: u32) else {
            throw CborFormatError.invalidData("Invalid ProcessSubscriptionMode \(raw).")
        }
        return ProcessSubscribeMessage(mode: mode, pid: try map[1]?.asNullableInt())
    }

    public static func decodeProcessUnsubscribe(_ payload: Data) throws -> ProcessUnsubscribeMessage {
        _ = try CborCodec.decode(payload).asIntMap()
        return ProcessUnsubscribeMessage()
    }

    public static func decodeProcessListTick(_ payload: Data) throws -> ProcessListTickMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        return ProcessListTickMessage(
            timestampUnixMs: try requireKey(map, 0).asInt64(),
            processes: try requireKey(map, 1).asArray().map(decodeProcess)
        )
    }

    public static func decodeSingleProcessTick(_ payload: Data) throws -> SingleProcessTickMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        let procVal = try requireKey(map, 1)
        let proc: ProcessMetricsSnapshot? = (procVal == .null) ? nil : try decodeProcess(procVal)
        return SingleProcessTickMessage(timestampUnixMs: try requireKey(map, 0).asInt64(), process: proc)
    }

    public static func decodePing(_ payload: Data) throws -> PingMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        return PingMessage(seq: try requireKey(map, 0).asUInt64(), sentUnixMs: try requireKey(map, 1).asInt64())
    }

    public static func decodePong(_ payload: Data) throws -> PongMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        return PongMessage(seq: try requireKey(map, 0).asUInt64(), sentUnixMs: try requireKey(map, 1).asInt64())
    }

    public static func decodeError(_ payload: Data) throws -> WireErrorMessage {
        let map = try CborCodec.decode(payload).asIntMap()
        let raw = try requireKey(map, 0).asUInt64()
        let code = UInt32(exactly: raw).flatMap(WireErrorCode.init(rawValue:)) ?? .internalError
        return WireErrorMessage(code: code, message: try requireKey(map, 1).asText())
    }

    // ---- Helpers ----

    private static func safeFloat(_ v: Double) -> CborValue {
        .float64(v.isFinite ? (v == 0.0 ? 0.0 : v) : 0.0)
    }

    private static func encodeCore(_ c: WireCoreMetrics) -> CborValue {
        .array([
            safeFloat(c.loadPercent),
            .fromNullableDouble(c.clockMHz),
            .fromNullableDouble(c.temperatureC),
            .fromNullableDouble(c.powerWatts)
        ])
    }

    private static func decodeCore(_ v: CborValue) throws -> WireCoreMetrics {
        let a = try requireArrayLen(v, 4)
        return WireCoreMetrics(
            loadPercent: try a[0].asDouble(),
            clockMHz: try a[1].asNullableDouble(),
            temperatureC: try a[2].asNullableDouble(),
            powerWatts: try a[3].asNullableDouble()
        )
    }

    private static func encodeProcess(_ p: ProcessMetricsSnapshot) -> CborValue {
        let createMs: Int64? = p.createTimeUtc.map { Int64(($0.timeIntervalSince1970 * 1000.0).rounded()) }
        return .array([
            .fromInt(p.pid),
            .fromNullableInt(p.parentPid),
            .text(p.name),
            safeFloat(p.cpuPercent),
            .fromInt64(p.workingSetBytes),
            .fromInt64(p.privateBytes),
            safeFloat(p.diskBytesPerSec),
            .fromNullableDouble(p.gpuPercent),
            .fromInt(p.threadCount),
            .fromInt(p.handleCount),
            .fromNullableDouble(p.uptimeSeconds),
            .bool(p.isExited),
            .fromNullableInt64(createMs)
        ])
    }

    private static func decodeProcess(_ v: CborValue) throws -> ProcessMetricsSnapshot {
        let a = try requireArrayLen(v, 13)
        let uptime = try a[10].asNullableDouble()
        let createMs = try a[12].asNullableInt64()
        return ProcessMetricsSnapshot(
            pid: try a[0].asInt(),
            parentPid: try a[1].asNullableInt(),
            name: try a[2].asText(),
            cpuPercent: try a[3].asDouble(),
            workingSetBytes: try a[4].asInt64(),
            privateBytes: try a[5].asInt64(),
            diskBytesPerSec: try a[6].asDouble(),
            gpuPercent: try a[7].asNullableDouble(),
            threadCount: try a[8].asInt(),
            handleCount: try a[9].asInt(),
            uptimeSeconds: (uptime != nil && uptime!.isFinite && uptime! >= 0) ? uptime : nil,
            isExited: try a[11].asBool(),
            createTimeUtc: createMs.map { Date(timeIntervalSince1970: Double($0) / 1000.0) }
        )
    }

    private static func requireKey(_ map: [UInt64: CborValue], _ key: UInt64) throws -> CborValue {
        guard let v = map[key] else {
            throw CborFormatError.invalidData("Missing required CBOR key \(key).")
        }
        return v
    }

    private static func requireArrayLen(_ val: CborValue, _ minLen: Int) throws -> [CborValue] {
        let arr = try val.asArray()
        guard arr.count >= minLen else {
            throw CborFormatError.invalidData("Expected CBOR array of length >= \(minLen), got \(arr.count).")
        }
        return arr
    }
}

/// Reassembles a static `ServerManifestMessage` and dynamic `TelemetryTickMessage` into `SystemTelemetrySnapshot`.
public enum RemoteSnapshotReassembler {
    public static func reassemble(manifest: ServerManifestMessage, tick: TelemetryTickMessage) -> SystemTelemetrySnapshot {
        let physicalCores: [CoreSample] = tick.physicalCoreMetrics.enumerated().map { idx, c in
            let label = idx < manifest.physicalCoreLabels.count ? manifest.physicalCoreLabels[idx] : "C\(idx)"
            return CoreSample(index: idx, label: label, loadPercent: c.loadPercent, clockMHz: c.clockMHz, temperatureC: c.temperatureC, powerWatts: c.powerWatts)
        }
        let logicalThreads: [CoreSample] = tick.logicalThreadMetrics.enumerated().map { idx, c in
            let label = idx < manifest.logicalThreadLabels.count ? manifest.logicalThreadLabels[idx] : "T\(idx)"
            return CoreSample(index: idx, label: label, loadPercent: c.loadPercent, clockMHz: c.clockMHz, temperatureC: c.temperatureC, powerWatts: c.powerWatts)
        }
        let drives: [StorageDriveTelemetry] = tick.storage.drives.enumerated().map { idx, d in
            let name = idx < manifest.driveNames.count ? manifest.driveNames[idx] : "Drive #\(idx + 1)"
            return StorageDriveTelemetry(name: name, temperatureC: d.temperatureC, readBytesPerSec: d.readBytesPerSec, writeBytesPerSec: d.writeBytesPerSec, activePercent: d.activePercent)
        }
        let fans: [FanReading] = tick.power.fanRpms.enumerated().map { idx, rpm in
            let name = idx < manifest.fanNames.count ? manifest.fanNames[idx] : "Fan #\(idx + 1)"
            return FanReading(name: name, rpm: rpm)
        }

        return SystemTelemetrySnapshot(
            timestampUtc: Date(timeIntervalSince1970: Double(tick.timestampUnixMs) / 1000.0),
            uptimeSeconds: max(0.0, tick.uptimeSeconds),
            processCount: tick.processCount,
            threadCount: tick.threadCount,
            isElevated: manifest.isElevated,
            hasHardwareSensors: manifest.hasHardwareSensors,
            cpu: CpuTelemetry(
                name: manifest.cpuName,
                totalLoadPercent: tick.cpuTotalLoadPercent,
                clockMHz: tick.cpuClockMHz,
                packageTempC: tick.cpuPackageTempC,
                powerWatts: tick.cpuPowerWatts,
                physicalCoreCount: max(manifest.physicalCoreCount, physicalCores.count),
                logicalThreadCount: max(manifest.logicalThreadCount, logicalThreads.count),
                logicalThreads: logicalThreads,
                physicalCores: physicalCores
            ),
            gpu: GpuTelemetry(
                name: manifest.gpuName,
                utilizationPercent: tick.gpu.utilizationPercent,
                coreClockMHz: tick.gpu.coreClockMHz,
                temperatureC: tick.gpu.temperatureC,
                hotspotTempC: tick.gpu.hotspotTempC,
                powerWatts: tick.gpu.powerWatts,
                vramUsedMB: tick.gpu.vramUsedMB,
                vramTotalMB: manifest.gpuVramTotalMB,
                sharedMemoryUsedMB: tick.gpu.sharedMemoryUsedMB,
                isSharedPackagePower: tick.gpu.isSharedPackagePower
            ),
            memory: MemoryTelemetry(
                usedGB: tick.memory.usedGB,
                totalGB: manifest.memoryTotalGB,
                availableGB: tick.memory.availableGB,
                committedGB: tick.memory.committedGB,
                commitLimitGB: tick.memory.commitLimitGB,
                cachedGB: tick.memory.cachedGB,
                usedPercent: tick.memory.usedPercent
            ),
            temperatures: tick.temperatures,
            powerCooling: PowerCoolingTelemetry(
                cpuPowerWatts: tick.power.cpuPowerWatts,
                gpuPowerWatts: tick.power.gpuPowerWatts,
                totalSystemWatts: tick.power.totalSystemWatts,
                fans: fans,
                battery: tick.power.battery
            ),
            storage: StorageTelemetry(
                totalReadBytesPerSec: tick.storage.totalReadBytesPerSec,
                totalWriteBytesPerSec: tick.storage.totalWriteBytesPerSec,
                maxActivePercent: tick.storage.maxActivePercent,
                drives: drives
            ),
            network: tick.network,
            npu: NpuTelemetry(
                isAvailable: tick.npu.isAvailable,
                name: manifest.npuName,
                utilizationPercent: tick.npu.utilizationPercent
            )
        )
    }
}

/// Endpoint parser, SHA-256 fingerprint formatter, constant-time token compare, and backoff schedule.
public enum RemoteEndpointHelpers {
    private static let backoffScheduleMs: [Int] = [1000, 2000, 4000, 8000, 15000, 30000]

    public static func formatFingerprintSha256(_ digest: Data) -> String {
        guard digest.count == 32 else { return "" }
        return digest.map { String(format: "%02X", $0) }.joined(separator: ":")
    }

    public static func normalizeFingerprint(_ fingerprint: String?) -> String {
        guard let raw = fingerprint else { return "" }
        let hexChars = raw.uppercased().filter { ("0"..."9").contains($0) || ("A"..."F").contains($0) }
        guard hexChars.count == 64 else { return "" }
        var pairs: [String] = []
        pairs.reserveCapacity(32)
        var idx = hexChars.startIndex
        for _ in 0..<32 {
            let next = hexChars.index(idx, offsetBy: 2)
            pairs.append(String(hexChars[idx..<next]))
            idx = next
        }
        return pairs.joined(separator: ":")
    }

    public static func fixedTimeTokenEquals(_ left: String?, _ right: String?) -> Bool {
        guard let l = left, let r = right, !l.isEmpty, !r.isEmpty else { return false }
        let a = Array(l.utf8)
        let b = Array(r.utf8)
        guard a.count == b.count else { return false }
        var diff: UInt8 = 0
        for i in 0..<a.count {
            diff |= a[i] ^ b[i]
        }
        return diff == 0
    }

    public static func parseEndpoint(_ input: String?) -> (host: String, port: Int)? {
        guard let raw = input else { return nil }
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, !trimmed.contains(" "), !trimmed.contains("\t") else { return nil }

        if trimmed.hasPrefix("[") {
            guard let closeIdx = trimmed.firstIndex(of: "]") else { return nil }
            let start = trimmed.index(after: trimmed.startIndex)
            guard closeIdx > start else { return nil }
            let ipv6Host = String(trimmed[start..<closeIdx])
            let afterClose = trimmed.index(after: closeIdx)
            if afterClose == trimmed.endIndex {
                return (ipv6Host, TesselWireConstants.defaultPort)
            }
            guard trimmed[afterClose] == ":" else { return nil }
            let portStr = String(trimmed[trimmed.index(after: afterClose)...])
            guard let p = Int(portStr), p >= 1, p <= 65535 else { return nil }
            return (ipv6Host, p)
        }

        if let firstColon = trimmed.firstIndex(of: ":"),
           let lastColon = trimmed.lastIndex(of: ":"),
           firstColon == lastColon {
            let h = String(trimmed[..<firstColon])
            let pStr = String(trimmed[trimmed.index(after: firstColon)...])
            guard !h.isEmpty, isValidHostToken(h), let p = Int(pStr), p >= 1, p <= 65535 else { return nil }
            return (h, p)
        }

        guard isValidHostToken(trimmed) else { return nil }
        if !trimmed.contains(".") && trimmed.lowercased() != "localhost" {
            return nil
        }
        return (trimmed, TesselWireConstants.defaultPort)
    }

    public static func computeReconnectBackoffMs(attempt: Int) -> Int {
        let clamped = min(max(attempt, 0), backoffScheduleMs.count - 1)
        return backoffScheduleMs[clamped]
    }

    private static func isValidHostToken(_ h: String) -> Bool {
        guard !h.isEmpty, h.count <= 253 else { return false }
        for scalar in h.unicodeScalars {
            let isAlnum = CharacterSet.alphanumerics.contains(scalar)
            if !(isAlnum || scalar == "." || scalar == "-" || scalar == "_") {
                return false
            }
        }
        return true
    }
}
