using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="RingBuffer{T}"/> and <see cref="HistoryWindowCalculator"/>.
/// </summary>
public sealed class RingBufferTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void Constructor_NonPositiveCapacity_ThrowsArgumentOutOfRange(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RingBuffer<double>(capacity));
    }

    [Fact]
    public void Add_WithinCapacity_PreservesChronologicalOrder()
    {
        var buffer = new RingBuffer<int>(5);
        buffer.Add(10);
        buffer.Add(20);
        buffer.Add(30);

        Assert.Equal(5, buffer.Capacity);
        Assert.Equal(3, buffer.Count);
        Assert.Equal([10, 20, 30], buffer.ToArray());
    }

    [Fact]
    public void Add_ExceedingCapacity_OverwritesOldestInFifoOrder()
    {
        var buffer = new RingBuffer<int>(3);
        for (int i = 1; i <= 7; i++)
        {
            buffer.Add(i);
        }

        Assert.Equal(3, buffer.Capacity);
        Assert.Equal(3, buffer.Count);
        Assert.Equal([5, 6, 7], buffer.ToArray());
    }

    [Fact]
    public void Resize_ShrinkAfterWrapAround_KeepsNewestSamples()
    {
        var buffer = new RingBuffer<int>(5);
        for (int i = 1; i <= 8; i++)
        {
            buffer.Add(i);
        }
        // Buffer holds [4, 5, 6, 7, 8]

        buffer.Resize(3);

        Assert.Equal(3, buffer.Capacity);
        Assert.Equal(3, buffer.Count);
        Assert.Equal([6, 7, 8], buffer.ToArray());
    }

    [Fact]
    public void Resize_GrowAfterWrapAround_KeepsExistingAndAllowsNewAdds()
    {
        var buffer = new RingBuffer<int>(3);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);
        buffer.Add(4);
        // Buffer holds [2, 3, 4]

        buffer.Resize(5);
        Assert.Equal(5, buffer.Capacity);
        Assert.Equal(3, buffer.Count);
        Assert.Equal([2, 3, 4], buffer.ToArray());

        buffer.Add(5);
        buffer.Add(6);
        buffer.Add(7);
        Assert.Equal(5, buffer.Count);
        Assert.Equal([3, 4, 5, 6, 7], buffer.ToArray());
    }

    [Fact]
    public void Resize_SameCapacityOrInvalid_HandlesNoOpAndThrows()
    {
        var buffer = new RingBuffer<int>(3);
        buffer.Add(10);
        buffer.Add(20);

        buffer.Resize(3);
        Assert.Equal([10, 20], buffer.ToArray());

        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Resize(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => buffer.Resize(-2));
    }

    [Fact]
    public void Clear_ResetsCountAndRetainsCapacity()
    {
        var buffer = new RingBuffer<int?>(4);
        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);

        buffer.Clear();

        Assert.Equal(4, buffer.Capacity);
        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.ToArray());

        buffer.Add(99);
        Assert.Equal([99], buffer.ToArray());
    }

    [Theory]
    [InlineData(500, 120)]
    [InlineData(1000, 60)]
    [InlineData(2000, 30)]
    public void SampleCountForWindow_60SecondsStandardCadences_ReturnsExpectedCount(int intervalMs, int expectedCount)
    {
        int count = HistoryWindowCalculator.SampleCountForWindow(
            HistoryWindowCalculator.DefaultHistoryWindow,
            TimeSpan.FromMilliseconds(intervalMs));

        Assert.Equal(expectedCount, count);
    }

    [Fact]
    public void SampleCountForWindow_RoundsUpAndEnforcesMinimumOfTwo()
    {
        // 10s / 3s = 3.33 -> ceiling 4
        Assert.Equal(4, HistoryWindowCalculator.SampleCountForWindow(
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(3)));

        // Window shorter than interval -> clamped to minimum 2
        Assert.Equal(2, HistoryWindowCalculator.SampleCountForWindow(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-500)]
    public void SampleCountForWindow_NonPositiveInterval_ThrowsArgumentOutOfRange(int intervalMs)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HistoryWindowCalculator.SampleCountForWindow(
                TimeSpan.FromSeconds(60),
                TimeSpan.FromMilliseconds(intervalMs)));
    }
}
