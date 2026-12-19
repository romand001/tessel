namespace Tessel.Core;

/// <summary>
/// Fixed-capacity circular buffer for rolling telemetry history sparklines.
/// </summary>
public sealed class RingBuffer<T>
{
    private T[] _buffer;
    private int _head;
    private int _count;

    public RingBuffer(int capacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 1.");
        }

        _buffer = new T[capacity];
    }

    public int Capacity => _buffer.Length;

    public int Count => _count;

    /// <summary>
    /// Appends a new sample, overwriting the oldest sample when full.
    /// </summary>
    public void Add(T item)
    {
        _buffer[_head] = item;
        _head = (_head + 1) % _buffer.Length;

        if (_count < _buffer.Length)
        {
            _count++;
        }
    }

    /// <summary>
    /// Copies samples in chronological order (oldest first, newest last).
    /// </summary>
    public T[] ToArray()
    {
        if (_count == 0)
        {
            return Array.Empty<T>();
        }

        var result = new T[_count];
        int start = (_head - _count + _buffer.Length) % _buffer.Length;

        for (int i = 0; i < _count; i++)
        {
            result[i] = _buffer[(start + i) % _buffer.Length];
        }

        return result;
    }

    /// <summary>
    /// Resizes the rolling capacity while keeping the most recent samples intact.
    /// </summary>
    public void Resize(int newCapacity)
    {
        if (newCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(newCapacity), "Capacity must be at least 1.");
        }

        if (newCapacity == _buffer.Length)
        {
            return;
        }

        // Snapshot existing chronological values and keep only the newest slice that fits
        T[] existing = ToArray();
        int keepCount = Math.Min(existing.Length, newCapacity);
        int offset = existing.Length - keepCount;

        _buffer = new T[newCapacity];
        for (int i = 0; i < keepCount; i++)
        {
            _buffer[i] = existing[offset + i];
        }

        _count = keepCount;
        _head = keepCount % newCapacity;
    }

    /// <summary>
    /// Clears all buffered samples without reallocating storage.
    /// </summary>
    public void Clear()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        _head = 0;
        _count = 0;
    }
}

/// <summary>
/// Computes rolling buffer capacity for a fixed wall-clock history window.
/// </summary>
public static class HistoryWindowCalculator
{
    public static readonly TimeSpan DefaultHistoryWindow = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Returns the number of samples required to cover the requested history window at the given cadence.
    /// </summary>
    public static int SampleCountForWindow(TimeSpan historyWindow, TimeSpan samplingInterval)
    {
        if (samplingInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(samplingInterval), "Interval must be positive.");
        }

        int count = (int)Math.Ceiling(historyWindow.TotalMilliseconds / samplingInterval.TotalMilliseconds);
        return Math.Max(2, count);
    }
}
