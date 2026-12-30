using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Tessel.Core;

namespace Tessel.Linux.App.Converters;

/// <summary>
/// Shared immutable Obsidian Telemetry brushes mapped from <see cref="MetricSeverity"/> and <see cref="RgbColor"/>.
/// </summary>
public static class AvaloniaObsidianBrushes
{
    private const int MaxRgbBrushCacheSize = 1024;
    private static readonly object RgbCacheLock = new();
    private static readonly Dictionary<uint, IBrush> RgbBrushCache = new();

    public static IBrush Unknown { get; private set; } = new ImmutableSolidColorBrush(Color.FromRgb(0x8B, 0x93, 0xA4));
    public static IBrush Nominal { get; private set; } = new ImmutableSolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
    public static IBrush Warm { get; private set; } = new ImmutableSolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
    public static IBrush Hot { get; private set; } = new ImmutableSolidColorBrush(Color.FromRgb(0xF4, 0x3F, 0x5E));

    public static IBrush UnknownFill { get; private set; } = new ImmutableSolidColorBrush(Color.FromArgb(0x20, 0x8B, 0x93, 0xA4));
    public static IBrush NominalFill { get; private set; } = new ImmutableSolidColorBrush(Color.FromArgb(0x28, 0x38, 0xBD, 0xF8));
    public static IBrush WarmFill { get; private set; } = new ImmutableSolidColorBrush(Color.FromArgb(0x28, 0xF5, 0x9E, 0x0B));
    public static IBrush HotFill { get; private set; } = new ImmutableSolidColorBrush(Color.FromArgb(0x28, 0xF4, 0x3F, 0x5E));

    public static IBrush ActiveSurface { get; private set; } = new ImmutableSolidColorBrush(Color.FromRgb(0x1C, 0x20, 0x29));
    public static readonly IBrush Transparent = Brushes.Transparent;

    /// <summary>
    /// Updates shared severity brushes whenever the active theme or accent preset changes.
    /// </summary>
    public static void ApplyPalette(ResolvedThemePalette palette)
    {
        Color muted = Color.Parse(palette.MutedTextHex);
        Color nominal = Color.Parse(palette.AccentHex);
        Color warm = Color.Parse(palette.SeverityWarmHex);
        Color hot = Color.Parse(palette.SeverityHotHex);
        Color secondary = Color.Parse(palette.SecondarySurfaceHex);

        Unknown = new ImmutableSolidColorBrush(muted);
        Nominal = new ImmutableSolidColorBrush(nominal);
        Warm = new ImmutableSolidColorBrush(warm);
        Hot = new ImmutableSolidColorBrush(hot);

        UnknownFill = new ImmutableSolidColorBrush(Color.FromArgb(0x20, muted.R, muted.G, muted.B));
        NominalFill = new ImmutableSolidColorBrush(Color.FromArgb(0x28, nominal.R, nominal.G, nominal.B));
        WarmFill = new ImmutableSolidColorBrush(Color.FromArgb(0x28, warm.R, warm.G, warm.B));
        HotFill = new ImmutableSolidColorBrush(Color.FromArgb(0x28, hot.R, hot.G, hot.B));
        ActiveSurface = new ImmutableSolidColorBrush(secondary);
    }

    public static IBrush ForSeverity(MetricSeverity severity) => severity switch
    {
        MetricSeverity.Nominal => Nominal,
        MetricSeverity.Warm => Warm,
        MetricSeverity.Hot => Hot,
        _ => Unknown
    };

    public static IBrush FillForSeverity(MetricSeverity severity) => severity switch
    {
        MetricSeverity.Nominal => NominalFill,
        MetricSeverity.Warm => WarmFill,
        MetricSeverity.Hot => HotFill,
        _ => UnknownFill
    };

    /// <summary>
    /// Returns a cached, immutable brush for a quantized <see cref="RgbColor"/>.
    /// </summary>
    public static IBrush ForRgb(RgbColor color)
    {
        byte qr = (byte)(color.R & 0xFE);
        byte qg = (byte)(color.G & 0xFE);
        byte qb = (byte)(color.B & 0xFE);
        uint key = ((uint)qr << 16) | ((uint)qg << 8) | qb;

        lock (RgbCacheLock)
        {
            if (RgbBrushCache.TryGetValue(key, out IBrush? cached))
            {
                return cached;
            }

            if (RgbBrushCache.Count >= MaxRgbBrushCacheSize)
            {
                RgbBrushCache.Clear();
            }

            IBrush brush = new ImmutableSolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            RgbBrushCache[key] = brush;
            return brush;
        }
    }
}

