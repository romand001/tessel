using Tessel.Core;
using Xunit;

namespace Tessel.Core.Tests;

public sealed class ApuTelemetryHelpersTests
{
    [Theory]
    [InlineData("AMD Radeon(TM) 890M Graphics", true)]
    [InlineData("AMD Radeon 780M Graphics", true)]
    [InlineData("AMD Radeon 680M", true)]
    [InlineData("AMD Radeon(TM) Graphics", true)]
    [InlineData("AMD Radeon Vega 8 Graphics", true)]
    [InlineData("Intel(R) UHD Graphics 770", true)]
    [InlineData("Intel(R) Iris(R) Xe Graphics", true)]
    [InlineData("Intel(R) Arc(TM) Graphics", true)]
    [InlineData("NVIDIA GeForce RTX 4090", false)]
    [InlineData("NVIDIA GeForce GTX 1080 Ti", false)]
    [InlineData("AMD Radeon RX 7900 XTX", false)]
    [InlineData("AMD Radeon RX 6700 XT", false)]
    [InlineData("AMD Radeon Vega RX 64", false)]
    [InlineData("AMD Radeon RX Vega 56", false)]
    [InlineData("AMD Radeon Graphics RX 7600", false)]
    [InlineData("AMD Radeon Pro W7900", false)]
    [InlineData("AMD Radeon(TM) Pro W7900", false)]
    [InlineData("Intel Arc A770 Graphics", false)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", false)]
    [InlineData("Intel(R) Graphics - Arc A770", false)]
    [InlineData("Intel(R) Graphics (Arc B580)", false)]
    [InlineData("Intel Arc B580", false)]
    [InlineData("GPU", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IntegratedGpuClassifier_DistinguishesIntegratedApusFromDiscreteGpus(string? gpuName, bool expected)
    {
        Assert.Equal(expected, IntegratedGpuClassifier.IsLikelyIntegratedGpu(gpuName));
    }

    [Fact]
    public void TelemetryFormatter_GpuPower_FormatsRealWattsSharedApuAndUnavailable()
    {
        Assert.Equal("42.3 W", TelemetryFormatter.GpuPower(42.34, isSharedPackagePower: false, compact: false));
        Assert.Equal("42.3 W", TelemetryFormatter.GpuPower(42.34, isSharedPackagePower: true, compact: true));
        Assert.Equal("Shared (APU)", TelemetryFormatter.GpuPower(null, isSharedPackagePower: true, compact: false));
        Assert.Equal("APU", TelemetryFormatter.GpuPower(null, isSharedPackagePower: true, compact: true));
        Assert.Equal("Shared (APU)", TelemetryFormatter.GpuPower(double.NaN, isSharedPackagePower: true, compact: false));
        Assert.Equal("—", TelemetryFormatter.GpuPower(null, isSharedPackagePower: false, compact: false));
        Assert.Equal("—", TelemetryFormatter.GpuPower(null, isSharedPackagePower: false, compact: true));
    }

    [Fact]
    public void CoreTooltipFormatter_OmitsUnavailableTempAndShowsPerCorePower()
    {
        var amdCore = new CoreSample(0, "C0", 42.0, 4500.0, TemperatureC: null, PowerWatts: 2.4);

        string tooltip = CoreTooltipFormatter.Format(amdCore);

        Assert.Equal("C0  •  Load: 42%  •  Clock: 4.50 GHz  •  Power: 2.4 W", tooltip);
        Assert.DoesNotContain("Temp:", tooltip);
    }

    [Fact]
    public void CoreTooltipFormatter_IncludesTempWhenExposedAndOmitsZeroOrMissingPower()
    {
        var intelCore = new CoreSample(1, "C1", 65.0, 5100.0, TemperatureC: 64.2, PowerWatts: null);
        var zeroPowerCore = new CoreSample(2, "C2", 10.0, null, TemperatureC: null, PowerWatts: 0.0);
        var fullCore = new CoreSample(3, "C3", 88.0, 4900.0, TemperatureC: 71.0, PowerWatts: 4.1);

        Assert.Equal("C1  •  Load: 65%  •  Clock: 5.10 GHz  •  Temp: 64°C", CoreTooltipFormatter.Format(intelCore));
        Assert.Equal("C2  •  Load: 10%  •  Clock: —", CoreTooltipFormatter.Format(zeroPowerCore));
        Assert.Equal("C3  •  Load: 88%  •  Clock: 4.90 GHz  •  Temp: 71°C  •  Power: 4.1 W", CoreTooltipFormatter.Format(fullCore));
    }

    [Fact]
    public void CoreAggregator_PropagatesPhysicalCorePowerAndAveragesSiblingThreadsOnFallback()
    {
        // 4 logical threads mapped onto 2 physical cores (SMT 2x)
        var logical = new[]
        {
            new CoreSample(0, "T0", 20.0, 4000.0, null, PowerWatts: 2.0),
            new CoreSample(1, "T1", 40.0, 4000.0, null, PowerWatts: 2.0),
            new CoreSample(2, "T2", 60.0, 4200.0, null, PowerWatts: 3.4),
            new CoreSample(3, "T3", 80.0, 4200.0, null, PowerWatts: 3.4)
        };

        // Fallback averages sibling threads instead of double-counting (2.0 not 4.0)
        IReadOnlyList<CoreSample> fallbackCores = CoreAggregator.AggregatePhysicalCores(logical, physicalCoreCount: 2);
        Assert.Equal(2, fallbackCores.Count);
        Assert.Equal(2.0, fallbackCores[0].PowerWatts!.Value, precision: 2);
        Assert.Equal(3.4, fallbackCores[1].PowerWatts!.Value, precision: 2);

        // Explicit physical core power list takes precedence
        IReadOnlyList<CoreSample> overrideCores = CoreAggregator.AggregatePhysicalCores(
            logical,
            physicalCoreCount: 2,
            physicalCorePowersWatts: [1.7, 4.2]);
        Assert.Equal(1.7, overrideCores[0].PowerWatts!.Value, precision: 2);
        Assert.Equal(4.2, overrideCores[1].PowerWatts!.Value, precision: 2);
    }

    [Fact]
    public void CoreAggregator_NonSmtDirectPathPreservesPowerOverride()
    {
        var singleThreaded = new[]
        {
            new CoreSample(0, "T0", 30.0, 3800.0, 55.0, PowerWatts: 1.5),
            new CoreSample(1, "T1", 50.0, 3900.0, 58.0, PowerWatts: null)
        };

        IReadOnlyList<CoreSample> cores = CoreAggregator.AggregatePhysicalCores(
            singleThreaded,
            physicalCoreCount: 2,
            physicalCorePowersWatts: [null, 2.8]);

        Assert.Equal(1.5, cores[0].PowerWatts!.Value, precision: 2);
        Assert.Equal(2.8, cores[1].PowerWatts!.Value, precision: 2);
    }
}
