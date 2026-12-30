namespace Tessel.Core;

/// <summary>
/// Complete resolved color palette for a built-in theme preset paired with a chosen accent color.
/// </summary>
public sealed record ResolvedThemePalette(
    ThemePresetId ThemeId,
    string ThemeDisplayName,
    AccentPresetId AccentId,
    string AccentDisplayName,
    bool IsLight,
    string CanvasHex,
    string CardSurfaceHex,
    string SecondarySurfaceHex,
    string ElevatedSurfaceHex,
    string HairlineBorderHex,
    string ActiveBorderHex,
    string PrimaryTextHex,
    string SecondaryTextHex,
    string MutedTextHex,
    string ModalScrimHex,
    string LogoInnerAccentHex,
    string AccentHex,
    string AccentFillHex,
    string SeverityWarmHex,
    string SeverityWarmFillHex,
    string SeverityHotHex,
    string SeverityHotFillHex,
    string SecondaryAccentHex,
    string SecondaryAccentFillHex,
    string EmeraldAccentHex,
    string EmeraldAccentFillHex);

/// <summary>
/// Canonical registry of built-in theme presets, accent presets, and UI scale factors
/// synchronized identically with shared/design-tokens.json.
/// </summary>
public static class ThemeCatalog
{
    public sealed record ThemeBaseTokens(
        ThemePresetId Id,
        string TokenKey,
        string DisplayName,
        bool IsLight,
        string CanvasHex,
        string CardSurfaceHex,
        string SecondarySurfaceHex,
        string ElevatedSurfaceHex,
        string HairlineBorderHex,
        string ActiveBorderHex,
        string PrimaryTextHex,
        string SecondaryTextHex,
        string MutedTextHex,
        string ModalScrimHex,
        string LogoInnerAccentHex);

    public sealed record AccentTokens(
        AccentPresetId Id,
        string TokenKey,
        string DisplayName,
        string DarkHex,
        string DarkFillHex,
        string LightHex,
        string LightFillHex);

    public static IReadOnlyList<ThemeBaseTokens> Themes { get; } =
    [
        new(
            ThemePresetId.ObsidianDark,
            "obsidianDark",
            "Obsidian Dark",
            false,
            "#0E1014",
            "#161920",
            "#1C2029",
            "#212632",
            "#262B36",
            "#353D4D",
            "#F0F3F8",
            "#C2C9D6",
            "#8B93A4",
            "#B807090C",
            "#1E3A4C"),
        new(
            ThemePresetId.MidnightSlate,
            "midnightSlate",
            "Midnight Slate",
            false,
            "#0B1120",
            "#111827",
            "#1E293B",
            "#273549",
            "#293548",
            "#3E4F6B",
            "#F8FAFC",
            "#CBD5E1",
            "#94A3B8",
            "#C0060A14",
            "#1E3A5F"),
        new(
            ThemePresetId.DaylightLight,
            "daylightLight",
            "Daylight Light",
            true,
            "#F3F5F8",
            "#FFFFFF",
            "#E9EEF5",
            "#DCE4F0",
            "#D0D7E2",
            "#94A3B8",
            "#0F172A",
            "#334155",
            "#64748B",
            "#880F172A",
            "#CBD5E1"),
        new(
            ThemePresetId.HighContrast,
            "highContrast",
            "High Contrast",
            false,
            "#000000",
            "#0A0A0A",
            "#161616",
            "#222222",
            "#52525B",
            "#FAFAFA",
            "#FFFFFF",
            "#E4E4E7",
            "#A1A1AA",
            "#D8000000",
            "#27272A")
    ];

