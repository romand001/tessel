using System.Windows;
using System.Windows.Media;
using Tessel.App.ViewModels;
using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Applies resolved <see cref="ResolvedThemePalette"/> colors and frozen brushes dynamically
/// to WPF ResourceDictionaries by swapping a single detached merged dictionary in <c>App.Resources</c>
/// (eliminating 40+ live key-by-key <c>DynamicResource</c> broadcast passes).
/// </summary>
public static class ThemeManager
{
    private const string PaletteDictionaryMarkerKey = "__TesselPaletteDictionaryMarker";

    public static ResolvedThemePalette CurrentPalette { get; private set; } =
        ThemeCatalog.Resolve(ThemePresetId.ObsidianDark, AccentPresetId.Cyan);

    public static event EventHandler<ResolvedThemePalette>? PaletteChanged;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="themeId"/> and <paramref name="accentId"/>
    /// match the compiled default palette already loaded by <c>ObsidianTheme.xaml</c>.
    /// </summary>
    public static bool IsCompiledDefault(ThemePresetId themeId, AccentPresetId accentId) =>
        themeId == ThemePresetId.ObsidianDark && accentId == AccentPresetId.Cyan;

    /// <summary>
    /// Applies the specified theme and accent preset via a single detached <see cref="ResourceDictionary"/> swap.
    /// When <see cref="Application.Current"/> is active, swaps strictly inside <c>Application.Current.Resources</c>
    /// (avoiding duplicate writes into <c>Window.Resources</c>). Falls back to <paramref name="fallbackTarget"/>
    /// only in headless STA tests without an <see cref="Application"/> instance.
    /// </summary>
    public static ResolvedThemePalette Apply(
        ThemePresetId themeId,
        AccentPresetId accentId,
        ResourceDictionary? fallbackTarget = null)
    {
        ResolvedThemePalette palette = ThemeCatalog.Resolve(themeId, accentId);
        CurrentPalette = palette;
        ObsidianBrushes.ApplyPalette(palette);

        Application? app = Application.Current;
        if (app is not null)
        {
            if (app.Dispatcher.CheckAccess())
            {
                SwapPaletteDictionary(app.Resources, palette);
            }
            else if (!app.Dispatcher.HasShutdownStarted && !app.Dispatcher.HasShutdownFinished)
            {
                // Never mutate Application.Current.Resources.MergedDictionaries off the WPF UI thread
                _ = app.Dispatcher.BeginInvoke(() => SwapPaletteDictionary(app.Resources, palette));
            }
        }
        else if (fallbackTarget is not null)
        {
            SwapPaletteDictionary(fallbackTarget, palette);
        }

        PaletteChanged?.Invoke(null, palette);
        return palette;
    }

    /// <summary>
    /// Swaps a single detached palette dictionary inside <paramref name="hostDict"/>'s
    /// <see cref="ResourceDictionary.MergedDictionaries"/> so WPF performs one batch resource invalidation.
    /// </summary>
    public static void SwapPaletteDictionary(ResourceDictionary hostDict, ResolvedThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(hostDict);
        ArgumentNullException.ThrowIfNull(palette);

        ResourceDictionary detached = BuildDetachedDictionary(palette);

        // Replace existing palette overlay atomically in MergedDictionaries
        int existingIndex = -1;
        for (int i = 0; i < hostDict.MergedDictionaries.Count; i++)
        {
            if (hostDict.MergedDictionaries[i].Contains(PaletteDictionaryMarkerKey))
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            hostDict.MergedDictionaries[existingIndex] = detached;
        }
        else
        {
            hostDict.MergedDictionaries.Add(detached);
        }
    }

    /// <summary>
    /// Populates every theme color and frozen SolidColorBrush key into a detached <see cref="ResourceDictionary"/>.
    /// </summary>
    public static ResourceDictionary BuildDetachedDictionary(ResolvedThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        var dict = new ResourceDictionary();
        ApplyToDictionary(dict, palette);
        dict[PaletteDictionaryMarkerKey] = true;
        return dict;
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
