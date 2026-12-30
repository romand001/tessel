using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tessel.App.ViewModels;
using Tessel.App.Views;
using Tessel.Core;

namespace Tessel.App.Tests;

/// <summary>
/// Tests for the Ctrl+P Process Picker, read-only Process Detail modal transitions,
/// selection retention across live refreshes, EXITED freeze behavior, and absence of mutation actions.
/// </summary>
public sealed class ProcessModalWorkflowTests
{
    [Fact]
    public async Task PickerWorkflow_OpensFiltersCyclesAllSixSortColumnsAndPreservesSelection()
    {
        var currentProcesses = new List<ProcessMetricsSnapshot>
        {
            new(1024, 4, "chrome", 12.0, 400_000_000, 300_000_000, 10_000, 5.0, 24, 800, TimeSpan.FromMinutes(30)),
            new(2048, 4, "pwsh", 4.0, 150_000_000, 90_000_000, 2_000, null, 10, 350, TimeSpan.FromMinutes(10)),
            new(3072, 1024, "devenv", 45.0, 900_000_000, 750_000_000, 250_000, 2.0, 50, 1500, TimeSpan.FromHours(1))
        };

        var processProvider = new FakeProcessTelemetryProvider
        {
            ProcessesFactory = () => currentProcesses.ToList()
        };

        using var vm = new DashboardViewModel(
            new FakeTelemetryProvider(),
            processProvider,
            new InMemorySettingsStore(),
            autoStartPolling: false);

        // Open Process Picker (Ctrl+P)
        await vm.OpenProcessPickerAsync();
        Assert.True(vm.IsPickerOpen);
        Assert.False(vm.IsDetailOpen);
        Assert.Equal(ProcessSortColumn.Name, vm.ProcessPicker.SortColumn);
        Assert.Equal([1024, 3072, 2048], vm.ProcessPicker.FilteredProcesses.Select(p => p.Pid).ToArray());

        // Cycle Alt+Right across all 6 columns and back to Name
        ProcessSortColumn[] rightCycle =
        [
            ProcessSortColumn.Cpu,
            ProcessSortColumn.Memory,
            ProcessSortColumn.Gpu,
            ProcessSortColumn.Disk,
            ProcessSortColumn.Pid,
            ProcessSortColumn.Name
        ];

        foreach (ProcessSortColumn expected in rightCycle)
        {
            vm.ProcessPicker.CycleSortRight();
            Assert.Equal(expected, vm.ProcessPicker.SortColumn);
        }

        // Alt+Left wraps back to PID
        vm.ProcessPicker.CycleSortLeft();
        Assert.Equal(ProcessSortColumn.Pid, vm.ProcessPicker.SortColumn);

        // Sort by CPU descending and navigate selection with Up/Down
        vm.ProcessPicker.SetSortColumnCommand.Execute(ProcessSortColumn.Cpu);
        Assert.Equal([3072, 1024, 2048], vm.ProcessPicker.FilteredProcesses.Select(p => p.Pid).ToArray());

        // Reset selection to top row (3072) then move down to 1024 (chrome)
        vm.ProcessPicker.SelectedProcess = vm.ProcessPicker.FilteredProcesses[0];
        vm.ProcessPicker.MoveSelectionDown();
        Assert.Equal(1024, vm.ProcessPicker.SelectedPid);

        // Live refresh reorders chrome to first place (highest CPU); SelectedPid must stay 1024
        currentProcesses[0] = currentProcesses[0] with { CpuPercent = 88.0 };
        await vm.ProcessPicker.RefreshAsync();
        Assert.Equal([1024, 3072, 2048], vm.ProcessPicker.FilteredProcesses.Select(p => p.Pid).ToArray());
        Assert.Equal(1024, vm.ProcessPicker.SelectedPid);

        // Search filtering by query and clearing
        vm.ProcessPicker.SearchQuery = "2048";
        Assert.Single(vm.ProcessPicker.FilteredProcesses);
        Assert.Equal(2048, vm.ProcessPicker.SelectedPid);

        vm.ProcessPicker.SearchQuery = string.Empty;
        Assert.Equal(3, vm.ProcessPicker.FilteredProcesses.Count);
    }

    [Fact]
    public async Task PickerWorkflow_ExcludesSystemIdleProcessFromListAndTotalCount()
    {
        var processProvider = new FakeProcessTelemetryProvider
        {
            ProcessesFactory = () =>
            [
                new(0, null, "System Idle Process", 94.2, 8192, 0, 0, null, 16, 0, null),
                new(4, 0, "System", 0.8, 128_000, 0, 0, null, 120, 4000, TimeSpan.FromHours(5)),
                new(1024, 4, "chrome", 12.0, 400_000_000, 300_000_000, 10_000, 5.0, 24, 800, TimeSpan.FromMinutes(30))
            ]
        };

        using var vm = new DashboardViewModel(
            new FakeTelemetryProvider(),
            processProvider,
            new InMemorySettingsStore(),
            autoStartPolling: false);

        await vm.OpenProcessPickerAsync();

        Assert.Equal(2, vm.ProcessPicker.TotalProcessCount);
        Assert.Equal(2, vm.ProcessPicker.FilteredCount);
        Assert.Equal([1024, 4], vm.ProcessPicker.FilteredProcesses.Select(p => p.Pid).ToArray());
        Assert.DoesNotContain(vm.ProcessPicker.FilteredProcesses, p => p.Pid == 0);
    }

