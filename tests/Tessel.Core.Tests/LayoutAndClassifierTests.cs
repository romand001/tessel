using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="LayoutModeResolver"/> and <see cref="ThermalThresholdClassifier"/>.
/// </summary>
public sealed class LayoutAndClassifierTests
{
    [Theory]
    [InlineData(double.NaN, DashboardLayoutMode.MiniStrip)]
    [InlineData(-10.0, DashboardLayoutMode.MiniStrip)]
    [InlineData(0.0, DashboardLayoutMode.MiniStrip)]
    [InlineData(240.0, DashboardLayoutMode.MiniStrip)]
    [InlineData(379.9, DashboardLayoutMode.MiniStrip)]
    [InlineData(380.0, DashboardLayoutMode.Compact)]
    [InlineData(679.9, DashboardLayoutMode.Compact)]
    [InlineData(680.0, DashboardLayoutMode.Medium)]
    [InlineData(1079.9, DashboardLayoutMode.Medium)]
    [InlineData(1080.0, DashboardLayoutMode.Wide)]
    [InlineData(1920.0, DashboardLayoutMode.Wide)]
    [InlineData(double.PositiveInfinity, DashboardLayoutMode.Wide)]
    public void Resolve_WidthBreakpoints_ReturnsExpectedLayoutMode(double width, DashboardLayoutMode expected)
    {
        Assert.Equal(expected, LayoutModeResolver.Resolve(width));
    }

    [Theory]
    [InlineData(1200.0, 0, 1)]
    [InlineData(1200.0, 1, 1)]
    [InlineData(1100.0, 12, 6)]
    [InlineData(1100.0, 4, 4)]
    [InlineData(1099.9, 12, 4)]
    [InlineData(760.0, 12, 4)]
    [InlineData(759.9, 12, 3)]
    [InlineData(460.0, 12, 3)]
    [InlineData(459.9, 12, 2)]
    [InlineData(300.0, 24, 2)]
    public void ResolveCoreMatrixColumns_WidthAndTileCount_ReturnsExpectedColumns(
        double width,
        int tileCount,
        int expectedColumns)
    {
        Assert.Equal(expectedColumns, LayoutModeResolver.ResolveCoreMatrixColumns(width, tileCount));
    }

    [Theory]
    [InlineData(false, 400.0, 210.0, true)]
    [InlineData(false, 210.0, 210.0, true)]
    [InlineData(false, 209.9, 210.0, false)]
    [InlineData(false, 120.0, 210.0, false)]
    [InlineData(false, 0.0, 210.0, false)]
    [InlineData(false, -10.0, 210.0, false)]
    [InlineData(true, 400.0, 210.0, false)]
    [InlineData(true, 210.0, 210.0, false)]
    [InlineData(false, 300.0, 0.0, false)]
    [InlineData(false, 300.0, -5.0, false)]
    [InlineData(false, double.NaN, 210.0, false)]
    [InlineData(false, 300.0, double.NaN, false)]
    [InlineData(false, double.PositiveInfinity, 210.0, false)]
    [InlineData(false, 300.0, double.PositiveInfinity, false)]
    public void ShouldShowTitlebarActions_EvaluatesSpaceAndMiniStripConstraints(
        bool isWindowMiniStrip,
        double availableWidth,
        double requiredWidth,
        bool expected)
    {
        Assert.Equal(
            expected,
            LayoutModeResolver.ShouldShowTitlebarActions(isWindowMiniStrip, availableWidth, requiredWidth));
    }

    [Theory]
    [InlineData(null, MetricSeverity.Unknown)]
    [InlineData(double.NaN, MetricSeverity.Unknown)]
    [InlineData(double.PositiveInfinity, MetricSeverity.Unknown)]
    [InlineData(double.NegativeInfinity, MetricSeverity.Unknown)]
    [InlineData(-5.0, MetricSeverity.Nominal)]
    [InlineData(0.0, MetricSeverity.Nominal)]
    [InlineData(69.9, MetricSeverity.Nominal)]
    [InlineData(70.0, MetricSeverity.Warm)]
    [InlineData(84.9, MetricSeverity.Warm)]
    [InlineData(85.0, MetricSeverity.Hot)]
    [InlineData(105.0, MetricSeverity.Hot)]
    public void ClassifyTemperature_BoundaryValues_ReturnsExpectedSeverity(double? tempC, MetricSeverity expected)
    {
        Assert.Equal(expected, ThermalThresholdClassifier.ClassifyTemperature(tempC));
    }

    [Theory]
    [InlineData(null, MetricSeverity.Unknown)]
    [InlineData(double.NaN, MetricSeverity.Unknown)]
    [InlineData(double.PositiveInfinity, MetricSeverity.Unknown)]
    [InlineData(double.NegativeInfinity, MetricSeverity.Unknown)]
    [InlineData(0.0, MetricSeverity.Nominal)]
    [InlineData(69.9, MetricSeverity.Nominal)]
    [InlineData(70.0, MetricSeverity.Warm)]
    [InlineData(89.9, MetricSeverity.Warm)]
    [InlineData(90.0, MetricSeverity.Hot)]
    [InlineData(100.0, MetricSeverity.Hot)]
    public void ClassifyLoad_BoundaryValues_ReturnsExpectedSeverity(double? percent, MetricSeverity expected)
    {
        Assert.Equal(expected, ThermalThresholdClassifier.ClassifyLoad(percent));
    }

    [Theory]
    [InlineData(null, 0.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(double.PositiveInfinity, 0.0)]
    [InlineData(double.NegativeInfinity, 0.0)]
    [InlineData(0.0, 0.05)]
    [InlineData(10.0, 0.05)]
    [InlineData(20.0, 0.06)]
    [InlineData(60.0, 0.53)]
    [InlineData(100.0, 1.0)]
    [InlineData(125.0, 1.0)]
    public void ComputeThermalBarRatio_BoundaryValues_ReturnsExpectedRatio(double? tempC, double expected)
    {
        Assert.Equal(expected, ThermalThresholdClassifier.ComputeThermalBarRatio(tempC), precision: 6);
    }
}
