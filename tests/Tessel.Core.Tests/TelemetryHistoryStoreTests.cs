using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="TelemetryHistoryStore"/> cadence continuity, null gap alignment,
/// physical/logical per-core retention, and concurrent thread safety.
/// </summary>
public sealed class TelemetryHistoryStoreTests
{
    private static SystemTelemetrySnapshot CreateSnapshot(
        double cpuPercent = 25.0,
        double? gpuPercent = 10.0,
        double memPercent = 50.0,
        double readBps = 1024.0,
        double writeBps = 2048.0,
        double downBps = 5000.0,
        double upBps = 1000.0,
        bool npuAvailable = false,
        double? npuPercent = null,
        IReadOnlyList<CoreSample>? logicalThreads = null,
        IReadOnlyList<CoreSample>? physicalCores = null,
        int physicalCoreCount = 2)
    {
        IReadOnlyList<CoreSample> threads = logicalThreads ??
        [
            new(0, "T0", 20.0, 3800.0, 55.0),
            new(1, "T1", 40.0, 4000.0, 60.0),
            new(2, "T2", 30.0, 3900.0, 58.0),
            new(3, "T3", 50.0, 4100.0, 62.0)
        ];

        return new SystemTelemetrySnapshot(
            TimestampUtc: DateTimeOffset.UtcNow,
            Uptime: TimeSpan.FromHours(1),
            ProcessCount: 100,
            ThreadCount: 1000,
            IsElevated: false,
            HasHardwareSensors: true,
            Cpu: new CpuTelemetry(
                "Test CPU",
                cpuPercent,
                4000.0,
                62.0,
                25.0,
                physicalCoreCount,
                threads.Count,
                threads,
                physicalCores ?? Array.Empty<CoreSample>()),
            Gpu: new GpuTelemetry("Test GPU", gpuPercent, 1500.0, 55.0, 60.0, 12.0, 512.0, 4096.0, 128.0),
            Memory: new MemoryTelemetry(16.0, 32.0, 16.0, 18.0, 40.0, 4.0, memPercent),
            Temperatures: Array.Empty<TemperatureReading>(),
            PowerCooling: new PowerCoolingTelemetry(
                25.0,
                12.0,
                37.0,
                Array.Empty<FanReading>(),
                new BatteryTelemetry(false, null, null, null, null)),
            Storage: new StorageTelemetry(readBps, writeBps, 5.0, Array.Empty<StorageDriveTelemetry>()),
            Network: new NetworkTelemetry("Ethernet", downBps, upBps, "1 Gbps", true),
            Npu: new NpuTelemetry(npuAvailable, npuAvailable ? "Test NPU" : null, npuPercent));
    }

    [Theory]
    [InlineData(500, 500, 120)]
    [InlineData(1000, 1000, 60)]
    [InlineData(2000, 2000, 30)]
    [InlineData(400, 500, 120)]
    [InlineData(1800, 2000, 30)]
    public void Constructor_NormalizesIntervalAndComputes60SecondCapacity(
        int requestedMs,
        int expectedIntervalMs,
        int expectedCapacity)
    {
        var store = new TelemetryHistoryStore(requestedMs);

        Assert.Equal(expectedIntervalMs, store.SamplingIntervalMs);
        Assert.Equal(expectedCapacity, store.Capacity);
    }

    [Fact]
    public void ResizeForInterval_AcrossCadences_Maintains60SecondCapacitiesAndNewestSamples()
    {
        var store = new TelemetryHistoryStore(500);
        Assert.Equal(120, store.Capacity);

        for (int i = 1; i <= 100; i++)
        {
            store.RecordSnapshot(CreateSnapshot(cpuPercent: i));
        }

        // 500ms (120) -> 1000ms (60): keeps newest 60 samples (41..100)
        store.ResizeForInterval(1000);
        Assert.Equal(1000, store.SamplingIntervalMs);
        Assert.Equal(60, store.Capacity);
        double?[] after1s = store.GetCpuHistory();
        Assert.Equal(60, after1s.Length);
        Assert.Equal(41.0, after1s[0]);
        Assert.Equal(100.0, after1s[^1]);

        // 1000ms (60) -> 2000ms (30): keeps newest 30 samples (71..100)
        store.ResizeForInterval(2000);
        Assert.Equal(2000, store.SamplingIntervalMs);
        Assert.Equal(30, store.Capacity);
        double?[] after2s = store.GetCpuHistory();
        Assert.Equal(30, after2s.Length);
        Assert.Equal(71.0, after2s[0]);
        Assert.Equal(100.0, after2s[^1]);

        // Verify per-core buffers were also resized
        Assert.Equal(30, store.GetPhysicalCoreHistory(0).Length);
        Assert.Equal(30, store.GetLogicalCoreHistory(0).Length);

        // 2000ms (30) -> 500ms (120): preserves existing 30 samples and expands capacity
        store.ResizeForInterval(500);
        Assert.Equal(500, store.SamplingIntervalMs);
        Assert.Equal(120, store.Capacity);
        Assert.Equal(30, store.GetCpuHistory().Length);

        // Calling with equivalent interval is a safe no-op
        store.ResizeForInterval(600);
        Assert.Equal(500, store.SamplingIntervalMs);
        Assert.Equal(120, store.Capacity);
    }