    [Fact]
    public async Task DetailModalWorkflow_OpensFreezesOnExitSwitchesBackToPickerAndClosesCleanly()
    {
        bool targetRunning = true;
        var initial = new ProcessMetricsSnapshot(
            Pid: 5555,
            ParentPid: 4,
            Name: "worker.exe",
            CpuPercent: 27.4,
            WorkingSetBytes: 256 * 1024 * 1024L,
            PrivateBytes: 180 * 1024 * 1024L,
            DiskBytesPerSec: 1_500_000,
            GpuPercent: 6.5,
            ThreadCount: 16,
            HandleCount: 512,
            Uptime: new TimeSpan(0, 14, 20));

        var processProvider = new FakeProcessTelemetryProvider
        {
            ProcessesFactory = () => [initial],
            SingleProcessFactory = (pid, lastKnown) =>
            {
                if (pid != 5555)
                {
                    return null;
                }

                if (targetRunning)
                {
                    return initial with { CpuPercent = 31.2 };
                }

                return lastKnown is not null ? lastKnown with { IsExited = true } : null;
            }
        };

        using var vm = new DashboardViewModel(
            new FakeTelemetryProvider(),
            processProvider,
            new InMemorySettingsStore(),
            autoStartPolling: false);

        await vm.OpenProcessPickerAsync();
        await vm.OpenProcessDetailAsync(5555);

        Assert.False(vm.IsPickerOpen);
        Assert.True(vm.IsDetailOpen);
        Assert.Equal("RUNNING", vm.ProcessDetail.StatusText);
        Assert.False(vm.ProcessDetail.IsExited);
        Assert.Equal("5555", vm.ProcessDetail.PidText);
        Assert.Equal("4", vm.ProcessDetail.ParentPidText);
        Assert.Equal("31.2%", vm.ProcessDetail.CpuText);
        Assert.Equal("6.5%", vm.ProcessDetail.GpuText);
        Assert.Equal("16", vm.ProcessDetail.ThreadCountText);
        Assert.Equal("512", vm.ProcessDetail.HandleCountText);
        Assert.Equal("00:14:20", vm.ProcessDetail.UptimeText);

        // Simulate process termination on next tick -> status EXITED, frozen last values
        targetRunning = false;
        await vm.SampleOnceAsync();

        Assert.True(vm.ProcessDetail.IsExited);
        Assert.Equal("EXITED", vm.ProcessDetail.StatusText);
        Assert.Equal("31.2%", vm.ProcessDetail.CpuText);
        Assert.Equal("256.0 MB", vm.ProcessDetail.WorkingSetText);

        // Pressing Ctrl+P while Detail is open switches directly back to Picker
        await vm.OpenProcessPickerAsync();
        Assert.True(vm.IsPickerOpen);
        Assert.False(vm.IsDetailOpen);

        // Pressing Esc / Ctrl+W closes active modal
        vm.CloseActiveModal();
        Assert.False(vm.IsAnyModalOpen);
    }

    [Fact]
    public void ProcessModals_AreStrictlyReadOnlyWithZeroMutationCommandsOrButtons()
    {
        string[] forbiddenTerms = ["kill", "terminate", "endtask", "suspend", "priority", "affinity", "delete"];

        IEnumerable<string> detailMembers = typeof(ProcessDetailViewModel)
            .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name);

        foreach (string member in detailMembers)
        {
            foreach (string term in forbiddenTerms)
            {
                Assert.DoesNotContain(term, member, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Verify instantiated ProcessDetailModal visual/logical tree contains zero interactive buttons
        StaTestHelper.Run(() =>
        {
            var modal = new ProcessDetailModal
            {
                DataContext = new ProcessDetailViewModel(new FakeProcessTelemetryProvider())
            };
            modal.Measure(new Size(600, 500));
            modal.Arrange(new Rect(0, 0, 600, 500));

            var buttons = FindLogicalChildren<Button>(modal).ToList();
            Assert.Empty(buttons);

            var textBlocks = FindLogicalChildren<TextBlock>(modal).Select(t => t.Text).ToList();
            Assert.Contains(textBlocks, t => t.Contains("Read-Only", StringComparison.OrdinalIgnoreCase));
        });
    }

    private static IEnumerable<T> FindLogicalChildren<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (object? child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject dep)
            {
                continue;
            }

            if (dep is T typed)
            {
                yield return typed;
            }

            foreach (T descendant in FindLogicalChildren<T>(dep))
            {
                yield return descendant;
            }
        }
    }
}
