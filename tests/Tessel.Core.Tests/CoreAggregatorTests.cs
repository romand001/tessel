using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="CoreAggregator"/> physical core grouping across non-SMT, SMT, and hybrid layouts.
/// </summary>
public sealed class CoreAggregatorTests
{
    [Fact]
    public void AggregatePhysicalCores_EmptyInput_ReturnsEmpty()
    {
        IReadOnlyList<CoreSample> result = CoreAggregator.AggregatePhysicalCores([], 12);
        Assert.Empty(result);
    }

    [Fact]
    public void AggregatePhysicalCores_OneToOneNonSmt_MapsDirectlyWithOverrides()
    {
        CoreSample[] threads =
        [
            new(0, "T0", 25.0, 3800.0, 55.0),
            new(1, "T1", 50.0, 4000.0, 60.0),
            new(2, "T2", 75.0, 4200.0, 65.0),
            new(3, "T3", 90.0, 4400.0, 70.0)
        ];

        double?[] overrideClocks = [3900.0, null];
        double?[] overrideTemps = [null, 62.5];

        IReadOnlyList<CoreSample> cores = CoreAggregator.AggregatePhysicalCores(
            threads,
            physicalCoreCount: 4,
            physicalCoreClocksMHz: overrideClocks,
            physicalCoreTempsC: overrideTemps);

        Assert.Equal(4, cores.Count);
        Assert.Equal(new CoreSample(0, "C0", 25.0, 3900.0, 55.0), cores[0]);
        Assert.Equal(new CoreSample(1, "C1", 50.0, 4000.0, 62.5), cores[1]);
        Assert.Equal(new CoreSample(2, "C2", 75.0, 4200.0, 65.0), cores[2]);
        Assert.Equal(new CoreSample(3, "C3", 90.0, 4400.0, 70.0), cores[3]);
    }

    [Fact]
    public void AggregatePhysicalCores_NonPositivePhysicalCount_DefaultsToThreadCount()
    {
        CoreSample[] threads =
        [
            new(0, "T0", 12.0, 3000.0, 45.0),
            new(1, "T1", 34.0, 3100.0, 48.0)
        ];

        IReadOnlyList<CoreSample> cores = CoreAggregator.AggregatePhysicalCores(threads, physicalCoreCount: 0);

        Assert.Equal(2, cores.Count);
        Assert.Equal("C0", cores[0].Label);
        Assert.Equal("C1", cores[1].Label);
    }

    [Fact]
    public void AggregatePhysicalCores_TwelveCoreTwentyFourThreadSmt_AveragesLoadClockAndTakesPeakTemp()
    {
        var threads = new CoreSample[24];
        for (int i = 0; i < 24; i++)
        {
            int pair = i / 2;
            bool isSecondSibling = i % 2 == 1;
            double load = isSecondSibling ? 60.0 + pair : 20.0 + pair;
            double? clock = isSecondSibling ? 4200.0 : 3800.0;
            double? temp = isSecondSibling ? 72.0 + pair : 65.0 + pair;
            threads[i] = new CoreSample(i, $"T{i}", load, clock, temp);
        }

        IReadOnlyList<CoreSample> cores = CoreAggregator.AggregatePhysicalCores(threads, physicalCoreCount: 12);

        Assert.Equal(12, cores.Count);
        for (int c = 0; c < 12; c++)
        {
            Assert.Equal(c, cores[c].Index);
            Assert.Equal($"C{c}", cores[c].Label);
            Assert.Equal(40.0 + c, cores[c].LoadPercent, precision: 6);
            Assert.Equal(4000.0, cores[c].ClockMHz);
            Assert.Equal(72.0 + c, cores[c].TemperatureC);
        }
    }

    [Fact]
    public void AggregatePhysicalCores_HybridUnevenThreads_DistributesRemainderAcrossFirstCores()
    {
        // 7 logical threads across 3 physical cores -> group sizes: 3, 2, 2
        CoreSample[] threads =
        [
            new(0, "T0", 30.0, 4000.0, 60.0),
            new(1, "T1", 60.0, 4200.0, 75.0),
            new(2, "T2", 90.0, 0.0, null),       // zero clock and null temp ignored
            new(3, "T3", 20.0, null, null),
            new(4, "T4", 40.0, null, null),
            new(5, "T5", 150.0, 3500.0, 50.0),   // >100 load clamped after averaging
            new(6, "T6", 150.0, 3700.0, 52.0)
        ];

        IReadOnlyList<CoreSample> cores = CoreAggregator.AggregatePhysicalCores(threads, physicalCoreCount: 3);

        Assert.Equal(3, cores.Count);

        // Core 0: threads 0,1,2 -> avg load 60, avg clock (4000+4200)/2 = 4100, peak temp 75
        Assert.Equal("C0", cores[0].Label);
        Assert.Equal(60.0, cores[0].LoadPercent, precision: 6);
        Assert.Equal(4100.0, cores[0].ClockMHz);
        Assert.Equal(75.0, cores[0].TemperatureC);

        // Core 1: threads 3,4 -> avg load 30, clock null, temp null
        Assert.Equal("C1", cores[1].Label);
        Assert.Equal(30.0, cores[1].LoadPercent, precision: 6);
        Assert.Null(cores[1].ClockMHz);
        Assert.Null(cores[1].TemperatureC);

        // Core 2: threads 5,6 -> clamped load 100, avg clock 3600, peak temp 52
        Assert.Equal("C2", cores[2].Label);
        Assert.Equal(100.0, cores[2].LoadPercent, precision: 6);
        Assert.Equal(3600.0, cores[2].ClockMHz);
        Assert.Equal(52.0, cores[2].TemperatureC);
    }

    [Fact]
    public void AggregatePhysicalCores_GroupedPathWithExplicitOverrides_PrefersNonNullOverrides()
    {
        CoreSample[] threads =
        [
            new(0, "T0", 10.0, 3000.0, 50.0),
            new(1, "T1", 30.0, 3200.0, 55.0),
            new(2, "T2", 40.0, 3400.0, 60.0),
            new(3, "T3", 60.0, 3600.0, 64.0)
        ];

        IReadOnlyList<CoreSample> cores = CoreAggregator.AggregatePhysicalCores(
            threads,
            physicalCoreCount: 2,
            physicalCoreClocksMHz: [4500.0, null],
            physicalCoreTempsC: [null, 77.0]);

        Assert.Equal(2, cores.Count);
        Assert.Equal(4500.0, cores[0].ClockMHz);
        Assert.Equal(55.0, cores[0].TemperatureC);
        Assert.Equal(3500.0, cores[1].ClockMHz);
        Assert.Equal(77.0, cores[1].TemperatureC);
    }
}
