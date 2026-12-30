namespace Tessel.Core;

/// <summary>
/// Thread-safe 60-second rolling telemetry history store for aggregate and per-core sparklines.
/// Returns immutable array snapshots so background sampling and WPF rendering never race on ring buffers.
/// </summary>
public sealed class TelemetryHistoryStore
{
    private readonly object _sync = new();
    private int _samplingIntervalMs;
    private int _historyWindowSeconds;
    private int _capacity;

    private readonly RingBuffer<double?> _cpuPercent;
    private readonly RingBuffer<double?> _gpuPercent;
    private readonly RingBuffer<double?> _memoryPercent;
    private readonly RingBuffer<double?> _storageReadBytesPerSec;
    private readonly RingBuffer<double?> _storageWriteBytesPerSec;
    private readonly RingBuffer<double?> _networkDownloadBytesPerSec;
    private readonly RingBuffer<double?> _networkUploadBytesPerSec;
    private readonly RingBuffer<double?> _npuPercent;

    private readonly Dictionary<int, RingBuffer<double?>> _logicalThreadSeries = new();
    private readonly Dictionary<int, RingBuffer<double?>> _physicalCoreSeries = new();

    public TelemetryHistoryStore(
        int samplingIntervalMs = AppSettings.DefaultIntervalMs,
        int historyWindowSeconds = AppSettings.DefaultHistoryWindowSeconds)
    {
        _samplingIntervalMs = AppSettings.NormalizeSamplingIntervalMs(samplingIntervalMs);
        _historyWindowSeconds = AppSettings.NormalizeHistoryWindowSeconds(historyWindowSeconds);
        _capacity = ComputeCapacity(_historyWindowSeconds, _samplingIntervalMs);

        _cpuPercent = new RingBuffer<double?>(_capacity);
        _gpuPercent = new RingBuffer<double?>(_capacity);
        _memoryPercent = new RingBuffer<double?>(_capacity);
        _storageReadBytesPerSec = new RingBuffer<double?>(_capacity);
        _storageWriteBytesPerSec = new RingBuffer<double?>(_capacity);
        _networkDownloadBytesPerSec = new RingBuffer<double?>(_capacity);
        _networkUploadBytesPerSec = new RingBuffer<double?>(_capacity);
        _npuPercent = new RingBuffer<double?>(_capacity);
    }

    /// <summary>
    /// Normalized sampling interval in milliseconds currently governing the rolling window capacity.
    /// </summary>
    public int SamplingIntervalMs
    {
        get
        {
            lock (_sync)
            {
                return _samplingIntervalMs;
            }
        }
    }

    /// <summary>
    /// Normalized wall-clock history window duration in seconds (30, 60, 120, or 300).
    /// </summary>
    public int HistoryWindowSeconds
    {
        get
        {
            lock (_sync)
            {
                return _historyWindowSeconds;
            }
        }
    }

    /// <summary>
    /// Maximum number of samples retained in each rolling 60-second series.
    /// </summary>
    public int Capacity
    {
        get
        {
            lock (_sync)
            {
                return _capacity;
            }
        }
    }

    /// <summary>
    /// Atomically records a telemetry snapshot across all aggregate, optional, logical-thread, and physical-core series.
    /// Unavailable metrics append <see langword="null"/> to preserve 60-second time alignment.
    /// </summary>
    public void RecordSnapshot(SystemTelemetrySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // Compute physical cores outside the lock if the snapshot did not already supply them
        IReadOnlyList<CoreSample> logicalThreads = snapshot.Cpu.LogicalThreads ?? Array.Empty<CoreSample>();
        IReadOnlyList<CoreSample> physicalCores = snapshot.Cpu.PhysicalCores is { Count: > 0 } existingPhysical
            ? existingPhysical
            : CoreAggregator.AggregatePhysicalCores(logicalThreads, snapshot.Cpu.PhysicalCoreCount);

        lock (_sync)
        {
            _cpuPercent.Add(SanitizePercent(snapshot.Cpu.TotalLoadPercent));
            _gpuPercent.Add(SanitizePercent(snapshot.Gpu.UtilizationPercent));
            _memoryPercent.Add(SanitizePercent(snapshot.Memory.UsedPercent));
            _storageReadBytesPerSec.Add(SanitizeNonNegative(snapshot.Storage.TotalReadBytesPerSec));
            _storageWriteBytesPerSec.Add(SanitizeNonNegative(snapshot.Storage.TotalWriteBytesPerSec));
            _networkDownloadBytesPerSec.Add(SanitizeNonNegative(snapshot.Network.DownloadBytesPerSec));
            _networkUploadBytesPerSec.Add(SanitizeNonNegative(snapshot.Network.UploadBytesPerSec));
            _npuPercent.Add(snapshot.Npu.IsAvailable ? SanitizePercent(snapshot.Npu.UtilizationPercent) : null);

            RecordCoreSeries(_logicalThreadSeries, logicalThreads, _capacity);
            RecordCoreSeries(_physicalCoreSeries, physicalCores, _capacity);
        }
    }

