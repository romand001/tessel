import Foundation

/// Toggle mode for the Compact Core Matrix on the CPU card.
public enum CoreDisplayMode: String, Codable, Equatable, Sendable, CaseIterable {
    case physical = "Physical"
    case logical = "Logical"
}

/// Persisted metadata for a paired remote Tessel agent (tokens live in macOS Keychain, never in settings.json).
public struct SavedRemoteDevice: Codable, Equatable, Identifiable, Sendable {
    public var id: String { deviceId }
    public var deviceId: String
    public var displayName: String
    public var host: String
    public var port: Int
    public var certificateFingerprintSha256: String
    public var osKind: String?
    public var sshUsername: String?
    public var sshPort: Int?

    public init(
        deviceId: String,
        displayName: String,
        host: String,
        port: Int = TesselWireConstants.defaultPort,
        certificateFingerprintSha256: String,
        osKind: String? = nil,
        sshUsername: String? = nil,
        sshPort: Int? = nil
    ) {
        self.deviceId = deviceId
        self.displayName = displayName
        self.host = host
        self.port = (port >= 1 && port <= 65535) ? port : TesselWireConstants.defaultPort
        self.certificateFingerprintSha256 = RemoteEndpointHelpers.normalizeFingerprint(certificateFingerprintSha256)
        self.osKind = osKind
        let trimmedUser = sshUsername?.trimmingCharacters(in: .whitespacesAndNewlines)
        self.sshUsername = (trimmedUser?.isEmpty == false) ? trimmedUser : nil
        self.sshPort = sshPort.flatMap { (1...65535).contains($0) ? $0 : nil }
    }
}

/// User preferences persisted locally between launches.
public struct AppSettings: Codable, Equatable, Sendable {
    public static let fastIntervalMs: Int = 500
    public static let defaultIntervalMs: Int = 1000
    public static let slowIntervalMs: Int = 2000

    public var windowLeft: Double?
    public var windowTop: Double?
    public var windowWidth: Double
    public var windowHeight: Double
    public var alwaysOnTop: Bool
    public var samplingIntervalMs: Int
    public var coreDisplayMode: CoreDisplayMode
    public var savedRemoteDevices: [SavedRemoteDevice]
    public var workspaceLayout: WorkspaceState?

    private enum CodingKeys: String, CodingKey {
        case windowLeft, windowTop, windowWidth, windowHeight, alwaysOnTop, samplingIntervalMs, coreDisplayMode
        case savedRemoteDevices, workspaceLayout
    }

    public init(
        windowLeft: Double? = nil,
        windowTop: Double? = nil,
        windowWidth: Double = 1240,
        windowHeight: Double = 780,
        alwaysOnTop: Bool = false,
        samplingIntervalMs: Int = AppSettings.defaultIntervalMs,
        coreDisplayMode: CoreDisplayMode = .physical,
        savedRemoteDevices: [SavedRemoteDevice] = [],
        workspaceLayout: WorkspaceState? = nil
    ) {
        self.windowLeft = windowLeft
        self.windowTop = windowTop
        self.windowWidth = windowWidth
        self.windowHeight = windowHeight
        self.alwaysOnTop = alwaysOnTop
        self.samplingIntervalMs = samplingIntervalMs
        self.coreDisplayMode = coreDisplayMode
        self.savedRemoteDevices = savedRemoteDevices
        self.workspaceLayout = workspaceLayout
    }

