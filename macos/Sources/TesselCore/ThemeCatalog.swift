import Foundation

/// Complete resolved color palette for a built-in theme preset paired with a chosen accent color.
public struct ResolvedThemePalette: Equatable, Sendable {
    public let themeId: ThemePresetId
    public let themeDisplayName: String
    public let accentId: AccentPresetId
    public let accentDisplayName: String
    public let isLight: Bool
    public let canvasHex: String
    public let cardSurfaceHex: String
    public let secondarySurfaceHex: String
    public let elevatedSurfaceHex: String
    public let hairlineBorderHex: String
    public let activeBorderHex: String
    public let primaryTextHex: String
    public let secondaryTextHex: String
    public let mutedTextHex: String
    public let modalScrimHex: String
    public let logoInnerAccentHex: String
    public let accentHex: String
    public let accentFillHex: String
    public let severityWarmHex: String
    public let severityWarmFillHex: String
    public let severityHotHex: String
    public let severityHotFillHex: String
    public let secondaryAccentHex: String
    public let secondaryAccentFillHex: String
    public let emeraldAccentHex: String
    public let emeraldAccentFillHex: String
}

/// Canonical registry of built-in theme presets, accent presets, and UI scale factors
/// synchronized identically with `shared/design-tokens.json`.
public enum ThemeCatalog {
    public struct ThemeBaseTokens: Equatable, Sendable, Identifiable {
        public let id: ThemePresetId
        public let tokenKey: String
        public let displayName: String
        public let isLight: Bool
        public let canvasHex: String
        public let cardSurfaceHex: String
        public let secondarySurfaceHex: String
        public let elevatedSurfaceHex: String
        public let hairlineBorderHex: String
        public let activeBorderHex: String
        public let primaryTextHex: String
        public let secondaryTextHex: String
        public let mutedTextHex: String
        public let modalScrimHex: String
        public let logoInnerAccentHex: String
    }

    public struct AccentTokens: Equatable, Sendable, Identifiable {
        public let id: AccentPresetId
        public let tokenKey: String
        public let displayName: String
        public let darkHex: String
        public let darkFillHex: String
        public let lightHex: String
        public let lightFillHex: String
    }

    public static let themes: [ThemeBaseTokens] = [
        ThemeBaseTokens(
            id: .obsidianDark, tokenKey: "obsidianDark", displayName: "Obsidian Dark", isLight: false,
            canvasHex: "#0E1014", cardSurfaceHex: "#161920", secondarySurfaceHex: "#1C2029",
            elevatedSurfaceHex: "#212632", hairlineBorderHex: "#262B36", activeBorderHex: "#353D4D",
            primaryTextHex: "#F0F3F8", secondaryTextHex: "#C2C9D6", mutedTextHex: "#8B93A4",
            modalScrimHex: "#B807090C", logoInnerAccentHex: "#1E3A4C"
        ),
        ThemeBaseTokens(
            id: .midnightSlate, tokenKey: "midnightSlate", displayName: "Midnight Slate", isLight: false,
            canvasHex: "#0B1120", cardSurfaceHex: "#111827", secondarySurfaceHex: "#1E293B",
            elevatedSurfaceHex: "#273549", hairlineBorderHex: "#293548", activeBorderHex: "#3E4F6B",
            primaryTextHex: "#F8FAFC", secondaryTextHex: "#CBD5E1", mutedTextHex: "#94A3B8",
            modalScrimHex: "#C0060A14", logoInnerAccentHex: "#1E3A5F"
        ),
        ThemeBaseTokens(
            id: .daylightLight, tokenKey: "daylightLight", displayName: "Daylight Light", isLight: true,
            canvasHex: "#F3F5F8", cardSurfaceHex: "#FFFFFF", secondarySurfaceHex: "#E9EEF5",
            elevatedSurfaceHex: "#DCE4F0", hairlineBorderHex: "#D0D7E2", activeBorderHex: "#94A3B8",
            primaryTextHex: "#0F172A", secondaryTextHex: "#334155", mutedTextHex: "#64748B",
            modalScrimHex: "#880F172A", logoInnerAccentHex: "#CBD5E1"
        ),
        ThemeBaseTokens(
            id: .highContrast, tokenKey: "highContrast", displayName: "High Contrast", isLight: false,
            canvasHex: "#000000", cardSurfaceHex: "#0A0A0A", secondarySurfaceHex: "#161616",
            elevatedSurfaceHex: "#222222", hairlineBorderHex: "#52525B", activeBorderHex: "#FAFAFA",
            primaryTextHex: "#FFFFFF", secondaryTextHex: "#E4E4E7", mutedTextHex: "#A1A1AA",
            modalScrimHex: "#D8000000", logoInnerAccentHex: "#27272A"
        )
    ]

