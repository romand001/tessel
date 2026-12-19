import Foundation

/// Toggle mode for the Compact Core Matrix on the CPU card.
public enum CoreDisplayMode: String, Codable, Equatable, Sendable, CaseIterable {
    case physical = "Physical"
    case logical = "Logical"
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

    public init(
        windowLeft: Double? = nil,
        windowTop: Double? = nil,
        windowWidth: Double = 1240,
        windowHeight: Double = 780,
        alwaysOnTop: Bool = false,
        samplingIntervalMs: Int = AppSettings.defaultIntervalMs,
        coreDisplayMode: CoreDisplayMode = .physical
    ) {
        self.windowLeft = windowLeft
        self.windowTop = windowTop
        self.windowWidth = windowWidth
        self.windowHeight = windowHeight
        self.alwaysOnTop = alwaysOnTop
        self.samplingIntervalMs = samplingIntervalMs
        self.coreDisplayMode = coreDisplayMode
    }

    /// Normalizes a persisted or requested interval to one of the supported cadences (500, 1000, 2000 ms).
    public static func normalizeSamplingIntervalMs(_ ms: Int) -> Int {
        if ms <= 750 { return fastIntervalMs }
        if ms >= 1500 { return slowIntervalMs }
        return defaultIntervalMs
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
