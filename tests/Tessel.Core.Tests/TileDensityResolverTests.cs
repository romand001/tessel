using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Boundary and threshold tests for <see cref="TileDensityResolver"/>.
/// </summary>
public sealed class TileDensityResolverTests
{
    [Theory]
    // Width Micro boundary (175.0)
    [InlineData(DashboardTileId.Gpu, 174.9, 300.0, TileDensityTier.Micro)]
    [InlineData(DashboardTileId.Gpu, 175.0, 300.0, TileDensityTier.Compact)]
    // Width Compact boundary (230.0)
    [InlineData(DashboardTileId.Gpu, 229.9, 300.0, TileDensityTier.Compact)]
    [InlineData(DashboardTileId.Gpu, 230.0, 300.0, TileDensityTier.Full)]
    // Height Micro boundary (125.0) for standard tiles
    [InlineData(DashboardTileId.Memory, 300.0, 124.9, TileDensityTier.Micro)]
    [InlineData(DashboardTileId.Memory, 300.0, 125.0, TileDensityTier.Compact)]
    // Height Compact boundary (200.0)
    [InlineData(DashboardTileId.Memory, 300.0, 199.9, TileDensityTier.Compact)]
    [InlineData(DashboardTileId.Memory, 300.0, 200.0, TileDensityTier.Full)]
    // ThermalsPower elevated Micro height boundary (145.0)
    [InlineData(DashboardTileId.ThermalsPower, 300.0, 144.9, TileDensityTier.Micro)]
    [InlineData(DashboardTileId.ThermalsPower, 300.0, 145.0, TileDensityTier.Compact)]
    [InlineData(DashboardTileId.ThermalsPower, 300.0, 200.0, TileDensityTier.Full)]
    // Non-finite and non-positive dimensions degrade safely to Micro
    [InlineData(DashboardTileId.Cpu, 0.0, 300.0, TileDensityTier.Micro)]
    [InlineData(DashboardTileId.Cpu, 300.0, 0.0, TileDensityTier.Micro)]
    [InlineData(DashboardTileId.Cpu, -50.0, 300.0, TileDensityTier.Micro)]
    [InlineData(DashboardTileId.Cpu, double.NaN, 300.0, TileDensityTier.Micro)]
    [InlineData(DashboardTileId.Cpu, 300.0, double.PositiveInfinity, TileDensityTier.Micro)]
    public void Resolve_TileDimensions_ReturnsExpectedDensityTier(
        DashboardTileId tileId,
        double width,
        double height,
        TileDensityTier expected)
    {
        Assert.Equal(expected, TileDensityResolver.Resolve(tileId, width, height));
    }
}
