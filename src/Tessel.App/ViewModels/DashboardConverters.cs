using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// Shared frozen Obsidian Telemetry brushes mapped from <see cref="MetricSeverity"/> and <see cref="RgbColor"/>.
/// </summary>
public static class ObsidianBrushes
{
    private const int MaxRgbBrushCacheSize = 1024;
    private static readonly object RgbCacheLock = new();
    private static readonly Dictionary<uint, SolidColorBrush> RgbBrushCache = new();

    public static SolidColorBrush Unknown { get; private set; } = CreateFrozen(Color.FromRgb(0x8B, 0x93, 0xA4));
    public static SolidColorBrush Nominal { get; private set; } = CreateFrozen(Color.FromRgb(0x38, 0xBD, 0xF8));
    public static SolidColorBrush Warm { get; private set; } = CreateFrozen(Color.FromRgb(0xF5, 0x9E, 0x0B));
    public static SolidColorBrush Hot { get; private set; } = CreateFrozen(Color.FromRgb(0xF4, 0x3F, 0x5E));

    public static SolidColorBrush UnknownFill { get; private set; } = CreateFrozen(Color.FromArgb(0x20, 0x8B, 0x93, 0xA4));
    public static SolidColorBrush NominalFill { get; private set; } = CreateFrozen(Color.FromArgb(0x28, 0x38, 0xBD, 0xF8));
    public static SolidColorBrush WarmFill { get; private set; } = CreateFrozen(Color.FromArgb(0x28, 0xF5, 0x9E, 0x0B));
    public static SolidColorBrush HotFill { get; private set; } = CreateFrozen(Color.FromArgb(0x28, 0xF4, 0x3F, 0x5E));

    public static SolidColorBrush ActiveSurface { get; private set; } = CreateFrozen(Color.FromRgb(0x1C, 0x20, 0x29));
    public static readonly SolidColorBrush Transparent = Brushes.Transparent;

    /// <summary>
    /// Updates shared severity brushes whenever the active theme or accent preset changes.
    /// </summary>
    public static void ApplyPalette(ResolvedThemePalette palette)
    {
        Color muted = ParseColor(palette.MutedTextHex);
        Color nominal = ParseColor(palette.AccentHex);
        Color warm = ParseColor(palette.SeverityWarmHex);
        Color hot = ParseColor(palette.SeverityHotHex);
        Color secondary = ParseColor(palette.SecondarySurfaceHex);

        Unknown = CreateFrozen(muted);
        Nominal = CreateFrozen(nominal);
        Warm = CreateFrozen(warm);
        Hot = CreateFrozen(hot);

        UnknownFill = CreateFrozen(Color.FromArgb(0x20, muted.R, muted.G, muted.B));
        NominalFill = CreateFrozen(Color.FromArgb(0x28, nominal.R, nominal.G, nominal.B));
        WarmFill = CreateFrozen(Color.FromArgb(0x28, warm.R, warm.G, warm.B));
        HotFill = CreateFrozen(Color.FromArgb(0x28, hot.R, hot.G, hot.B));
        ActiveSurface = CreateFrozen(secondary);
    }

    public static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static SolidColorBrush ForSeverity(MetricSeverity severity) => severity switch
    {
        MetricSeverity.Nominal => Nominal,
        MetricSeverity.Warm => Warm,
        MetricSeverity.Hot => Hot,
        _ => Unknown
    };

    public static SolidColorBrush FillForSeverity(MetricSeverity severity) => severity switch
    {
        MetricSeverity.Nominal => NominalFill,
        MetricSeverity.Warm => WarmFill,
        MetricSeverity.Hot => HotFill,
        _ => UnknownFill
    };

