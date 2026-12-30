import Foundation

/// Canonical Obsidian Telemetry design tokens synchronized with `shared/design-tokens.json`.
public enum ObsidianDesignTokens {
    public static let appName = "Tessel"
    public static let wordmark = "TESSEL"
    public static let titlebarHeight: Double = 32.0
    public static let logoMarkSize: Double = 16.0

    // Palette hex codes (#RRGGBB)
    public static let canvasHex = "#0E1014"
    public static let cardSurfaceHex = "#161920"
    public static let secondarySurfaceHex = "#1C2029"
    public static let elevatedSurfaceHex = "#212632"
    public static let hairlineBorderHex = "#262B36"
    public static let activeBorderHex = "#353D4D"
    public static let primaryTextHex = "#F0F3F8"
    public static let secondaryTextHex = "#C2C9D6"
    public static let mutedTextHex = "#8B93A4"
    public static let modalScrimHex = "#07090C"
    public static let modalScrimAlphaHex = "B8"
    public static let logoInnerAccentHex = "#1E3A4C"

    // Functional severity hex codes (#RRGGBB)
    public static let severityUnknownHex = "#8B93A4"
    public static let severityNominalHex = "#38BDF8"
    public static let severityWarmHex = "#F59E0B"
    public static let severityHotHex = "#F43F5E"
    public static let secondaryAccentHex = "#818CF8"
    public static let emeraldAccentHex = "#34D399"

    // Sparkline fill alphas
    public static let themeFillAlphaHex = "24"
    public static let brushUnknownAlphaHex = "20"
    public static let brushSeverityAlphaHex = "28"

    // Interactive control geometry tokens (synchronized with shared/design-tokens.json controls)
    public static let toggleSwitchTrackWidth: Double = 34.0
    public static let toggleSwitchTrackHeight: Double = 18.0
    public static let toggleSwitchTrackCornerRadius: Double = 9.0
    public static let toggleSwitchThumbDiameter: Double = 12.0
    public static let toggleSwitchThumbInset: Double = 2.0
    public static let toggleChipCornerRadius: Double = 5.0
    public static let toggleChipIndicatorDiameter: Double = 6.0
    public static let settingsGroupCornerRadius: Double = 6.0
    public static let settingsRowCornerRadius: Double = 5.0

    /// Adaptive card padding [left, top, right, bottom] matching TileDensityToPaddingConverter.
    public static func cardPadding(tier: TileDensityTier, disposition: PackingDisposition) -> (Double, Double, Double, Double) {
        if disposition == .miniStrip { return (6, 3, 6, 3) }
        if disposition == .horizontalRibbon { return (3, 2, 3, 2) }
        switch tier {
        case .full: return (10, 8, 10, 8)
        case .compact: return (7, 5, 7, 5)
        case .micro: return (4, 3, 4, 3)
        }
    }

    /// Adaptive card margin [left, top, right, bottom] matching TileDensityToMarginConverter.
    public static func cardMargin(tier: TileDensityTier, disposition: PackingDisposition) -> (Double, Double, Double, Double) {
        if disposition == .miniStrip { return (2, 1.5, 2, 1.5) }
        if disposition == .horizontalRibbon { return (1.5, 1.5, 1.5, 1.5) }
        switch tier {
        case .full: return (4, 4, 4, 4)
        case .compact: return (3, 3, 3, 3)
        case .micro: return (2, 2, 2, 2)
        }
    }
}