    /// Backward-compatible decoder so existing pre-workspace `settings.json` files load cleanly.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.windowLeft = try c.decodeIfPresent(Double.self, forKey: .windowLeft)
        self.windowTop = try c.decodeIfPresent(Double.self, forKey: .windowTop)
        self.windowWidth = try c.decodeIfPresent(Double.self, forKey: .windowWidth) ?? 1240
        self.windowHeight = try c.decodeIfPresent(Double.self, forKey: .windowHeight) ?? 780
        self.alwaysOnTop = try c.decodeIfPresent(Bool.self, forKey: .alwaysOnTop) ?? false
        self.samplingIntervalMs = try c.decodeIfPresent(Int.self, forKey: .samplingIntervalMs) ?? AppSettings.defaultIntervalMs
        self.coreDisplayMode = try c.decodeIfPresent(CoreDisplayMode.self, forKey: .coreDisplayMode) ?? .physical
        self.savedRemoteDevices = try c.decodeIfPresent([SavedRemoteDevice].self, forKey: .savedRemoteDevices) ?? []
        self.workspaceLayout = try c.decodeIfPresent(WorkspaceState.self, forKey: .workspaceLayout)
    }

    /// Normalizes a persisted or requested interval to one of the supported cadences (500, 1000, 2000 ms).
    public static func normalizeSamplingIntervalMs(_ ms: Int) -> Int {
        if ms <= 750 { return fastIntervalMs }
        if ms >= 1500 { return slowIntervalMs }
        return defaultIntervalMs
    }

    /// Sanitizes saved remote device metadata (deduplicating by deviceId and normalizing port/fingerprint).
    public static func normalizeSavedRemoteDevices(_ devices: [SavedRemoteDevice]) -> [SavedRemoteDevice] {
        var result: [SavedRemoteDevice] = []
        var seen = Set<String>()
        for d in devices {
            let id = d.deviceId.trimmingCharacters(in: .whitespacesAndNewlines)
            let host = d.host.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !id.isEmpty, !host.isEmpty, id != PaneWorkspaceEngine.localDeviceId, seen.insert(id).inserted else {
                continue
            }
            let display = d.displayName.trimmingCharacters(in: .whitespacesAndNewlines)
            result.append(SavedRemoteDevice(
                deviceId: id,
                displayName: display.isEmpty ? host : display,
                host: host,
                port: d.port,
                certificateFingerprintSha256: d.certificateFingerprintSha256,
                osKind: d.osKind,
                sshUsername: d.sshUsername,
                sshPort: d.sshPort
            ))
        }
        return result
    }
}

/// Immutable rectangular bounds for clamping persisted window positions safely to visible displays.
public struct WindowBounds: Equatable, Sendable {
    public let left: Double
    public let top: Double
    public let width: Double
    public let height: Double

    public init(left: Double, top: Double, width: Double, height: Double) {
        self.left = left
        self.top = top
        self.width = width
        self.height = height
    }
}

/// Ensures restored window bounds stay within minimum dimensions and visible screen area.
public enum WindowBoundsClamper {
    public static let minWidth: Double = 240.0
    public static let minHeight: Double = 320.0
    private static let minVisibleEdge: Double = 80.0

    /// Clamps saved window coordinates against virtual screen bounds so the window never opens off-screen.
    public static func clamp(
        savedLeft: Double?,
        savedTop: Double?,
        savedWidth: Double,
        savedHeight: Double,
        virtualLeft: Double,
        virtualTop: Double,
        virtualWidth: Double,
        virtualHeight: Double
    ) -> WindowBounds {
        let safeVirtualLeft = virtualLeft.isFinite ? virtualLeft : 0.0
        let safeVirtualTop = virtualTop.isFinite ? virtualTop : 0.0
        let safeVirtualWidth = virtualWidth.isFinite ? max(minWidth, virtualWidth) : 1240.0
        let safeVirtualHeight = virtualHeight.isFinite ? max(minHeight, virtualHeight) : 780.0

        let width = savedWidth.isFinite
            ? min(max(savedWidth, minWidth), safeVirtualWidth)
            : min(1240.0, safeVirtualWidth)

        let height = savedHeight.isFinite
            ? min(max(savedHeight, minHeight), safeVirtualHeight)
            : min(780.0, safeVirtualHeight)

        // Center within virtual screen when no prior position exists
        let rawLeft: Double
        if let l = savedLeft, l.isFinite {
            rawLeft = l
        } else {
            rawLeft = safeVirtualLeft + (safeVirtualWidth - width) / 2.0
        }

        let rawTop: Double
        if let t = savedTop, t.isFinite {
            rawTop = t
        } else {
            rawTop = safeVirtualTop + (safeVirtualHeight - height) / 2.0
        }

        // Keep at least minVisibleEdge points inside the virtual screen and top bar reachable
        let maxLeft = safeVirtualLeft + safeVirtualWidth - min(minVisibleEdge, width)
        let minLeft = safeVirtualLeft - width + min(minVisibleEdge, width)
        let maxTop = safeVirtualTop + safeVirtualHeight - min(minVisibleEdge, height)

        let clampedLeft = min(max(rawLeft, minLeft), maxLeft)
        let clampedTop = min(max(rawTop, safeVirtualTop), max(safeVirtualTop, maxTop))

        return WindowBounds(left: clampedLeft, top: clampedTop, width: width, height: height)
    }
}
