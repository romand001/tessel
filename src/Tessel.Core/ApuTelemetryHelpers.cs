using System.Text.RegularExpressions;

namespace Tessel.Core;

/// <summary>
/// Classifies whether a GPU adapter name corresponds to an integrated APU/iGPU whose power draw
/// is typically rolled into the shared CPU/APU package power rail.
/// </summary>
public static class IntegratedGpuClassifier
{
    private static readonly Regex DiscreteGpuRegex = new(
        @"\b(?:RTX|GTX|GeForce|Quadro|Tesla|Titan|FirePro|RX(?:\s*\d+\w*)?|Radeon(?:\(TM\))?\s+Pro\s+W\d+\w*|Arc(?:\(TM\))?\s+[AB]\d+\w*)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AmdIntegratedRegex = new(
        @"\bRadeon(?:\(TM\))?\s+(?:[6789]\d0M|Graphics|Vega)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex IntelIntegratedRegex = new(
        @"\bIntel(?:\(R\))?\s+(?:UHD|HD\s+Graphics|Iris|Arc(?:\(TM\))?\s+Graphics|Graphics)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AppleIntegratedRegex = new(
        @"\bApple\s+(?:M\d+\w*|GPU)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Returns true when <paramref name="gpuName"/> matches a known integrated APU/iGPU/Apple Silicon pattern
    /// and does not match any discrete graphics card signature.
    /// </summary>
    public static bool IsLikelyIntegratedGpu(string? gpuName)
    {
        if (string.IsNullOrWhiteSpace(gpuName))
        {
            return false;
        }

        // Reject discrete GPUs first so integrated heuristics never mask a discrete board sensor
        if (DiscreteGpuRegex.IsMatch(gpuName))
        {
            return false;
        }

        return AmdIntegratedRegex.IsMatch(gpuName)
            || IntelIntegratedRegex.IsMatch(gpuName)
            || AppleIntegratedRegex.IsMatch(gpuName);
    }
}

/// <summary>
/// Builds adaptive hover tooltips for individual CPU core/thread cells so unavailable per-core
/// temperatures are omitted instead of showing dead placeholders while exposed SMU power is shown.
/// </summary>
public static class CoreTooltipFormatter
{
    /// <summary>
    /// Formats a core/thread hover tooltip containing label, load, clock, and optional temperature/power.
    /// </summary>
    public static string Format(CoreSample sample) => Format(sample, TemperatureUnit.Celsius);

    /// <summary>
    /// Formats a core/thread hover tooltip using the specified <see cref="TemperatureUnit"/>.
    /// </summary>
    public static string Format(CoreSample sample, TemperatureUnit temperatureUnit)
    {
        ArgumentNullException.ThrowIfNull(sample);

        var parts = new List<string>(5)
        {
            sample.Label,
            $"Load: {TelemetryFormatter.Percent(sample.LoadPercent)}",
            $"Clock: {TelemetryFormatter.FrequencyMHz(sample.ClockMHz)}"
        };

        if (sample.TemperatureC is double temp && double.IsFinite(temp))
        {
            parts.Add($"Temp: {TelemetryFormatter.Temperature(temp, temperatureUnit)}");
        }

        if (sample.PowerWatts is double power && double.IsFinite(power) && power > 0.0)
        {
            parts.Add($"Power: {TelemetryFormatter.Watts(power)}");
        }

        return string.Join("  •  ", parts);
    }
}