public sealed class MetricSeverityToBrushConverter : IValueConverter
{
    public static readonly MetricSeverityToBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is MetricSeverity severity ? AvaloniaObsidianBrushes.ForSeverity(severity) : AvaloniaObsidianBrushes.Unknown;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MetricSeverityToFillBrushConverter : IValueConverter
{
    public static readonly MetricSeverityToFillBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is MetricSeverity severity ? AvaloniaObsidianBrushes.FillForSeverity(severity) : AvaloniaObsidianBrushes.UnknownFill;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class HeatmapRgbToBrushConverter : IValueConverter
{
    public static readonly HeatmapRgbToBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is RgbColor rgb ? AvaloniaObsidianBrushes.ForRgb(rgb) : AvaloniaObsidianBrushes.Unknown;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class InvertBoolConverter : IValueConverter
{
    public static readonly InvertBoolConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not bool b || !b;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not bool b || !b;
}

public sealed class TileDensityToBoolConverter : IValueConverter
{
    public static readonly TileDensityToBoolConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        TileDensityTier tier = value is TileDensityTier t ? t : TileDensityTier.Full;
        string mode = parameter as string ?? "FullOnly";

        return mode.ToUpperInvariant() switch
        {
            "FULLONLY" => tier == TileDensityTier.Full,
            "NOTMICRO" => tier != TileDensityTier.Micro,
            "COMPACTORMICRO" => tier is TileDensityTier.Compact or TileDensityTier.Micro,
            "MICROONLY" => tier == TileDensityTier.Micro,
            _ => true
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class TileDensityToPaddingConverter : IMultiValueConverter, IValueConverter
{
    public static readonly TileDensityToPaddingConverter Instance = new();

    private static readonly Thickness FullPadding = new(10, 8, 10, 8);
    private static readonly Thickness CompactPadding = new(7, 5, 7, 5);
    private static readonly Thickness MicroPadding = new(4, 3, 4, 3);
    private static readonly Thickness RibbonPadding = new(3, 2, 3, 2);
    private static readonly Thickness MiniStripPadding = new(6, 3, 6, 3);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        PackingDisposition.MiniStrip => MiniStripPadding,
        PackingDisposition.HorizontalRibbon => RibbonPadding,
        TileDensityTier tier => Resolve(tier, PackingDisposition.LeftAnchored),
        _ => FullPadding
    };

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        TileDensityTier tier = values.Count > 0 && values[0] is TileDensityTier t ? t : TileDensityTier.Full;
        PackingDisposition disp = values.Count > 1 && values[1] is PackingDisposition d ? d : PackingDisposition.LeftAnchored;
        return Resolve(tier, disp);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Thickness Resolve(TileDensityTier tier, PackingDisposition disp)
    {
        if (disp == PackingDisposition.MiniStrip) return MiniStripPadding;
        if (disp == PackingDisposition.HorizontalRibbon) return RibbonPadding;
        return tier switch
        {
            TileDensityTier.Compact => CompactPadding,
            TileDensityTier.Micro => MicroPadding,
            _ => FullPadding
        };
    }
}

public sealed class TileDensityToMarginConverter : IMultiValueConverter, IValueConverter
{
    public static readonly TileDensityToMarginConverter Instance = new();

    private static readonly Thickness FullMargin = new(4);
    private static readonly Thickness CompactMargin = new(3);
    private static readonly Thickness MicroMargin = new(2);
    private static readonly Thickness RibbonMargin = new(1.5);
    private static readonly Thickness MiniStripMargin = new(2, 1.5, 2, 1.5);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        PackingDisposition.MiniStrip => MiniStripMargin,
        PackingDisposition.HorizontalRibbon => RibbonMargin,
        TileDensityTier tier => Resolve(tier, PackingDisposition.LeftAnchored),
        _ => FullMargin
    };

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        TileDensityTier tier = values.Count > 0 && values[0] is TileDensityTier t ? t : TileDensityTier.Full;
        PackingDisposition disp = values.Count > 1 && values[1] is PackingDisposition d ? d : PackingDisposition.LeftAnchored;
        return Resolve(tier, disp);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Thickness Resolve(TileDensityTier tier, PackingDisposition disp)
    {
        if (disp == PackingDisposition.MiniStrip) return MiniStripMargin;
        if (disp == PackingDisposition.HorizontalRibbon) return RibbonMargin;
        return tier switch
        {
            TileDensityTier.Compact => CompactMargin,
            TileDensityTier.Micro => MicroMargin,
            _ => FullMargin
        };
    }
}

public sealed class ThermalBarWidthConverter : IMultiValueConverter
{
    public static readonly ThermalBarWidthConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 2 ||
            values[0] is not double ratio ||
            values[1] is not double containerWidth ||
            !double.IsFinite(ratio) ||
            !double.IsFinite(containerWidth) ||
            containerWidth <= 0.0)
        {
            return 0.0;
        }

        return Math.Clamp(ratio, 0.0, 1.0) * containerWidth;
    }
}

public sealed class BoolToActiveTextConverter : IValueConverter
{
    public static readonly BoolToActiveTextConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool active = value is bool b && b;
        if (parameter is string spec)
        {
            int pipe = spec.IndexOf('|');
            if (pipe >= 0)
            {
                return active ? spec[(pipe + 1)..] : spec[..pipe];
            }
        }

        return string.Empty;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CoreModeEqualsConverter : IValueConverter
{
    public static readonly CoreModeEqualsConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is CoreDisplayMode mode && parameter is CoreDisplayMode target)
        {
            return mode == target;
        }

        if (value is CoreDisplayMode m && parameter is string s && Enum.TryParse(s, true, out CoreDisplayMode parsed))
        {
            return m == parsed;
        }

        return false;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