    /// <summary>
    /// Returns a cached, frozen <see cref="SolidColorBrush"/> for a quantized <see cref="RgbColor"/>.
    /// </summary>
    public static SolidColorBrush ForRgb(RgbColor color)
    {
        // Quantize to even channel steps (max 128^3, capped at 1024 entries) to keep steady-state allocations near zero
        byte qr = (byte)(color.R & 0xFE);
        byte qg = (byte)(color.G & 0xFE);
        byte qb = (byte)(color.B & 0xFE);
        uint key = ((uint)qr << 16) | ((uint)qg << 8) | qb;

        lock (RgbCacheLock)
        {
            if (RgbBrushCache.TryGetValue(key, out SolidColorBrush? cached))
            {
                return cached;
            }

            if (RgbBrushCache.Count >= MaxRgbBrushCacheSize)
            {
                RgbBrushCache.Clear();
            }

            SolidColorBrush brush = CreateFrozen(Color.FromRgb(color.R, color.G, color.B));
            RgbBrushCache[key] = brush;
            return brush;
        }
    }

    private static SolidColorBrush CreateFrozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Converts a <see cref="MetricSeverity"/> value into a frozen Obsidian accent brush.
/// </summary>
public sealed class MetricSeverityToBrushConverter : IValueConverter
{
    public static readonly MetricSeverityToBrushConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is MetricSeverity severity
            ? ObsidianBrushes.ForSeverity(severity)
            : ObsidianBrushes.Unknown;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// Converts a <see cref="MetricSeverity"/> value into a subtle translucent fill brush.
/// </summary>
public sealed class MetricSeverityToFillBrushConverter : IValueConverter
{
    public static readonly MetricSeverityToFillBrushConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is MetricSeverity severity
            ? ObsidianBrushes.FillForSeverity(severity)
            : ObsidianBrushes.UnknownFill;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// Converts an <see cref="RgbColor"/> value into a cached, frozen <see cref="SolidColorBrush"/>.
/// </summary>
public sealed class HeatmapRgbToBrushConverter : IValueConverter
{
    public static readonly HeatmapRgbToBrushConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is RgbColor rgb
            ? ObsidianBrushes.ForRgb(rgb)
            : ObsidianBrushes.Unknown;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// Converts boolean values to <see cref="Visibility.Visible"/> / <see cref="Visibility.Collapsed"/>.
/// Set ConverterParameter="Invert" to invert.
/// </summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public static readonly BoolToVisibilityConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// Inverts a boolean value for <c>IsEnabled</c> bindings while async operations are in progress.
/// </summary>
public sealed class InvertBoolConverter : IValueConverter
{
    public static readonly InvertBoolConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not bool b || !b;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not bool b || !b;
}

/// <summary>
/// Converts <see cref="TileDensityTier"/> into <see cref="Visibility"/> according to
/// ConverterParameter (<c>FullOnly</c>, <c>NotMicro</c>, <c>CompactOrMicro</c>, or <c>MicroOnly</c>).
/// </summary>
public sealed class TileDensityToVisibilityConverter : IValueConverter
{
    public static readonly TileDensityToVisibilityConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        TileDensityTier tier = value is TileDensityTier t ? t : TileDensityTier.Full;
        string mode = parameter as string ?? "FullOnly";

        bool visible = mode.ToUpperInvariant() switch
        {
            "FULLONLY" => tier == TileDensityTier.Full,
            "NOTMICRO" => tier != TileDensityTier.Micro,
            "COMPACTORMICRO" => tier is TileDensityTier.Compact or TileDensityTier.Micro,
            "MICROONLY" => tier == TileDensityTier.Micro,
            _ => true
        };

        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// Resolves adaptive card padding from (<see cref="TileDensityTier"/>, <see cref="PackingDisposition"/>).
/// </summary>
public sealed class TileDensityToPaddingConverter : IMultiValueConverter, IValueConverter
{
    public static readonly TileDensityToPaddingConverter Instance = new();

