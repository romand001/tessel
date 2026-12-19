import SwiftUI
import TesselCore

/// SwiftUI colors and typography for Tessel's Obsidian Telemetry visual system,
/// sourced directly from `ObsidianDesignTokens` (`shared/design-tokens.json`).
public enum ObsidianTheme {
    public static let canvas = color(hex: ObsidianDesignTokens.canvasHex)
    public static let cardSurface = color(hex: ObsidianDesignTokens.cardSurfaceHex)
    public static let secondarySurface = color(hex: ObsidianDesignTokens.secondarySurfaceHex)
    public static let elevatedSurface = color(hex: ObsidianDesignTokens.elevatedSurfaceHex)
    public static let hairlineBorder = color(hex: ObsidianDesignTokens.hairlineBorderHex)
    public static let activeBorder = color(hex: ObsidianDesignTokens.activeBorderHex)
    public static let primaryText = color(hex: ObsidianDesignTokens.primaryTextHex)
    public static let secondaryText = color(hex: ObsidianDesignTokens.secondaryTextHex)
    public static let mutedText = color(hex: ObsidianDesignTokens.mutedTextHex)
    public static let modalScrim = color(hex: ObsidianDesignTokens.modalScrimHex, alphaHex: ObsidianDesignTokens.modalScrimAlphaHex)
    public static let logoInnerAccent = color(hex: ObsidianDesignTokens.logoInnerAccentHex)

    public static let severityUnknown = color(hex: ObsidianDesignTokens.severityUnknownHex)
    public static let severityNominal = color(hex: ObsidianDesignTokens.severityNominalHex)
    public static let severityWarm = color(hex: ObsidianDesignTokens.severityWarmHex)
    public static let severityHot = color(hex: ObsidianDesignTokens.severityHotHex)
    public static let secondaryAccent = color(hex: ObsidianDesignTokens.secondaryAccentHex)
    public static let emeraldAccent = color(hex: ObsidianDesignTokens.emeraldAccentHex)

    public static let unknownFill = color(hex: ObsidianDesignTokens.severityUnknownHex, alphaHex: ObsidianDesignTokens.brushUnknownAlphaHex)
    public static let nominalFill = color(hex: ObsidianDesignTokens.severityNominalHex, alphaHex: ObsidianDesignTokens.brushSeverityAlphaHex)
    public static let warmFill = color(hex: ObsidianDesignTokens.severityWarmHex, alphaHex: ObsidianDesignTokens.brushSeverityAlphaHex)
    public static let hotFill = color(hex: ObsidianDesignTokens.severityHotHex, alphaHex: ObsidianDesignTokens.brushSeverityAlphaHex)
    public static let secondaryAccentFill = color(hex: ObsidianDesignTokens.secondaryAccentHex, alphaHex: ObsidianDesignTokens.themeFillAlphaHex)
    public static let emeraldFill = color(hex: ObsidianDesignTokens.emeraldAccentHex, alphaHex: ObsidianDesignTokens.themeFillAlphaHex)

    public static func color(for severity: MetricSeverity) -> Color {
        switch severity {
        case .unknown: return severityUnknown
        case .nominal: return severityNominal
        case .warm: return severityWarm
        case .hot: return severityHot
        }
    }

    public static func fillColor(for severity: MetricSeverity) -> Color {
        switch severity {
        case .unknown: return unknownFill
        case .nominal: return nominalFill
        case .warm: return warmFill
        case .hot: return hotFill
        }
    }

    public static func color(from rgb: RgbColor) -> Color {
        Color(.sRGB, red: Double(rgb.r) / 255.0, green: Double(rgb.g) / 255.0, blue: Double(rgb.b) / 255.0, opacity: 1.0)
    }

    public static func uiFont(size: CGFloat, weight: Font.Weight = .regular) -> Font {
        .system(size: size, weight: weight, design: .default)
    }

    public static func monoFont(size: CGFloat, weight: Font.Weight = .regular) -> Font {
        .system(size: size, weight: weight, design: .monospaced)
    }

    public static func cardPaddingInsets(tier: TileDensityTier, disposition: PackingDisposition) -> EdgeInsets {
        let (l, t, r, b) = ObsidianDesignTokens.cardPadding(tier: tier, disposition: disposition)
        return EdgeInsets(top: t, leading: l, bottom: b, trailing: r)
    }

    public static func cardMarginInsets(tier: TileDensityTier, disposition: PackingDisposition) -> EdgeInsets {
        let (l, t, r, b) = ObsidianDesignTokens.cardMargin(tier: tier, disposition: disposition)
        return EdgeInsets(top: t, leading: l, bottom: b, trailing: r)
    }

    public static func color(hex: String, alphaHex: String = "FF") -> Color {
        let cleaned = hex.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        var rgbValue: UInt64 = 0
        Scanner(string: cleaned).scanHexInt64(&rgbValue)
        var alphaValue: UInt64 = 255
        Scanner(string: alphaHex).scanHexInt64(&alphaValue)

        let r = Double((rgbValue & 0xFF0000) >> 16) / 255.0
        let g = Double((rgbValue & 0x00FF00) >> 8) / 255.0
        let b = Double(rgbValue & 0x0000FF) / 255.0
        let a = Double(alphaValue & 0xFF) / 255.0
        return Color(.sRGB, red: r, green: g, blue: b, opacity: a)
    }
}
