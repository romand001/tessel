using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="TelemetryFormatter"/> unit scaling, rounding, and "—" fallbacks.
/// </summary>
public sealed class TelemetryFormatterTests
{
    [Theory]
    [InlineData(null, 0, "—")]
    [InlineData(double.NaN, 0, "—")]
    [InlineData(double.PositiveInfinity, 1, "—")]
    [InlineData(double.NegativeInfinity, 0, "—")]
    [InlineData(-5.0, 0, "0%")]
    [InlineData(0.0, 0, "0%")]
    [InlineData(42.34, 1, "42.3%")]
    [InlineData(125.0, 0, "100%")]
    public void Percent_FormatsAndClampsWithFallback(double? value, int decimals, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.Percent(value, decimals));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(double.NaN, "—")]
    [InlineData(double.PositiveInfinity, "—")]
    [InlineData(64.4, "64°C")]
    [InlineData(64.6, "65°C")]
    [InlineData(0.0, "0°C")]
    public void Temperature_FormatsRoundedCelsiusOrUnavailable(double? tempC, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.Temperature(tempC));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(double.NaN, "—")]
    [InlineData(double.NegativeInfinity, "—")]
    [InlineData(0.0, "0.0 W")]
    [InlineData(15.24, "15.2 W")]
    [InlineData(-12.5, "-12.5 W")]
    public void Watts_FormatsOneDecimalOrUnavailable(double? watts, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.Watts(watts));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(double.NaN, "—")]
    [InlineData(double.PositiveInfinity, "—")]
    [InlineData(0.0, "—")]
    [InlineData(-100.0, "—")]
    [InlineData(850.4, "850 MHz")]
    [InlineData(999.0, "999 MHz")]
    [InlineData(1000.0, "1.00 GHz")]
    [InlineData(5125.0, "5.13 GHz")]
    public void FrequencyMHz_ScalesMHzAndGHzWithFallback(double? mhz, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.FrequencyMHz(mhz));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(-1L, "—")]
    [InlineData(0L, "0 B")]
    [InlineData(512L, "512 B")]
    [InlineData(1024L, "1 KB")]
    [InlineData(1024L * 1024L, "1.0 MB")]
    [InlineData(1536L * 1024L, "1.5 MB")]
    [InlineData(1024L * 1024L * 1024L, "1.00 GB")]
    [InlineData(2L * 1024L * 1024L * 1024L + 512L * 1024L * 1024L, "2.50 GB")]
    public void Bytes_ScalesBinaryUnitsWithFallback(long? bytes, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.Bytes(bytes));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(double.NaN, "—")]
    [InlineData(-1.0, "—")]
    [InlineData(512.0, "512 MB")]
    [InlineData(1024.0, "1.0 GB")]
    [InlineData(8192.0, "8.0 GB")]
    public void Megabytes_ScalesMbAndGbWithFallback(double? mb, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.Megabytes(mb));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(double.NaN, "—")]
    [InlineData(double.PositiveInfinity, "—")]
    [InlineData(-1.0, "—")]
    [InlineData(0.0, "0 B/s")]
    [InlineData(1024.0, "1 KB/s")]
    [InlineData(5.5 * 1024.0 * 1024.0, "5.5 MB/s")]
    [InlineData(2.25 * 1024.0 * 1024.0 * 1024.0, "2.25 GB/s")]
    public void BytesPerSec_ScalesBinaryThroughputWithFallback(double? bps, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.BytesPerSec(bps));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(double.NaN, "—")]
    [InlineData(double.NegativeInfinity, "—")]
    [InlineData(-10.0, "—")]
    [InlineData(0.0, "0 bps")]
    [InlineData(100.0, "800 bps")]
    [InlineData(125.0, "1 Kbps")]
    [InlineData(125_000.0, "1.0 Mbps")]
    [InlineData(125_000_000.0, "1.00 Gbps")]
    public void NetworkRate_ScalesBitsPerSecWithFallback(double? bytesPerSec, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.NetworkRate(bytesPerSec));
    }

    [Theory]
    [InlineData(null, "—")]
    [InlineData(double.NaN, "—")]
    [InlineData(-1.0, "—")]
    [InlineData(0.0, "0 RPM")]
    [InlineData(1250.4, "1,250 RPM")]
    public void Rpm_FormatsRoundedWithThousandsSeparator(double? rpm, string expected)
    {
        Assert.Equal(expected, TelemetryFormatter.Rpm(rpm));
    }

    [Fact]
    public void Uptime_FormatsDaysHoursMinutesSecondsAndRejectsInvalid()
    {
        Assert.Equal(TelemetryFormatter.Unavailable, TelemetryFormatter.Uptime(null));
        Assert.Equal(TelemetryFormatter.Unavailable, TelemetryFormatter.Uptime(TimeSpan.FromSeconds(-1)));
        Assert.Equal("00:00:00", TelemetryFormatter.Uptime(TimeSpan.Zero));
        Assert.Equal("04:05:09", TelemetryFormatter.Uptime(new TimeSpan(4, 5, 9)));
        Assert.Equal("3d 02:07:15", TelemetryFormatter.Uptime(new TimeSpan(3, 2, 7, 15)));
    }
}
