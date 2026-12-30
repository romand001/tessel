namespace Tessel.Core;

/// <summary>
/// Responsive dashboard layout breakpoints.
/// </summary>
public enum DashboardLayoutMode
{
    MiniStrip,
    Compact,
    Medium,
    Wide
}

/// <summary>
/// Resolves responsive layout mode and grid column counts from available window width.
/// </summary>
public static class LayoutModeResolver
{
    public const double MiniStripMaxWidth = 380.0;
    public const double CompactMaxWidth = 680.0;
    public const double MediumMaxWidth = 1080.0;

    /// <summary>
    /// Maps a content width in device-independent pixels to the active layout breakpoint.
    /// </summary>
    public static DashboardLayoutMode Resolve(double width)
    {
        if (double.IsNaN(width) || width < MiniStripMaxWidth)
        {
            return DashboardLayoutMode.MiniStrip;
        }

        if (width < CompactMaxWidth)
        {
            return DashboardLayoutMode.Compact;
        }

        if (width < MediumMaxWidth)
        {
            return DashboardLayoutMode.Medium;
        }

        return DashboardLayoutMode.Wide;
    }

    /// <summary>
    /// Calculates a balanced column count for the Compact Core Matrix based on width and tile count.
    /// </summary>
    public static int ResolveCoreMatrixColumns(double width, int tileCount)
    {
        if (tileCount <= 1)
        {
            return 1;
        }

        // Choose a clean divisor-friendly column count so rows look intentional
        int maxColumns = width switch
        {
            >= 1100 => 6,
            >= 760 => 4,
            >= 460 => 3,
            _ => 2
        };

        return Math.Min(maxColumns, tileCount);
    }

    /// <summary>
    /// Determines whether the optional titlebar shortcut buttons (Devices and Processes)
    /// fit in the remaining horizontal space between the left controls and right window controls.
    /// </summary>
    public static bool ShouldShowTitlebarActions(
        bool isWindowMiniStrip,
        double availableWidth,
        double requiredWidth)
    {
        if (isWindowMiniStrip)
        {
            return false;
        }

        if (!double.IsFinite(availableWidth) || !double.IsFinite(requiredWidth))
        {
            return false;
        }

        return requiredWidth > 0.0 && availableWidth >= requiredWidth;
    }
}

/// <summary>
/// Severity band used for subtle Obsidian Telemetry functional color shifts.
/// </summary>
public enum MetricSeverity
{
    Unknown,
    Nominal,
    Warm,
    Hot
}

/// <summary>
/// Classifies temperatures and utilization percentages into nominal, warm, or hot severity bands.
/// </summary>
public static class ThermalThresholdClassifier
{
    public const double WarmTempC = 70.0;
    public const double HotTempC = 85.0;
    public const double WarmLoadPercent = 70.0;
    public const double HotLoadPercent = 90.0;

    /// <summary>
    /// Classifies a hardware temperature in Celsius into a visual severity level using default thresholds.
    /// </summary>
    public static MetricSeverity ClassifyTemperature(double? tempC) =>
        ClassifyTemperature(tempC, WarmTempC, HotTempC);

    /// <summary>
    /// Classifies a hardware temperature in Celsius into a visual severity level using custom thresholds.
    /// </summary>
    public static MetricSeverity ClassifyTemperature(double? tempC, double warmTempC, double hotTempC)
    {
        if (tempC is null || double.IsNaN(tempC.Value) || double.IsInfinity(tempC.Value))
        {
            return MetricSeverity.Unknown;
        }

        if (tempC.Value >= hotTempC)
        {
            return MetricSeverity.Hot;
        }

        if (tempC.Value >= warmTempC)
        {
            return MetricSeverity.Warm;
        }

        return MetricSeverity.Nominal;
    }

    /// <summary>
    /// Classifies a 0..100 utilization percentage into a visual severity level using default thresholds.
    /// </summary>
    public static MetricSeverity ClassifyLoad(double? percent) =>
        ClassifyLoad(percent, WarmLoadPercent, HotLoadPercent);

    /// <summary>
    /// Classifies a 0..100 utilization percentage into a visual severity level using custom thresholds.
    /// </summary>
    public static MetricSeverity ClassifyLoad(double? percent, double warmLoadPercent, double hotLoadPercent)
    {
        if (percent is null || double.IsNaN(percent.Value) || double.IsInfinity(percent.Value))
        {
            return MetricSeverity.Unknown;
        }

        if (percent.Value >= hotLoadPercent)
        {
            return MetricSeverity.Hot;
        }

        if (percent.Value >= warmLoadPercent)
        {
            return MetricSeverity.Warm;
        }

        return MetricSeverity.Nominal;
    }

    /// <summary>
    /// Maps a temperature in Celsius onto a normalized [0.05, 1.0] thermal intensity bar ratio.
    /// Returns 0.0 for null, NaN, or infinite readings.
    /// </summary>
    public static double ComputeThermalBarRatio(double? tempC)
    {
        if (tempC is null || !double.IsFinite(tempC.Value))
        {
            return 0.0;
        }

        // Linearly map [20°C, 100°C] -> [0.06, 1.00] and clamp valid readings to [0.05, 1.00]
        double normalized = 0.06 + (((tempC.Value - 20.0) / 80.0) * 0.94);
        return Math.Clamp(normalized, 0.05, 1.0);
    }
}
