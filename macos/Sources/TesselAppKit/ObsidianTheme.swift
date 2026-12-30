import Combine
import SwiftUI
import TesselCore

/// Observable theme manager coordinating live theme preset, accent color, UI scale,
/// and visual effect updates across SwiftUI views without restarting.
@MainActor
public final class ThemeManager: ObservableObject {
    public static let shared = ThemeManager()

    @Published public private(set) var palette: ResolvedThemePalette = ThemeCatalog.resolve(themeId: .obsidianDark, accentId: .cyan)
    @Published public private(set) var revision: Int = 0

    public init() {}

    @discardableResult
    public func apply(
        themeId: ThemePresetId,
        accentId: AccentPresetId,
        uiScale: UiScalePreset? = nil,
        showSparklineFill: Bool? = nil
    ) -> ResolvedThemePalette {
        let resolved = ThemeCatalog.resolve(themeId: themeId, accentId: accentId)
        ObsidianTheme.setActivePalette(resolved)
        if let scale = uiScale {
            ObsidianTheme.setUiScaleFactor(ThemeCatalog.scaleFactor(for: scale))
        }
        if let fill = showSparklineFill {
            ObsidianTheme.setShowSparklineFill(fill)
        }
        self.palette = resolved
        self.revision &+= 1
        return resolved
    }
}

/// SwiftUI colors and typography for Tessel's visual system,
/// sourced dynamically from `ThemeCatalog` (`shared/design-tokens.json`).
public enum ObsidianTheme {
    private static let lock = NSLock()
    private static var _activePalette: ResolvedThemePalette = ThemeCatalog.resolve(themeId: .obsidianDark, accentId: .cyan)
    private static var _showSparklineFill: Bool = true
    private static var _uiScaleFactor: Double = 1.0

    public static var activePalette: ResolvedThemePalette {
        lock.lock()
        defer { lock.unlock() }
        return _activePalette
    }

    public static var showSparklineFill: Bool {
        lock.lock()
        defer { lock.unlock() }
        return _showSparklineFill
    }

    public static var uiScaleFactor: Double {
        lock.lock()
        defer { lock.unlock() }
        return _uiScaleFactor
    }

    public static func setActivePalette(_ palette: ResolvedThemePalette) {
        lock.lock()
        _activePalette = palette
        lock.unlock()
    }

    public static func setShowSparklineFill(_ show: Bool) {
        lock.lock()
        _showSparklineFill = show
        lock.unlock()
    }

    public static func setUiScaleFactor(_ scale: Double) {
        lock.lock()
        _uiScaleFactor = (scale.isFinite && scale > 0.5) ? scale : 1.0
        lock.unlock()
    }

    public static var canvas: Color { color(hex: activePalette.canvasHex) }
    public static var cardSurface: Color { color(hex: activePalette.cardSurfaceHex) }
    public static var secondarySurface: Color { color(hex: activePalette.secondarySurfaceHex) }
    public static var elevatedSurface: Color { color(hex: activePalette.elevatedSurfaceHex) }
    public static var hairlineBorder: Color { color(hex: activePalette.hairlineBorderHex) }
    public static var activeBorder: Color { color(hex: activePalette.activeBorderHex) }
    public static var primaryText: Color { color(hex: activePalette.primaryTextHex) }
    public static var secondaryText: Color { color(hex: activePalette.secondaryTextHex) }
    public static var mutedText: Color { color(hex: activePalette.mutedTextHex) }
    public static var modalScrim: Color { color(argbOrRgbHex: activePalette.modalScrimHex) }
    public static var logoInnerAccent: Color { color(hex: activePalette.logoInnerAccentHex) }

    public static var severityUnknown: Color { color(hex: activePalette.mutedTextHex) }
    public static var severityNominal: Color { color(hex: activePalette.accentHex) }
    public static var severityWarm: Color { color(hex: activePalette.severityWarmHex) }
    public static var severityHot: Color { color(hex: activePalette.severityHotHex) }
    public static var secondaryAccent: Color { color(hex: activePalette.secondaryAccentHex) }
    public static var emeraldAccent: Color { color(hex: activePalette.emeraldAccentHex) }

    public static var unknownFill: Color { color(hex: activePalette.mutedTextHex, alphaHex: ObsidianDesignTokens.brushUnknownAlphaHex) }
    public static var nominalFill: Color { color(argbOrRgbHex: activePalette.accentFillHex) }
    public static var warmFill: Color { color(argbOrRgbHex: activePalette.severityWarmFillHex) }
    public static var hotFill: Color { color(argbOrRgbHex: activePalette.severityHotFillHex) }
    public static var secondaryAccentFill: Color { color(argbOrRgbHex: activePalette.secondaryAccentFillHex) }
    public static var emeraldFill: Color { color(argbOrRgbHex: activePalette.emeraldAccentFillHex) }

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
        .system(size: size * CGFloat(uiScaleFactor), weight: weight, design: .default)
    }

    public static func monoFont(size: CGFloat, weight: Font.Weight = .regular) -> Font {
        .system(size: size * CGFloat(uiScaleFactor), weight: weight, design: .monospaced)
    }

    public static func cardPaddingInsets(tier: TileDensityTier, disposition: PackingDisposition) -> EdgeInsets {
        let (l, t, r, b) = ObsidianDesignTokens.cardPadding(tier: tier, disposition: disposition)
        return EdgeInsets(top: t, leading: l, bottom: b, trailing: r)
    }

    public static func cardMarginInsets(tier: TileDensityTier, disposition: PackingDisposition) -> EdgeInsets {
        let (l, t, r, b) = ObsidianDesignTokens.cardMargin(tier: tier, disposition: disposition)
        return EdgeInsets(top: t, leading: l, bottom: b, trailing: r)
    }

    public static func color(argbOrRgbHex: String) -> Color {
        let cleaned = argbOrRgbHex.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        if cleaned.count == 8 {
            let alpha = String(cleaned.prefix(2))
            let rgb = String(cleaned.dropFirst(2))
            return color(hex: rgb, alphaHex: alpha)
        }
        return color(hex: cleaned)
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
