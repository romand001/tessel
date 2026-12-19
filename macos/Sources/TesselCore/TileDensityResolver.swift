import Foundation

/// Canonical identifiers for every top-level dashboard telemetry tile.
public enum DashboardTileId: String, Codable, Equatable, Hashable, Sendable, CaseIterable {
    case cpu = "Cpu"
    case gpu = "Gpu"
    case memory = "Memory"
    case thermalsPower = "ThermalsPower"
    case storage = "Storage"
    case network = "Network"
    case npu = "Npu"
}

/// Inside-tile content density tier governing which secondary metrics collapse into hover tooltips.
public enum TileDensityTier: String, Codable, Equatable, Sendable {
    case full = "Full"
    case compact = "Compact"
    case micro = "Micro"
}

/// Resolves the adaptive inside-tile density tier from a tile's allocated rectangle dimensions.
public enum TileDensityResolver {
    public static let microMaxWidth: Double = 175.0
    public static let microMaxHeight: Double = 125.0
    public static let thermalsPowerMicroMaxHeight: Double = 145.0
    public static let compactMaxWidth: Double = 230.0
    public static let compactMaxHeight: Double = 200.0

    /// Selects Full, Compact, or Micro for a tile based on its allocated width and height.
    public static func resolve(tileId: DashboardTileId, width: Double, height: Double) -> TileDensityTier {
        if !width.isFinite || !height.isFinite || width <= 0.0 || height <= 0.0 {
            return .micro
        }

        let microHeightThreshold = tileId == .thermalsPower
            ? thermalsPowerMicroMaxHeight
            : microMaxHeight

        if width < microMaxWidth || height < microHeightThreshold {
            return .micro
        }

        if width < compactMaxWidth || height < compactMaxHeight {
            return .compact
        }

        return .full
    }
}