    /// <summary>
    /// Resizes all rolling buffers to maintain the active wall-clock history window at the specified cadence,
    /// preserving the newest samples up to the new capacity.
    /// </summary>
    public void ResizeForInterval(int samplingIntervalMs)
    {
        lock (_sync)
        {
            ResizeLocked(_historyWindowSeconds, samplingIntervalMs);
        }
    }

    /// <summary>
    /// Resizes all rolling buffers for a new wall-clock history window duration and sampling cadence,
    /// preserving the newest samples up to the new capacity.
    /// </summary>
    public void ResizeForWindow(int historyWindowSeconds, int samplingIntervalMs)
    {
        lock (_sync)
        {
            ResizeLocked(historyWindowSeconds, samplingIntervalMs);
        }
    }

    private void ResizeLocked(int historyWindowSeconds, int samplingIntervalMs)
    {
        int normalizedWindow = AppSettings.NormalizeHistoryWindowSeconds(historyWindowSeconds);
        int normalizedInterval = AppSettings.NormalizeSamplingIntervalMs(samplingIntervalMs);
        int newCapacity = ComputeCapacity(normalizedWindow, normalizedInterval);

        _historyWindowSeconds = normalizedWindow;
        _samplingIntervalMs = normalizedInterval;
        if (newCapacity == _capacity)
        {
            return;
        }

        _capacity = newCapacity;

        _cpuPercent.Resize(newCapacity);
        _gpuPercent.Resize(newCapacity);
        _memoryPercent.Resize(newCapacity);
        _storageReadBytesPerSec.Resize(newCapacity);
        _storageWriteBytesPerSec.Resize(newCapacity);
        _networkDownloadBytesPerSec.Resize(newCapacity);
        _networkUploadBytesPerSec.Resize(newCapacity);
        _npuPercent.Resize(newCapacity);

        foreach (RingBuffer<double?> buffer in _logicalThreadSeries.Values)
        {
            buffer.Resize(newCapacity);
        }

        foreach (RingBuffer<double?> buffer in _physicalCoreSeries.Values)
        {
            buffer.Resize(newCapacity);
        }
    }

    /// <summary>
    /// Clears all buffered history samples across all series.
    /// </summary>
    public void Clear()
    {
        lock (_sync)
        {
            _cpuPercent.Clear();
            _gpuPercent.Clear();
            _memoryPercent.Clear();
            _storageReadBytesPerSec.Clear();
            _storageWriteBytesPerSec.Clear();
            _networkDownloadBytesPerSec.Clear();
            _networkUploadBytesPerSec.Clear();
            _npuPercent.Clear();

            foreach (RingBuffer<double?> buffer in _logicalThreadSeries.Values)
            {
                buffer.Clear();
            }

            foreach (RingBuffer<double?> buffer in _physicalCoreSeries.Values)
            {
                buffer.Clear();
            }
        }
    }

    public double?[] GetCpuHistory()
    {
        lock (_sync) { return _cpuPercent.ToArray(); }
    }

    public double?[] GetGpuHistory()
    {
        lock (_sync) { return _gpuPercent.ToArray(); }
    }

    public double?[] GetMemoryHistory()
    {
        lock (_sync) { return _memoryPercent.ToArray(); }
    }

