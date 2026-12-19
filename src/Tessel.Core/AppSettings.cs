namespace Tessel.Core;

/// <summary>
/// Toggle mode for the Compact Core Matrix on the CPU card.
/// </summary>
public enum CoreDisplayMode
{
    Physical,
    Logical
}

/// <summary>
/// User preferences persisted locally between launches.
/// </summary>
public sealed class AppSettings
{
    public const int FastIntervalMs = 500;
    public const int DefaultIntervalMs = 1000;
    public const int SlowIntervalMs = 2000;

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 1240;
    public double WindowHeight { get; set; } = 780;
    public bool AlwaysOnTop { get; set; }
    public int SamplingIntervalMs { get; set; } = DefaultIntervalMs;
    public CoreDisplayMode CoreDisplayMode { get; set; } = CoreDisplayMode.Physical;

    /// <summary>
    /// Normalizes a persisted or requested interval to one of the supported cadences (500, 1000, 2000 ms).
    /// </summary>
    public static int NormalizeSamplingIntervalMs(int ms) => ms switch
    {
        <= 750 => FastIntervalMs,
        >= 1500 => SlowIntervalMs,
        _ => DefaultIntervalMs
    };
}

/// <summary>
/// Immutable rectangular bounds for clamping persisted window positions safely to visible displays.
/// </summary>
public readonly record struct WindowBounds(double Left, double Top, double Width, double Height);

/// <summary>
/// Ensures restored window bounds stay within minimum dimensions and visible screen area.
/// </summary>
public static class WindowBoundsClamper
{
    public const double MinWidth = 240.0;
    public const double MinHeight = 320.0;
    private const double MinVisibleEdge = 80.0;

    /// <summary>
    /// Clamps saved window coordinates against virtual screen bounds so the window never opens off-screen.
    /// </summary>
    public static WindowBounds Clamp(
        double? savedLeft,
        double? savedTop,
        double savedWidth,
        double savedHeight,
        double virtualLeft,
        double virtualTop,
        double virtualWidth,
        double virtualHeight)
    {
        double safeVirtualLeft = double.IsFinite(virtualLeft) ? virtualLeft : 0.0;
        double safeVirtualTop = double.IsFinite(virtualTop) ? virtualTop : 0.0;
        double safeVirtualWidth = double.IsFinite(virtualWidth) ? Math.Max(MinWidth, virtualWidth) : 1240.0;
        double safeVirtualHeight = double.IsFinite(virtualHeight) ? Math.Max(MinHeight, virtualHeight) : 780.0;

        double width = double.IsFinite(savedWidth)
            ? Math.Clamp(savedWidth, MinWidth, safeVirtualWidth)
            : Math.Min(1240.0, safeVirtualWidth);

        double height = double.IsFinite(savedHeight)
            ? Math.Clamp(savedHeight, MinHeight, safeVirtualHeight)
            : Math.Min(780.0, safeVirtualHeight);

        // Center within virtual screen when no prior position exists
        double left = savedLeft is double l && double.IsFinite(l)
            ? l
            : safeVirtualLeft + (safeVirtualWidth - width) / 2.0;

        double top = savedTop is double t && double.IsFinite(t)
            ? t
            : safeVirtualTop + (safeVirtualHeight - height) / 2.0;

        // Keep at least MinVisibleEdge pixels inside the virtual screen and top bar reachable
        double maxLeft = safeVirtualLeft + safeVirtualWidth - Math.Min(MinVisibleEdge, width);
        double minLeft = safeVirtualLeft - width + Math.Min(MinVisibleEdge, width);
        double maxTop = safeVirtualTop + safeVirtualHeight - Math.Min(MinVisibleEdge, height);

        left = Math.Clamp(left, minLeft, maxLeft);
        top = Math.Clamp(top, safeVirtualTop, Math.Max(safeVirtualTop, maxTop));

        return new WindowBounds(left, top, width, height);
    }
}
