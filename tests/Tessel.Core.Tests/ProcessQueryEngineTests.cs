using Tessel.Core;

namespace Tessel.Core.Tests;

/// <summary>
/// Unit tests for <see cref="ProcessQueryEngine"/> filtering, sorting, and Alt+Left/Right column cycling.
/// </summary>
public sealed class ProcessQueryEngineTests
{
    private static ProcessMetricsSnapshot Proc(
        int pid,
        string name,
        double cpu = 0,
        long workingSet = 1000,
        double disk = 0,
        double? gpu = null) =>
        new(
            Pid: pid,
            ParentPid: 4,
            Name: name,
            CpuPercent: cpu,
            WorkingSetBytes: workingSet,
            PrivateBytes: workingSet / 2,
            DiskBytesPerSec: disk,
            GpuPercent: gpu,
            ThreadCount: 4,
            HandleCount: 100,
            Uptime: TimeSpan.FromMinutes(10));

    [Fact]
    public void CycleSort_ForwardAndBackward_WrapsAcrossAllSixColumns()
    {
        ProcessSortColumn[] expectedForward =
        [
            ProcessSortColumn.Cpu,
            ProcessSortColumn.Memory,
            ProcessSortColumn.Gpu,
            ProcessSortColumn.Disk,
            ProcessSortColumn.Pid,
            ProcessSortColumn.Name
        ];

        ProcessSortColumn cursor = ProcessSortColumn.Name;
        foreach (ProcessSortColumn next in expectedForward)
        {
            cursor = ProcessQueryEngine.CycleSort(cursor, +1);
            Assert.Equal(next, cursor);
        }

        // Backward from Name wraps to Pid, then steps back to Name
        ProcessSortColumn[] expectedBackward =
        [
            ProcessSortColumn.Pid,
            ProcessSortColumn.Disk,
            ProcessSortColumn.Gpu,
            ProcessSortColumn.Memory,
            ProcessSortColumn.Cpu,
            ProcessSortColumn.Name
        ];

        foreach (ProcessSortColumn prev in expectedBackward)
        {
            cursor = ProcessQueryEngine.CycleSort(cursor, -1);
            Assert.Equal(prev, cursor);
        }

        // Unknown enum falls back to Name (index 0) before stepping
        Assert.Equal(ProcessSortColumn.Cpu, ProcessQueryEngine.CycleSort((ProcessSortColumn)999, +1));
    }

    [Theory]
    [InlineData(ProcessSortColumn.Name, false, "NAME")]
    [InlineData(ProcessSortColumn.Cpu, true, "CPU")]
    [InlineData(ProcessSortColumn.Memory, true, "MEM")]
    [InlineData(ProcessSortColumn.Gpu, true, "GPU")]
    [InlineData(ProcessSortColumn.Disk, true, "DISK")]
    [InlineData(ProcessSortColumn.Pid, false, "PID")]
    public void SortColumnMetadata_ReturnsExpectedDirectionAndLabel(
        ProcessSortColumn column,
        bool expectedDescending,
        string expectedLabel)
    {
        Assert.Equal(expectedDescending, ProcessQueryEngine.IsDescendingByDefault(column));
        Assert.Equal(expectedLabel, ProcessQueryEngine.ColumnLabel(column));
    }

    [Fact]
    public void FilterAndSort_NameAscendingDefault_UsesCaseInsensitiveNameAndPidTieBreaker()
    {
        ProcessMetricsSnapshot[] processes =
        [
            Proc(300, "zeta"),
            Proc(200, "alpha"),
            Proc(100, "Alpha"),
            Proc(150, "beta")
        ];

        IReadOnlyList<ProcessMetricsSnapshot> result =
            ProcessQueryEngine.FilterAndSort(processes, null, ProcessSortColumn.Name);

        Assert.Equal([100, 200, 150, 300], result.Select(p => p.Pid).ToArray());
    }

    [Fact]
    public void FilterAndSort_QueryMatchesNameOrPidAndTrimsWhitespace()
    {
        ProcessMetricsSnapshot[] processes =
        [
            Proc(1042, "chrome"),
            Proc(2048, "pwsh"),
            Proc(3042, "devenv"),
            Proc(4000, "My42App")
        ];

        IReadOnlyList<ProcessMetricsSnapshot> byName =
            ProcessQueryEngine.FilterAndSort(processes, "  PWSH ", ProcessSortColumn.Name);
        Assert.Equal([2048], byName.Select(p => p.Pid).ToArray());

        IReadOnlyList<ProcessMetricsSnapshot> byPidOrName =
            ProcessQueryEngine.FilterAndSort(processes, "42", ProcessSortColumn.Name);
        Assert.Equal([1042, 3042, 4000], byPidOrName.Select(p => p.Pid).ToArray());
    }

