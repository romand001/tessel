import Foundation

/// Responsive dashboard layout breakpoints.
public enum DashboardLayoutMode: String, Codable, Equatable, Sendable {
    case miniStrip = "MiniStrip"
    case compact = "Compact"
    case medium = "Medium"
    case wide = "Wide"
}

/// Resolves responsive layout mode and grid column counts from available window width.
public enum LayoutModeResolver {
    public static let miniStripMaxWidth: Double = 380.0
    public static let compactMaxWidth: Double = 680.0
    public static let mediumMaxWidth: Double = 1080.0

    /// Maps a content width in points to the active layout breakpoint.
    public static func resolve(width: Double) -> DashboardLayoutMode {
        if width.isNaN || width < miniStripMaxWidth {
            return .miniStrip
        }
        if width < compactMaxWidth {
            return .compact
        }
        if width < mediumMaxWidth {
            return .medium
        }
        return .wide
    }

    /// Calculates a balanced column count for the Compact Core Matrix based on width and tile count.
    public static func resolveCoreMatrixColumns(width: Double, tileCount: Int) -> Int {
        if tileCount <= 1 {
            return 1
        }

        let maxColumns: Int
        if width >= 1100 {
            maxColumns = 6
        } else if width >= 760 {
            maxColumns = 4
        } else if width >= 460 {
            maxColumns = 3
        } else {
            maxColumns = 2
        }

        return min(maxColumns, tileCount)
    }

    /// Determines whether the optional titlebar shortcut buttons (Devices and Processes)
    /// fit in the remaining horizontal space between the left controls and right window controls.
    public static func shouldShowTitlebarActions(
        isWindowMiniStrip: Bool,
        availableWidth: Double,
        requiredWidth: Double
    ) -> Bool {
        if isWindowMiniStrip {
            return false
        }
        guard availableWidth.isFinite, requiredWidth.isFinite else {
            return false
        }
        return requiredWidth > 0.0 && availableWidth >= requiredWidth
    }
}

/// Severity band used for subtle Obsidian Telemetry functional color shifts.
public enum MetricSeverity: String, Codable, Equatable, Sendable {
    case unknown = "Unknown"
    case nominal = "Nominal"
    case warm = "Warm"
    case hot = "Hot"
}

/// Classifies temperatures and utilization percentages into nominal, warm, or hot severity bands.
public enum ThermalThresholdClassifier {
    public static let warmTempC: Double = 70.0
    public static let hotTempC: Double = 85.0
    public static let warmLoadPercent: Double = 70.0
    public static let hotLoadPercent: Double = 90.0

    /// Classifies a hardware temperature in Celsius into a visual severity level.
    public static func classifyTemperature(
        _ tempC: Double?,
        warmThreshold: Double = warmTempC,
        hotThreshold: Double = hotTempC
    ) -> MetricSeverity {
        guard let value = tempC, value.isFinite else {
            return .unknown
        }
        if value >= hotThreshold { return .hot }
        if value >= warmThreshold { return .warm }
        return .nominal
    }

    /// Classifies a 0..100 utilization percentage into a visual severity level.
    public static func classifyLoad(
        _ percent: Double?,
        warmThreshold: Double = warmLoadPercent,
        hotThreshold: Double = hotLoadPercent
    ) -> MetricSeverity {
        guard let value = percent, value.isFinite else {
            return .unknown
        }
        if value >= hotThreshold { return .hot }
        if value >= warmThreshold { return .warm }
        return .nominal
    }

    /// Maps a temperature in Celsius onto a normalized [0.05, 1.0] thermal intensity bar ratio.
    /// Returns 0.0 for nil, NaN, or infinite readings.
    public static func computeThermalBarRatio(_ tempC: Double?) -> Double {
        guard let value = tempC, value.isFinite else {
            return 0.0
        }

        let normalized = 0.06 + (((value - 20.0) / 80.0) * 0.94)
        return min(max(normalized, 0.05), 1.0)
    }
}
