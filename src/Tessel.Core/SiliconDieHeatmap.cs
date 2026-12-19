namespace Tessel.Core;

/// <summary>
/// Immutable 8-bit sRGB color triple for pure domain heatmap calculations.
/// </summary>
public readonly record struct RgbColor(byte R, byte G, byte B);

/// <summary>
/// Resolved visual attributes for a single Silicon Die CPU core heatmap cell.
/// </summary>
public readonly record struct HeatmapCellVisual(
    double NormalizedLoad,
    double RelativeLuminance,
    RgbColor FillColor,
    RgbColor BorderColor,
    RgbColor TextColor,
    double GlowOpacity);

/// <summary>
/// Balanced grid dimensions for the Silicon Die core matrix.
/// </summary>
public readonly record struct SiliconDieGridDimensions(int Columns, int Rows);

/// <summary>
/// Maps CPU core utilization onto a continuous linear-RGB luminance curve and resolves Silicon Die grid dimensions.
/// </summary>
public static class SiliconDieHeatmapMapper
{
    // Idle/unknown cell colors
    private static readonly RgbColor IdleFillColor = new(21, 25, 34);       // #151922
    private static readonly RgbColor IdleBorderColor = new(38, 43, 54);     // #262B36
    private static readonly RgbColor MutedTextColor = new(139, 147, 164);   // #8B93A4

    // High-contrast foreground candidates for WCAG selection
    private static readonly RgbColor LightTextColor = new(255, 255, 255);   // #FFFFFF
    private static readonly RgbColor DarkTextColor = new(3, 4, 7);          // #030407
    private static readonly double DarkTextLuminance = ComputeSrgbLuminance(DarkTextColor);
    private const double LightTextLuminance = 1.0;

    // Gradient stops ordered by normalized load t in [0, 1]
    private static readonly (double Stop, RgbColor Fill, RgbColor Border)[] Stops =
    [
        (0.00, new RgbColor(21, 25, 34), new RgbColor(38, 43, 54)),     // #151922 | #262B36
        (0.40, new RgbColor(22, 115, 152), new RgbColor(56, 189, 248)), // #167398 | #38BDF8
        (0.72, new RgbColor(204, 122, 12), new RgbColor(245, 158, 11)), // #CC7A0C | #F59E0B
        (1.00, new RgbColor(251, 113, 133), new RgbColor(255, 143, 163)) // #FB7185 | #FF8FA3
    ];

    private static readonly double IdleRelativeLuminance = ComputeSrgbLuminance(IdleFillColor);

    /// <summary>
    /// Maps a core utilization percentage (0..100) onto the Silicon Die luminous intensity curve.
    /// Null, NaN, or infinite values return the idle muted state.
    /// </summary>
    public static HeatmapCellVisual Map(double? loadPercent)
    {
        // Sanitize missing or non-finite telemetry to the quiet idle state
        if (loadPercent is null || !double.IsFinite(loadPercent.Value))
        {
            return new HeatmapCellVisual(
                NormalizedLoad: 0.0,
                RelativeLuminance: IdleRelativeLuminance,
                FillColor: IdleFillColor,
                BorderColor: IdleBorderColor,
                TextColor: MutedTextColor,
                GlowOpacity: 0.0);
        }

        // Clamp finite load to [0, 100] and normalize to [0, 1]
        double clampedLoad = Math.Clamp(loadPercent.Value, 0.0, 100.0);
        double t = clampedLoad / 100.0;

        // Locate the active gradient segment for linear-RGB interpolation
        int segmentIndex = 0;
        for (int i = 0; i < Stops.Length - 1; i++)
        {
            if (t >= Stops[i].Stop)
            {
                segmentIndex = i;
            }
        }

        var start = Stops[segmentIndex];
        var end = Stops[segmentIndex + 1];
        double span = end.Stop - start.Stop;
        double localT = span > 0.0 ? Math.Clamp((t - start.Stop) / span, 0.0, 1.0) : 0.0;

        // Interpolate fill and border colors in continuous linear-RGB space
        (double fillLr, double fillLg, double fillLb) = InterpolateLinearRgb(start.Fill, end.Fill, localT);
        RgbColor fillColor = LinearRgbToSrgb(fillLr, fillLg, fillLb);
        double continuousLuminance = 0.2126 * fillLr + 0.7152 * fillLg + 0.0722 * fillLb;

        (double borderLr, double borderLg, double borderLb) = InterpolateLinearRgb(start.Border, end.Border, localT);
        RgbColor borderColor = LinearRgbToSrgb(borderLr, borderLg, borderLb);

        // Pick #FFFFFF or #030407 based on WCAG contrast against the rendered sRGB fill
        RgbColor textColor = SelectHighContrastText(fillColor);

        // Ramp luminous peak glow cleanly above 70% load
        double glowOpacity = t <= 0.70
            ? 0.0
            : Math.Clamp((t - 0.70) / 0.30 * 0.65, 0.0, 0.65);

        return new HeatmapCellVisual(
            NormalizedLoad: t,
            RelativeLuminance: continuousLuminance,
            FillColor: fillColor,
            BorderColor: borderColor,
            TextColor: textColor,
            GlowOpacity: glowOpacity);
    }