    [Fact]
    public void RecordSnapshot_PreservesNullGapsAndSanitizesInvalidValues()
    {
        var store = new TelemetryHistoryStore(1000);

        store.RecordSnapshot(CreateSnapshot(
            cpuPercent: 120.0,
            gpuPercent: null,
            memPercent: -5.0,
            readBps: -10.0,
            writeBps: double.NaN,
            downBps: double.PositiveInfinity,
            upBps: 256.0,
            npuAvailable: false,
            npuPercent: 45.0)); // Npu unavailable => must store null

        store.RecordSnapshot(CreateSnapshot(
            cpuPercent: double.NaN,
            gpuPercent: 55.0,
            memPercent: 65.0,
            readBps: 4096.0,
            writeBps: 8192.0,
            downBps: 1024.0,
            upBps: 512.0,
            npuAvailable: true,
            npuPercent: 33.0));

        Assert.Equal(new double?[] { 100.0, null }, store.GetCpuHistory());
        Assert.Equal(new double?[] { null, 55.0 }, store.GetGpuHistory());
        Assert.Equal(new double?[] { 0.0, 65.0 }, store.GetMemoryHistory());
        Assert.Equal(new double?[] { null, 4096.0 }, store.GetStorageReadHistory());
        Assert.Equal(new double?[] { null, 8192.0 }, store.GetStorageWriteHistory());
        Assert.Equal(new double?[] { null, 1024.0 }, store.GetNetworkDownloadHistory());
        Assert.Equal(new double?[] { 256.0, 512.0 }, store.GetNetworkUploadHistory());
        Assert.Equal(new double?[] { null, 33.0 }, store.GetNpuHistory());
    }

    [Fact]
    public void RecordSnapshot_RetainsPhysicalAndLogicalCoreSeriesAndMaintainsAlignmentOnOmittedCores()
    {
        var store = new TelemetryHistoryStore(1000);

        // Tick 1: 4 logical threads, physical cores derived via CoreAggregator (20,40 -> 30; 30,50 -> 40)
        store.RecordSnapshot(CreateSnapshot());

        // Tick 2: thread 3 omitted, explicit physical core 0 only
        store.RecordSnapshot(CreateSnapshot(
            logicalThreads:
            [
                new(0, "T0", 10.0, 3800.0, 55.0),
                new(1, "T1", 20.0, 3800.0, 55.0),
                new(2, "T2", 30.0, 3800.0, 55.0)
            ],
            physicalCores:
            [
                new(0, "C0", 15.0, 3800.0, 55.0)
            ]));

        Assert.Equal(new double?[] { 30.0, 15.0 }, store.GetCoreHistory(CoreDisplayMode.Physical, 0));
        Assert.Equal(new double?[] { 40.0, null }, store.GetCoreHistory(CoreDisplayMode.Physical, 1));
        Assert.Equal(new double?[] { 50.0, null }, store.GetCoreHistory(CoreDisplayMode.Logical, 3));
        Assert.Empty(store.GetPhysicalCoreHistory(99));

        IReadOnlyDictionary<int, double?[]> allPhysical = store.GetAllPhysicalCoreHistories();
        IReadOnlyDictionary<int, double?[]> allLogical = store.GetAllLogicalCoreHistories();
        Assert.Equal(2, allPhysical.Count);
        Assert.Equal(4, allLogical.Count);

        // Snapshot arrays are isolated copies
        double?[] cpuCopy = store.GetCpuHistory();
        cpuCopy[0] = -999.0;
        Assert.Equal(25.0, store.GetCpuHistory()[0]);
    }

    [Fact]
    public void Clear_EmptiesAllAggregateAndCoreSeries()
    {
        var store = new TelemetryHistoryStore(1000);
        store.RecordSnapshot(CreateSnapshot());
        store.Clear();

        Assert.Empty(store.GetCpuHistory());
        Assert.Empty(store.GetGpuHistory());
        Assert.Empty(store.GetMemoryHistory());
        Assert.Empty(store.GetStorageReadHistory());
        Assert.Empty(store.GetStorageWriteHistory());
        Assert.Empty(store.GetNetworkDownloadHistory());
        Assert.Empty(store.GetNetworkUploadHistory());
        Assert.Empty(store.GetNpuHistory());
        Assert.Empty(store.GetPhysicalCoreHistory(0));
        Assert.Empty(store.GetLogicalCoreHistory(0));
    }

    [Fact]
    public async Task ConcurrentReadWriteAndResize_DoesNotThrowOrCorruptSnapshots()
    {
        var store = new TelemetryHistoryStore(1000);
        // Prime initial snapshot so core series dictionaries are populated before readers start
        store.RecordSnapshot(CreateSnapshot());
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));

        Task writer = Task.Run(() =>
        {
            int tick = 0;
            int[] cadences = [500, 1000, 2000];
            while (!cts.IsCancellationRequested)
            {
                store.RecordSnapshot(CreateSnapshot(
                    cpuPercent: tick % 101,
                    gpuPercent: tick % 2 == 0 ? tick % 100 : null,
                    npuAvailable: tick % 3 == 0,
                    npuPercent: tick % 3 == 0 ? 50.0 : null));

                if (tick % 10 == 0)
                {
                    store.ResizeForInterval(cadences[(tick / 10) % cadences.Length]);
                }

                tick++;
            }
        });

        Task[] readers = Enumerable.Range(0, 3).Select(_readerIdx => Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                int capacity = store.Capacity;
                double?[] cpu = store.GetCpuHistory();
                double?[] gpu = store.GetGpuHistory();
                double?[] npu = store.GetNpuHistory();
                IReadOnlyDictionary<int, double?[]> physical = store.GetAllPhysicalCoreHistories();
                IReadOnlyDictionary<int, double?[]> logical = store.GetAllLogicalCoreHistories();

                Assert.InRange(capacity, 30, 120);
                Assert.True(cpu.Length <= 120);
                Assert.True(gpu.Length <= 120);
                Assert.True(npu.Length <= 120);
                Assert.Equal(2, physical.Count);
                Assert.Equal(4, logical.Count);
            }
        })).ToArray();

        await Task.WhenAll(readers.Prepend(writer));
        Assert.True(store.GetCpuHistory().Length > 0);
    }
}
