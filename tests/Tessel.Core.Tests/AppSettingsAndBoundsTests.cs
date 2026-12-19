using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="AppSettings"/> cadence normalization and <see cref="WindowBoundsClamper"/>.
/// </summary>
public sealed class AppSettingsAndBoundsTests
{
    [Fact]
    public void AppSettings_Defaults_MatchSpec()
    {
        var settings = new AppSettings();

        Assert.Null(settings.WindowLeft);
        Assert.Null(settings.WindowTop);
        Assert.Equal(1240, settings.WindowWidth);
        Assert.Equal(780, settings.WindowHeight);
        Assert.False(settings.AlwaysOnTop);
        Assert.Equal(AppSettings.DefaultIntervalMs, settings.SamplingIntervalMs);
        Assert.Equal(CoreDisplayMode.Physical, settings.CoreDisplayMode);
    }

    [Theory]
    [InlineData(-100, 500)]
    [InlineData(0, 500)]
    [InlineData(500, 500)]
    [InlineData(750, 500)]
    [InlineData(751, 1000)]
    [InlineData(1000, 1000)]
    [InlineData(1499, 1000)]
    [InlineData(1500, 2000)]
    [InlineData(2000, 2000)]
    [InlineData(10000, 2000)]
    public void NormalizeSamplingIntervalMs_MapsToSupportedCadences(int inputMs, int expectedMs)
    {
        Assert.Equal(expectedMs, AppSettings.NormalizeSamplingIntervalMs(inputMs));
    }

    [Fact]
    public void Clamp_NullSavedPosition_CentersOnVirtualScreen()
    {
        WindowBounds bounds = WindowBoundsClamper.Clamp(
            savedLeft: null,
            savedTop: null,
            savedWidth: 1240,
            savedHeight: 780,
            virtualLeft: 0,
            virtualTop: 0,
            virtualWidth: 1920,
            virtualHeight: 1080);

        Assert.Equal(new WindowBounds(340, 150, 1240, 780), bounds);
    }

    [Fact]
    public void Clamp_EnforcesMinimumDimensionsAndVirtualScreenMaximums()
    {
        WindowBounds tooSmall = WindowBoundsClamper.Clamp(
            savedLeft: 100,
            savedTop: 100,
            savedWidth: 100,
            savedHeight: 150,
            virtualLeft: 0,
            virtualTop: 0,
            virtualWidth: 1920,
            virtualHeight: 1080);

        Assert.Equal(WindowBoundsClamper.MinWidth, tooSmall.Width);
        Assert.Equal(WindowBoundsClamper.MinHeight, tooSmall.Height);

        WindowBounds tooLarge = WindowBoundsClamper.Clamp(
            savedLeft: 0,
            savedTop: 0,
            savedWidth: 3000,
            savedHeight: 2000,
            virtualLeft: 0,
            virtualTop: 0,
            virtualWidth: 1280,
            virtualHeight: 720);

        Assert.Equal(1280, tooLarge.Width);
        Assert.Equal(720, tooLarge.Height);
    }

    [Fact]
    public void Clamp_OffScreenAndNegativeMonitorCoordinates_ClampsKeepingTitlebarReachable()
    {
        // Secondary monitor on left (-1920..0, top -100..980): off-screen left/top clamps cleanly
        WindowBounds negativeMonitor = WindowBoundsClamper.Clamp(
            savedLeft: -5000,
            savedTop: -500,
            savedWidth: 800,
            savedHeight: 600,
            virtualLeft: -1920,
            virtualTop: -100,
            virtualWidth: 3840,
            virtualHeight: 1180);

        // minLeft = -1920 - 800 + 80 = -2640, top >= virtualTop (-100)
        Assert.Equal(-2640, negativeMonitor.Left);
        Assert.Equal(-100, negativeMonitor.Top);

        // Way off right/bottom of 1920x1080 monitor
        WindowBounds offRightBottom = WindowBoundsClamper.Clamp(
            savedLeft: 5000,
            savedTop: 5000,
            savedWidth: 600,
            savedHeight: 400,
            virtualLeft: 0,
            virtualTop: 0,
            virtualWidth: 1920,
            virtualHeight: 1080);

        // maxLeft = 1920 - 80 = 1840, maxTop = 1080 - 80 = 1000
        Assert.Equal(1840, offRightBottom.Left);
        Assert.Equal(1000, offRightBottom.Top);
    }

    [Fact]
    public void Clamp_NonFiniteInputs_FallsBackToSafeDefaults()
    {
        WindowBounds bounds = WindowBoundsClamper.Clamp(
            savedLeft: double.NaN,
            savedTop: double.PositiveInfinity,
            savedWidth: double.NaN,
            savedHeight: double.NegativeInfinity,
            virtualLeft: double.NaN,
            virtualTop: double.NaN,
            virtualWidth: double.NaN,
            virtualHeight: double.PositiveInfinity);

        Assert.Equal(new WindowBounds(0, 0, 1240, 780), bounds);
    }
}
