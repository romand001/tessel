using System.Windows;
using System.Windows.Media;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Applies resolved <see cref="ResolvedThemePalette"/> colors and frozen brushes dynamically
/// to WPF ResourceDictionaries so theme and accent presets update live without restarting.
/// </summary>
public static class ThemeManager
{
    public static ResolvedThemePalette CurrentPalette { get; private set; } =
        ThemeCatalog.Resolve(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);

    public static event EventHandler<ResolvedThemePalette>? PaletteChanged;

    /// <summary>
    /// Applies the specified theme and accent preset to application resources and optional window resources.
    /// </summary>
    public static ResolvedThemePalette Apply(
        ThemePresetId themeId,
        AccentPresetId accentId,
        ResourceDictionary? additionalTarget = null)
    {
        ResolvedThemePalette palette = ThemeCatalog.Resolve(themeId, accentId);
        CurrentPalette = palette;
        ObsidianBrushes.ApplyPalette(palette);

        if (Application.Current?.Resources is ResourceDictionary appRes)
        {
            ApplyToDictionary(appRes, palette);
        }

        if (additionalTarget is not null)
        {
            ApplyToDictionary(additionalTarget, palette);
        }

        PaletteChanged?.Invoke(null, palette);
        return palette;
    }

    /// <summary>
    /// Writes every theme color and frozen SolidColorBrush key into <paramref name="dict"/>.
    /// </summary>
    public static void ApplyToDictionary(ResourceDictionary dict, ResolvedThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(dict);
        ArgumentNullException.ThrowIfNull(palette);

        SetColorAndBrush(dict, "CanvasColor", "CanvasBrush", palette.CanvasHex);
        SetColorAndBrush(dict, "CardSurfaceColor", "CardSurfaceBrush", palette.CardSurfaceHex);
        SetColorAndBrush(dict, "SecondarySurfaceColor", "SecondarySurfaceBrush", palette.SecondarySurfaceHex);
        SetColorAndBrush(dict, "ElevatedSurfaceColor", "ElevatedSurfaceBrush", palette.ElevatedSurfaceHex);
        SetColorAndBrush(dict, "HairlineBorderColor", "HairlineBorderBrush", palette.HairlineBorderHex);
        SetColorAndBrush(dict, "ActiveBorderColor", "ActiveBorderBrush", palette.ActiveBorderHex);
        SetColorAndBrush(dict, "PrimaryTextColor", "PrimaryTextBrush", palette.PrimaryTextHex);
        SetColorAndBrush(dict, "SecondaryTextColor", "SecondaryTextBrush", palette.SecondaryTextHex);
        SetColorAndBrush(dict, "MutedTextColor", "MutedTextBrush", palette.MutedTextHex);
        SetColorAndBrush(dict, "ModalScrimColor", "ModalScrimBrush", palette.ModalScrimHex);
        SetColorAndBrush(dict, "LogoInnerAccentColor", "LogoInnerAccentBrush", palette.LogoInnerAccentHex);

        SetColorAndBrush(dict, "SeverityUnknownColor", "SeverityUnknownBrush", palette.MutedTextHex);
        SetColorAndBrush(dict, "SeverityNominalColor", "SeverityNominalBrush", palette.AccentHex);
        SetColorAndBrush(dict, "SeverityWarmColor", "SeverityWarmBrush", palette.SeverityWarmHex);
        SetColorAndBrush(dict, "SeverityHotColor", "SeverityHotBrush", palette.SeverityHotHex);
        SetColorAndBrush(dict, "SecondaryAccentColor", "SecondaryAccentBrush", palette.SecondaryAccentHex);
        SetColorAndBrush(dict, "EmeraldAccentColor", "EmeraldAccentBrush", palette.EmeraldAccentHex);

        dict["NominalFillBrush"] = CreateFrozenBrush(palette.AccentFillHex);
        dict["WarmFillBrush"] = CreateFrozenBrush(palette.SeverityWarmFillHex);
        dict["HotFillBrush"] = CreateFrozenBrush(palette.SeverityHotFillHex);
        dict["SecondaryAccentFillBrush"] = CreateFrozenBrush(palette.SecondaryAccentFillHex);
        dict["EmeraldFillBrush"] = CreateFrozenBrush(palette.EmeraldAccentFillHex);
    }

    private static void SetColorAndBrush(ResourceDictionary dict, string colorKey, string brushKey, string hex)
    {
        Color color = ObsidianBrushes.ParseColor(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        dict[colorKey] = color;
        dict[brushKey] = brush;
    }

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush(ObsidianBrushes.ParseColor(hex));
        brush.Freeze();
        return brush;
    }
}