    private static readonly Thickness FullPadding = new(10, 8, 10, 8);
    private static readonly Thickness CompactPadding = new(7, 5, 7, 5);
    private static readonly Thickness MicroPadding = new(4, 3, 4, 3);
    private static readonly Thickness RibbonPadding = new(3, 2, 3, 2);
    private static readonly Thickness MiniStripPadding = new(6, 3, 6, 3);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value switch
        {
            PackingDisposition.MiniStrip => MiniStripPadding,
            PackingDisposition.HorizontalRibbon => RibbonPadding,
            TileDensityTier tier => Resolve(tier, PackingDisposition.LeftAnchored),
            _ => FullPadding
        };
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        TileDensityTier tier = values.Length > 0 && values[0] is TileDensityTier t ? t : TileDensityTier.Full;
        PackingDisposition disposition = values.Length > 1 && values[1] is PackingDisposition d ? d : PackingDisposition.LeftAnchored;
        return Resolve(tier, disposition);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    private static Thickness Resolve(TileDensityTier tier, PackingDisposition disposition)
    {
        if (disposition == PackingDisposition.MiniStrip)
        {
            return MiniStripPadding;
        }

        if (disposition == PackingDisposition.HorizontalRibbon)
        {
            return RibbonPadding;
        }

        return tier switch
        {
            TileDensityTier.Compact => CompactPadding,
            TileDensityTier.Micro => MicroPadding,
            _ => FullPadding
        };
    }
}

/// <summary>
/// Resolves adaptive outer tile margin from (<see cref="TileDensityTier"/>, <see cref="PackingDisposition"/>).
/// </summary>
public sealed class TileDensityToMarginConverter : IMultiValueConverter, IValueConverter
{
    public static readonly TileDensityToMarginConverter Instance = new();

    private static readonly Thickness FullMargin = new(4);
    private static readonly Thickness CompactMargin = new(3);
    private static readonly Thickness MicroMargin = new(2);
    private static readonly Thickness RibbonMargin = new(1.5);
    private static readonly Thickness MiniStripMargin = new(2, 1.5, 2, 1.5);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value switch
        {
            PackingDisposition.MiniStrip => MiniStripMargin,
            PackingDisposition.HorizontalRibbon => RibbonMargin,
            TileDensityTier tier => Resolve(tier, PackingDisposition.LeftAnchored),
            _ => FullMargin
        };
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        TileDensityTier tier = values.Length > 0 && values[0] is TileDensityTier t ? t : TileDensityTier.Full;
        PackingDisposition disposition = values.Length > 1 && values[1] is PackingDisposition d ? d : PackingDisposition.LeftAnchored;
        return Resolve(tier, disposition);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    private static Thickness Resolve(TileDensityTier tier, PackingDisposition disposition)
    {
        if (disposition == PackingDisposition.MiniStrip)
        {
            return MiniStripMargin;
        }

        if (disposition == PackingDisposition.HorizontalRibbon)
        {
            return RibbonMargin;
        }

        return tier switch
        {
            TileDensityTier.Compact => CompactMargin,
            TileDensityTier.Micro => MicroMargin,
            _ => FullMargin
        };
    }
}

/// <summary>
/// Multi-value converter computing a horizontal progress bar width from (percent, containerWidth).
/// </summary>
public sealed class PercentToBarWidthConverter : IMultiValueConverter
{
    public static readonly PercentToBarWidthConverter Instance = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 ||
            values[0] is not double percent ||
            values[1] is not double containerWidth ||
            !double.IsFinite(percent) ||
            !double.IsFinite(containerWidth) ||
            containerWidth <= 0)
        {
            return 0.0;
        }

        double ratio = Math.Clamp(percent / 100.0, 0.0, 1.0);
        return ratio * containerWidth;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

/// <summary>
/// Multi-value converter computing a horizontal thermal intensity bar width from (normalizedRatio, containerWidth).
/// </summary>
public sealed class ThermalBarWidthConverter : IMultiValueConverter
{
    public static readonly ThermalBarWidthConverter Instance = new();

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 ||
            values[0] is not double ratio ||
            values[1] is not double containerWidth ||
            !double.IsFinite(ratio) ||
            !double.IsFinite(containerWidth) ||
            containerWidth <= 0)
        {
            return 0.0;
        }

        return Math.Clamp(ratio, 0.0, 1.0) * containerWidth;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
