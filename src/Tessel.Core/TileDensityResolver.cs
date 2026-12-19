namespace Tessel.Core;

/// <summary>
/// Canonical identifiers for every top-level dashboard telemetry tile.
/// </summary>
public enum DashboardTileId
{
    Cpu,
    Gpu,
    Memory,
    ThermalsPower,
    Storage,
    Network,
    Npu
}

/// <summary>
/// Inside-tile content density tier governing which secondary metrics collapse into hover tooltips.
/// </summary>
public enum TileDensityTier
{
    Full,
    Compact,
    Micro
}

/// <summary>
/// Resolves the adaptive inside-tile density tier from a tile's allocated rectangle dimensions.
/// </summary>
public static class TileDensityResolver
{
    public const double MicroMaxWidth = 175.0;
    public const double MicroMaxHeight = 125.0;
    public const double ThermalsPowerMicroMaxHeight = 145.0;
    public const double CompactMaxWidth = 230.0;
    public const double CompactMaxHeight = 200.0;

    /// <summary>
    /// Selects <see cref="TileDensityTier.Full"/>, <see cref="TileDensityTier.Compact"/>, or
    /// <see cref="TileDensityTier.Micro"/> for a tile based on its allocated width and height.
    /// </summary>
    public static TileDensityTier Resolve(DashboardTileId tileId, double width, double height)
    {
        // Guard invalid or collapsed dimensions to the most concise tier
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0.0 || height <= 0.0)
        {
            return TileDensityTier.Micro;
        }

        // ThermalsPower needs slightly more vertical room before leaving Micro so multi-row bars never clip
        double microHeightThreshold = tileId == DashboardTileId.ThermalsPower
            ? ThermalsPowerMicroMaxHeight
            : MicroMaxHeight;

        if (width < MicroMaxWidth || height < microHeightThreshold)
        {
            return TileDensityTier.Micro;
        }

        if (width < CompactMaxWidth || height < CompactMaxHeight)
        {
            return TileDensityTier.Compact;
        }

        return TileDensityTier.Full;
    }
}