    public static IReadOnlyList<AccentTokens> Accents { get; } =
    [
        new(AccentPresetId.Cyan, "cyan", "Cyan", "#38BDF8", "#2438BDF8", "#0284C7", "#240284C7"),
        new(AccentPresetId.Indigo, "indigo", "Indigo", "#818CF8", "#24818CF8", "#4F46E5", "#244F46E5"),
        new(AccentPresetId.Emerald, "emerald", "Emerald", "#34D399", "#2434D399", "#059669", "#24059669"),
        new(AccentPresetId.Amber, "amber", "Amber", "#F59E0B", "#24F59E0B", "#D97706", "#24D97706"),
        new(AccentPresetId.Rose, "rose", "Rose", "#F43F5E", "#24F43F5E", "#E11D48", "#24E11D48")
    ];

    /// <summary>
    /// Resolves the concrete color palette for the requested theme and accent preset.
    /// </summary>
    public static ResolvedThemePalette Resolve(ThemePresetId themeId, AccentPresetId accentId)
    {
        ThemeBaseTokens theme = Themes.FirstOrDefault(t => t.Id == themeId) ?? Themes[0];
        AccentTokens accent = Accents.FirstOrDefault(a => a.Id == accentId) ?? Accents[0];

        string accentHex = theme.IsLight ? accent.LightHex : accent.DarkHex;
        string accentFillHex = theme.IsLight ? accent.LightFillHex : accent.DarkFillHex;

        return new ResolvedThemePalette(
            ThemeId: theme.Id,
            ThemeDisplayName: theme.DisplayName,
            AccentId: accent.Id,
            AccentDisplayName: accent.DisplayName,
            IsLight: theme.IsLight,
            CanvasHex: theme.CanvasHex,
            CardSurfaceHex: theme.CardSurfaceHex,
            SecondarySurfaceHex: theme.SecondarySurfaceHex,
            ElevatedSurfaceHex: theme.ElevatedSurfaceHex,
            HairlineBorderHex: theme.HairlineBorderHex,
            ActiveBorderHex: theme.ActiveBorderHex,
            PrimaryTextHex: theme.PrimaryTextHex,
            SecondaryTextHex: theme.SecondaryTextHex,
            MutedTextHex: theme.MutedTextHex,
            ModalScrimHex: theme.ModalScrimHex,
            LogoInnerAccentHex: theme.LogoInnerAccentHex,
            AccentHex: accentHex,
            AccentFillHex: accentFillHex,
            SeverityWarmHex: theme.IsLight ? "#D97706" : "#F59E0B",
            SeverityWarmFillHex: theme.IsLight ? "#24D97706" : "#24F59E0B",
            SeverityHotHex: theme.IsLight ? "#E11D48" : "#F43F5E",
            SeverityHotFillHex: theme.IsLight ? "#24E11D48" : "#24F43F5E",
            SecondaryAccentHex: theme.IsLight ? "#4F46E5" : "#818CF8",
            SecondaryAccentFillHex: theme.IsLight ? "#244F46E5" : "#24818CF8",
            EmeraldAccentHex: theme.IsLight ? "#059669" : "#34D399",
            EmeraldAccentFillHex: theme.IsLight ? "#24059669" : "#2434D399");
    }

    /// <summary>
    /// Returns the numeric scale multiplier for the selected UI scale preset.
    /// </summary>
    public static double GetScaleFactor(UiScalePreset preset) => preset switch
    {
        UiScalePreset.Compact => 0.90,
        UiScalePreset.Comfortable => 1.10,
        _ => 1.00
    };
}

/// <summary>
/// Canonical interactive control geometry tokens synchronized with <c>shared/design-tokens.json</c> (<c>controls</c>).
/// </summary>
public static class ObsidianControlTokens
{
    public const double ToggleSwitchTrackWidth = 34.0;
    public const double ToggleSwitchTrackHeight = 18.0;
    public const double ToggleSwitchTrackCornerRadius = 9.0;
    public const double ToggleSwitchThumbDiameter = 12.0;
    public const double ToggleSwitchThumbInset = 2.0;

    public const double ToggleChipCornerRadius = 5.0;
    public const double ToggleChipIndicatorDiameter = 6.0;

    public const double SettingsGroupCornerRadius = 6.0;
    public const double SettingsRowCornerRadius = 5.0;
}