    public static let accents: [AccentTokens] = [
        AccentTokens(id: .cyan, tokenKey: "cyan", displayName: "Cyan", darkHex: "#38BDF8", darkFillHex: "#2438BDF8", lightHex: "#0284C7", lightFillHex: "#240284C7"),
        AccentTokens(id: .indigo, tokenKey: "indigo", displayName: "Indigo", darkHex: "#818CF8", darkFillHex: "#24818CF8", lightHex: "#4F46E5", lightFillHex: "#244F46E5"),
        AccentTokens(id: .emerald, tokenKey: "emerald", displayName: "Emerald", darkHex: "#34D399", darkFillHex: "#2434D399", lightHex: "#059669", lightFillHex: "#24059669"),
        AccentTokens(id: .amber, tokenKey: "amber", displayName: "Amber", darkHex: "#F59E0B", darkFillHex: "#24F59E0B", lightHex: "#D97706", lightFillHex: "#24D97706"),
        AccentTokens(id: .rose, tokenKey: "rose", displayName: "Rose", darkHex: "#F43F5E", darkFillHex: "#24F43F5E", lightHex: "#E11D48", lightFillHex: "#24E11D48")
    ]

    public static func resolve(themeId: ThemePresetId, accentId: AccentPresetId) -> ResolvedThemePalette {
        let theme = themes.first { $0.id == themeId } ?? themes[0]
        let accent = accents.first { $0.id == accentId } ?? accents[0]
        return ResolvedThemePalette(
            themeId: theme.id,
            themeDisplayName: theme.displayName,
            accentId: accent.id,
            accentDisplayName: accent.displayName,
            isLight: theme.isLight,
            canvasHex: theme.canvasHex,
            cardSurfaceHex: theme.cardSurfaceHex,
            secondarySurfaceHex: theme.secondarySurfaceHex,
            elevatedSurfaceHex: theme.elevatedSurfaceHex,
            hairlineBorderHex: theme.hairlineBorderHex,
            activeBorderHex: theme.activeBorderHex,
            primaryTextHex: theme.primaryTextHex,
            secondaryTextHex: theme.secondaryTextHex,
            mutedTextHex: theme.mutedTextHex,
            modalScrimHex: theme.modalScrimHex,
            logoInnerAccentHex: theme.logoInnerAccentHex,
            accentHex: theme.isLight ? accent.lightHex : accent.darkHex,
            accentFillHex: theme.isLight ? accent.lightFillHex : accent.darkFillHex,
            severityWarmHex: theme.isLight ? "#D97706" : "#F59E0B",
            severityWarmFillHex: theme.isLight ? "#24D97706" : "#24F59E0B",
            severityHotHex: theme.isLight ? "#E11D48" : "#F43F5E",
            severityHotFillHex: theme.isLight ? "#24E11D48" : "#24F43F5E",
            secondaryAccentHex: theme.isLight ? "#4F46E5" : "#818CF8",
            secondaryAccentFillHex: theme.isLight ? "#244F46E5" : "#24818CF8",
            emeraldAccentHex: theme.isLight ? "#059669" : "#34D399",
            emeraldAccentFillHex: theme.isLight ? "#24059669" : "#2434D399"
        )
    }

    public static func scaleFactor(for preset: UiScalePreset) -> Double {
        switch preset {
        case .compact: return 0.90
        case .standard: return 1.00
        case .comfortable: return 1.10
        }
    }
}
