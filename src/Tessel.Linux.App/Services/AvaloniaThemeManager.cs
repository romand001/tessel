using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Tessel.Core;
using Tessel.Linux.App.Converters;

namespace Tessel.Linux.App.Services;

/// <summary>
/// Applies resolved <see cref="ResolvedThemePalette"/> colors and immutable brushes dynamically
/// to Avalonia <see cref="IResourceDictionary"/> instances so theme and accent presets update live without restarting.
/// </summary>
public static class AvaloniaThemeManager
{
    public static ResolvedThemePalette CurrentPalette { get; private set; } =
        ThemeCatalog.Resolve(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);

    public static event EventHandler<ResolvedThemePalette>? PaletteChanged;

    /// <summary>
    /// Applies the specified theme and accent preset to Avalonia application resources and optional target resources.
    /// </summary>
    public static ResolvedThemePalette Apply(
        ThemePresetId themeId,
        AccentPresetId accentId,
        IResourceDictionary? additionalTarget = null)
    {
        ResolvedThemePalette palette = ThemeCatalog.Resolve(themeId, accentId);
        CurrentPalette = palette;
        AvaloniaObsidianBrushes.ApplyPalette(palette);

        if (Application.Current is Application app)
        {
            app.RequestedThemeVariant = palette.IsLight ? ThemeVariant.Light : ThemeVariant.Dark;
            ApplyToDictionary(app.Resources, palette);
        }

        if (additionalTarget is not null)
        {
            ApplyToDictionary(additionalTarget, palette);
        }

        PaletteChanged?.Invoke(null, palette);
        return palette;
    }

    /// <summary>
    /// Writes every theme color and immutable brush key into <paramref name="dict"/>.
    /// </summary>
    public static void ApplyToDictionary(IResourceDictionary dict, ResolvedThemePalette palette)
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

        dict["NominalFillBrush"] = CreateBrush(palette.AccentFillHex);
        dict["WarmFillBrush"] = CreateBrush(palette.SeverityWarmFillHex);
        dict["HotFillBrush"] = CreateBrush(palette.SeverityHotFillHex);
        dict["SecondaryAccentFillBrush"] = CreateBrush(palette.SecondaryAccentFillHex);
        dict["EmeraldFillBrush"] = CreateBrush(palette.EmeraldAccentFillHex);
    }

    private static void SetColorAndBrush(IResourceDictionary dict, string colorKey, string brushKey, string hex)
    {
        Color color = Color.Parse(hex);
        dict[colorKey] = color;
        dict[brushKey] = new ImmutableSolidColorBrush(color);
    }

    private static IBrush CreateBrush(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
}