    /// <summary>
    /// Computes balanced grid column and row counts minimizing cell aspect-ratio distortion and empty orphan cells.
    /// </summary>
    public static SiliconDieGridDimensions ComputeGrid(int tileCount, double availableWidth, double availableHeight)
    {
        if (tileCount <= 0)
        {
            return new SiliconDieGridDimensions(1, 1);
        }

        // Fall back to a balanced landscape aspect before initial WPF layout dimensions are known
        bool hasValidBounds = availableWidth > 0.0
            && availableHeight > 0.0
            && double.IsFinite(availableWidth)
            && double.IsFinite(availableHeight);

        double effectiveW = hasValidBounds ? availableWidth : (tileCount >= 16 ? 400.0 : 300.0);
        double effectiveH = hasValidBounds ? availableHeight : 200.0;

        int bestCols = 1;
        int bestRows = tileCount;
        double bestScore = double.PositiveInfinity;

        // Search all valid column counts to find the cleanest aspect ratio with minimal orphan cells
        for (int cols = 1; cols <= tileCount; cols++)
        {
            int rows = (int)Math.Ceiling((double)tileCount / cols);
            double cellW = effectiveW / cols;
            double cellH = effectiveH / rows;
            double aspectDistortion = Math.Max(cellW / cellH, cellH / cellW);

            // Penalize empty orphan cells and mildly prefer wider-than-tall cells on exact ties
            int totalCells = cols * rows;
            double orphanRatio = (double)(totalCells - tileCount) / totalCells;
            double tallTieBreaker = cellW < cellH ? 1e-4 : 0.0;
            double score = aspectDistortion + (0.35 * orphanRatio) + tallTieBreaker;

            if (score < bestScore)
            {
                bestScore = score;
                bestCols = cols;
                bestRows = rows;
            }
        }

        return new SiliconDieGridDimensions(bestCols, bestRows);
    }

    private static (double R, double G, double B) InterpolateLinearRgb(RgbColor a, RgbColor b, double t)
    {
        double ar = SrgbChannelToLinear(a.R);
        double ag = SrgbChannelToLinear(a.G);
        double ab = SrgbChannelToLinear(a.B);

        double br = SrgbChannelToLinear(b.R);
        double bg = SrgbChannelToLinear(b.G);
        double bb = SrgbChannelToLinear(b.B);

        return (
            ar + ((br - ar) * t),
            ag + ((bg - ag) * t),
            ab + ((bb - ab) * t));
    }

    private static RgbColor LinearRgbToSrgb(double r, double g, double b)
    {
        return new RgbColor(
            LinearToSrgbChannel(r),
            LinearToSrgbChannel(g),
            LinearToSrgbChannel(b));
    }

    private static RgbColor SelectHighContrastText(RgbColor background)
    {
        double bgLuminance = ComputeSrgbLuminance(background);
        double contrastWithLight = (LightTextLuminance + 0.05) / (bgLuminance + 0.05);
        double contrastWithDark = (bgLuminance + 0.05) / (DarkTextLuminance + 0.05);
        return contrastWithLight >= contrastWithDark ? LightTextColor : DarkTextColor;
    }

    private static double ComputeSrgbLuminance(RgbColor color)
    {
        double r = SrgbChannelToLinear(color.R);
        double g = SrgbChannelToLinear(color.G);
        double b = SrgbChannelToLinear(color.B);
        return (0.2126 * r) + (0.7152 * g) + (0.0722 * b);
    }

    private static double SrgbChannelToLinear(byte channel)
    {
        double c = channel / 255.0;
        return c <= 0.04045
            ? c / 12.92
            : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte LinearToSrgbChannel(double linear)
    {
        double clamped = Math.Clamp(linear, 0.0, 1.0);
        double srgb = clamped <= 0.0031308
            ? clamped * 12.92
            : (1.055 * Math.Pow(clamped, 1.0 / 2.4)) - 0.055;
        return (byte)Math.Clamp((int)Math.Round(srgb * 255.0), 0, 255);
    }
}
