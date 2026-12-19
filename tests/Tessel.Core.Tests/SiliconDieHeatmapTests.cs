using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="SiliconDieHeatmapMapper"/>.
/// </summary>
public sealed class SiliconDieHeatmapTests
{
    private static double ComputeWcagLuminance(RgbColor color)
    {
        static double ToLinear(byte channel)
        {
            double c = channel / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * ToLinear(color.R))
             + (0.7152 * ToLinear(color.G))
             + (0.0722 * ToLinear(color.B));
    }

    private static double ComputeWcagContrast(RgbColor a, RgbColor b)
    {
        double la = ComputeWcagLuminance(a);
        double lb = ComputeWcagLuminance(b);
        double lMax = Math.Max(la, lb);
        double lMin = Math.Min(la, lb);
        return (lMax + 0.05) / (lMin + 0.05);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Map_MissingOrNonFiniteLoad_ReturnsIdleState(double? loadPercent)
    {
        HeatmapCellVisual visual = SiliconDieHeatmapMapper.Map(loadPercent);

        Assert.Equal(0.0, visual.NormalizedLoad);
        Assert.Equal(0.0, visual.GlowOpacity);
        Assert.Equal(new RgbColor(21, 25, 34), visual.FillColor);
        Assert.Equal(new RgbColor(38, 43, 54), visual.BorderColor);
        Assert.Equal(new RgbColor(139, 147, 164), visual.TextColor);
    }

    [Theory]
    [InlineData(-100.0, 0.0)]
    [InlineData(-0.01, 0.0)]
    [InlineData(100.01, 100.0)]
    [InlineData(250.0, 100.0)]
    public void Map_OutOfRangeFiniteLoad_ClampsToZeroOrHundred(double inputLoad, double expectedClampedLoad)
    {
        HeatmapCellVisual actual = SiliconDieHeatmapMapper.Map(inputLoad);
        HeatmapCellVisual expected = SiliconDieHeatmapMapper.Map(expectedClampedLoad);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Map_SampledCurveEveryHalfPercent_HasMonotonicLuminanceAndWcagContrast()
    {
        double previousLuminance = -1.0;

        // Sample 201 points across [0.0, 100.0] in 0.5% increments
        for (int i = 0; i <= 200; i++)
        {
            double load = i * 0.5;
            HeatmapCellVisual visual = SiliconDieHeatmapMapper.Map(load);

            Assert.InRange(visual.NormalizedLoad, 0.0, 1.0);
            Assert.True(
                visual.RelativeLuminance >= previousLuminance,
                $"Luminance decreased at {load}%: {visual.RelativeLuminance} < {previousLuminance}");

            double contrast = ComputeWcagContrast(visual.FillColor, visual.TextColor);
            Assert.True(
                contrast >= 4.5,
                $"WCAG contrast below 4.5 at {load}%: {contrast:F3} (fill={visual.FillColor}, text={visual.TextColor})");

            previousLuminance = visual.RelativeLuminance;
        }
    }

    [Fact]
    public void Map_KeyGradientStopsAndGlow_FollowLuminousProgression()
    {
        HeatmapCellVisual idle = SiliconDieHeatmapMapper.Map(0.0);
        HeatmapCellVisual cyan = SiliconDieHeatmapMapper.Map(40.0);
        HeatmapCellVisual preGlow = SiliconDieHeatmapMapper.Map(70.0);
        HeatmapCellVisual amber = SiliconDieHeatmapMapper.Map(72.0);
        HeatmapCellVisual midPeak = SiliconDieHeatmapMapper.Map(85.0);
        HeatmapCellVisual coral = SiliconDieHeatmapMapper.Map(100.0);

        Assert.Equal(new RgbColor(21, 25, 34), idle.FillColor);
        Assert.Equal(new RgbColor(22, 115, 152), cyan.FillColor);
        Assert.Equal(new RgbColor(204, 122, 12), amber.FillColor);
        Assert.Equal(new RgbColor(251, 113, 133), coral.FillColor);

        Assert.Equal(0.0, idle.GlowOpacity);
        Assert.Equal(0.0, cyan.GlowOpacity);
        Assert.Equal(0.0, preGlow.GlowOpacity);
        Assert.True(amber.GlowOpacity > 0.0 && amber.GlowOpacity < midPeak.GlowOpacity);
        Assert.True(midPeak.GlowOpacity < coral.GlowOpacity);
        Assert.Equal(0.65, coral.GlowOpacity, precision: 6);
    }

    [Theory]
    [InlineData(12, 400.0, 240.0)]
    [InlineData(12, 260.0, 260.0)]
    [InlineData(12, 200.0, 420.0)]
    [InlineData(24, 520.0, 260.0)]
    [InlineData(24, 300.0, 300.0)]
    [InlineData(24, 240.0, 480.0)]
    [InlineData(1, 300.0, 200.0)]
    [InlineData(4, 300.0, 200.0)]
    [InlineData(6, 360.0, 180.0)]
    [InlineData(8, 400.0, 200.0)]
    [InlineData(16, 400.0, 400.0)]
    [InlineData(32, 640.0, 320.0)]
    public void ComputeGrid_ValidCountsAndAspects_FitsTilesWithExpectedOrientation(
        int tileCount,
        double width,
        double height)
    {
        SiliconDieGridDimensions dims = SiliconDieHeatmapMapper.ComputeGrid(tileCount, width, height);

        Assert.True(dims.Columns >= 1);
        Assert.True(dims.Rows >= 1);
        Assert.True(dims.Columns * dims.Rows >= tileCount);

        if (tileCount > 1)
        {
            if (width > height * 1.25)
            {
                Assert.True(dims.Columns >= dims.Rows, $"Expected landscape cols >= rows for {tileCount} at {width}x{height}, got {dims}");
            }
            else if (height > width * 1.25)
            {
                Assert.True(dims.Rows >= dims.Columns, $"Expected portrait rows >= cols for {tileCount} at {width}x{height}, got {dims}");
            }
        }
    }

    [Theory]
    [InlineData(12, 480.0, 360.0, 4, 3)]
    [InlineData(12, 600.0, 200.0, 6, 2)]
    [InlineData(12, 300.0, 400.0, 3, 4)]
    [InlineData(24, 600.0, 400.0, 6, 4)]
    [InlineData(24, 800.0, 300.0, 8, 3)]
    [InlineData(24, 400.0, 600.0, 4, 6)]
    public void ComputeGrid_StandardCoreAndThreadCounts_ProduceCleanDivisorMatrices(
        int tileCount,
        double width,
        double height,
        int expectedCols,
        int expectedRows)
    {
        SiliconDieGridDimensions dims = SiliconDieHeatmapMapper.ComputeGrid(tileCount, width, height);

        Assert.Equal(new SiliconDieGridDimensions(expectedCols, expectedRows), dims);
        Assert.Equal(tileCount, dims.Columns * dims.Rows);
    }

    [Theory]
    [InlineData(0, 300.0, 200.0)]
    [InlineData(-4, 300.0, 200.0)]
    [InlineData(12, 0.0, 200.0)]
    [InlineData(12, 300.0, -1.0)]
    [InlineData(24, double.NaN, double.PositiveInfinity)]
    public void ComputeGrid_DegenerateInputs_ReturnsSafeValidGrid(int tileCount, double width, double height)
    {
        SiliconDieGridDimensions dims = SiliconDieHeatmapMapper.ComputeGrid(tileCount, width, height);

        Assert.True(dims.Columns >= 1);
        Assert.True(dims.Rows >= 1);

        if (tileCount <= 0)
        {
            Assert.Equal(new SiliconDieGridDimensions(1, 1), dims);
        }
        else
        {
            Assert.True(dims.Columns * dims.Rows >= tileCount);
        }
    }
}