    [Fact]
    public void FilterAndSort_CpuMemoryDiskAndPid_EnforcesDeterministicTieBreakers()
    {
        ProcessMetricsSnapshot[] processes =
        [
            Proc(30, "worker", cpu: 25.0, workingSet: 2000, disk: 500),
            Proc(10, "worker", cpu: 25.0, workingSet: 2000, disk: 500),
            Proc(20, "alpha", cpu: 25.0, workingSet: 4000, disk: 500),
            Proc(40, "highcpu", cpu: 80.0, workingSet: 1000, disk: 9000)
        ];

        Assert.Equal(
            [40, 20, 10, 30],
            ProcessQueryEngine.FilterAndSort(processes, "", ProcessSortColumn.Cpu).Select(p => p.Pid).ToArray());

        Assert.Equal(
            [20, 10, 30, 40],
            ProcessQueryEngine.FilterAndSort(processes, "", ProcessSortColumn.Memory).Select(p => p.Pid).ToArray());

        Assert.Equal(
            [40, 20, 10, 30],
            ProcessQueryEngine.FilterAndSort(processes, "", ProcessSortColumn.Disk).Select(p => p.Pid).ToArray());

        Assert.Equal(
            [10, 20, 30, 40],
            ProcessQueryEngine.FilterAndSort(processes, "", ProcessSortColumn.Pid).Select(p => p.Pid).ToArray());
    }

    [Fact]
    public void FilterAndSort_Gpu_RanksNullBelowZeroAndBreaksTiesByCpuThenNameThenPid()
    {
        ProcessMetricsSnapshot[] processes =
        [
            Proc(10, "null-high-cpu", cpu: 90.0, gpu: null),
            Proc(20, "zero-gpu", cpu: 5.0, gpu: 0.0),
            Proc(30, "gpu-tie-b", cpu: 10.0, gpu: 40.0),
            Proc(40, "gpu-tie-a", cpu: 10.0, gpu: 40.0),
            Proc(50, "gpu-tie-higher-cpu", cpu: 25.0, gpu: 40.0),
            Proc(60, "null-low-cpu", cpu: 2.0, gpu: null)
        ];

        IReadOnlyList<ProcessMetricsSnapshot> result =
            ProcessQueryEngine.FilterAndSort(processes, null, ProcessSortColumn.Gpu);

        Assert.Equal([50, 40, 30, 20, 10, 60], result.Select(p => p.Pid).ToArray());
    }

    [Fact]
    public void FilterAndSort_ExcludesSystemIdleProcessWhileKeepingSystemPid4AndNormalProcesses()
    {
        ProcessMetricsSnapshot[] processes =
        [
            Proc(0, "System Idle Process", cpu: 96.5, workingSet: 8192),
            Proc(-1, "invalid-pid", cpu: 10.0),
            Proc(999, "  system idle process ", cpu: 50.0),
            Proc(4, "System", cpu: 1.2, workingSet: 256_000),
            Proc(1, "systemd", cpu: 0.3, workingSet: 12_000_000),
            Proc(1024, "chrome", cpu: 14.0, workingSet: 400_000_000)
        ];

        Assert.True(ProcessQueryEngine.IsSystemIdleProcess(processes[0]));
        Assert.True(ProcessQueryEngine.IsSystemIdleProcess(processes[1]));
        Assert.True(ProcessQueryEngine.IsSystemIdleProcess(processes[2]));
        Assert.False(ProcessQueryEngine.IsSystemIdleProcess(processes[3]));
        Assert.False(ProcessQueryEngine.IsSystemIdleProcess(processes[4]));
        Assert.False(ProcessQueryEngine.IsSystemIdleProcess(processes[5]));

        Assert.Equal(
            [1024, 4, 1],
            ProcessQueryEngine.FilterAndSort(processes, null, ProcessSortColumn.Cpu).Select(p => p.Pid).ToArray());

        Assert.Equal(
            [1, 4, 1024],
            ProcessQueryEngine.FilterAndSort(processes, null, ProcessSortColumn.Pid).Select(p => p.Pid).ToArray());

        Assert.Empty(ProcessQueryEngine.FilterAndSort(processes, "idle", ProcessSortColumn.Name));
        Assert.Equal(
            [1024],
            ProcessQueryEngine.FilterAndSort(processes, "0", ProcessSortColumn.Pid).Select(p => p.Pid).ToArray());
    }
}