    public double?[] GetStorageReadHistory()
    {
        lock (_sync) { return _storageReadBytesPerSec.ToArray(); }
    }

    public double?[] GetStorageWriteHistory()
    {
        lock (_sync) { return _storageWriteBytesPerSec.ToArray(); }
    }

    public double?[] GetNetworkDownloadHistory()
    {
        lock (_sync) { return _networkDownloadBytesPerSec.ToArray(); }
    }

    public double?[] GetNetworkUploadHistory()
    {
        lock (_sync) { return _networkUploadBytesPerSec.ToArray(); }
    }

    public double?[] GetNpuHistory()
    {
        lock (_sync) { return _npuPercent.ToArray(); }
    }

    public double?[] GetLogicalCoreHistory(int coreIndex)
    {
        lock (_sync)
        {
            return _logicalThreadSeries.TryGetValue(coreIndex, out RingBuffer<double?>? buffer)
                ? buffer.ToArray()
                : Array.Empty<double?>();
        }
    }

    public double?[] GetPhysicalCoreHistory(int coreIndex)
    {
        lock (_sync)
        {
            return _physicalCoreSeries.TryGetValue(coreIndex, out RingBuffer<double?>? buffer)
                ? buffer.ToArray()
                : Array.Empty<double?>();
        }
    }

    public double?[] GetCoreHistory(CoreDisplayMode mode, int coreIndex)
    {
        return mode == CoreDisplayMode.Physical
            ? GetPhysicalCoreHistory(coreIndex)
            : GetLogicalCoreHistory(coreIndex);
    }

    public IReadOnlyDictionary<int, double?[]> GetAllLogicalCoreHistories()
    {
        lock (_sync)
        {
            var result = new Dictionary<int, double?[]>(_logicalThreadSeries.Count);
            foreach ((int index, RingBuffer<double?> buffer) in _logicalThreadSeries)
            {
                result[index] = buffer.ToArray();
            }

            return result;
        }
    }

    public IReadOnlyDictionary<int, double?[]> GetAllPhysicalCoreHistories()
    {
        lock (_sync)
        {
            var result = new Dictionary<int, double?[]>(_physicalCoreSeries.Count);
            foreach ((int index, RingBuffer<double?> buffer) in _physicalCoreSeries)
            {
                result[index] = buffer.ToArray();
            }

            return result;
        }
    }

    private static int ComputeCapacity(int normalizedWindowSeconds, int normalizedIntervalMs)
    {
        return HistoryWindowCalculator.SampleCountForWindow(
            TimeSpan.FromSeconds(normalizedWindowSeconds),
            TimeSpan.FromMilliseconds(normalizedIntervalMs));
    }

    private static void RecordCoreSeries(
        Dictionary<int, RingBuffer<double?>> seriesMap,
        IReadOnlyList<CoreSample> samples,
        int capacity)
    {
        if (samples.Count == 0 && seriesMap.Count == 0)
        {
            return;
        }

        var updatedIndices = new HashSet<int>(samples.Count);

        for (int i = 0; i < samples.Count; i++)
        {
            CoreSample sample = samples[i];
            if (!updatedIndices.Add(sample.Index))
            {
                continue;
            }

            if (!seriesMap.TryGetValue(sample.Index, out RingBuffer<double?>? buffer))
            {
                buffer = new RingBuffer<double?>(capacity);
                seriesMap[sample.Index] = buffer;
            }

            buffer.Add(SanitizePercent(sample.LoadPercent));
        }

        // Keep time alignment for any previously seen core/thread omitted from this tick
        foreach ((int index, RingBuffer<double?> buffer) in seriesMap)
        {
            if (!updatedIndices.Contains(index))
            {
                buffer.Add(null);
            }
        }
    }

    private static double? SanitizePercent(double? value)
    {
        if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
        {
            return null;
        }

        return Math.Clamp(value.Value, 0.0, 100.0);
    }

    private static double? SanitizeNonNegative(double? value)
    {
        if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value) || value.Value < 0.0)
        {
            return null;
        }

        return value.Value;
    }
}
