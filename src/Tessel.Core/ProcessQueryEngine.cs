namespace Tessel.Core;

/// <summary>
/// Sortable columns cycled via Alt+Left and Alt+Right in the Ctrl+P Process Picker.
/// </summary>
public enum ProcessSortColumn
{
    Name = 0,
    Cpu = 1,
    Memory = 2,
    Gpu = 3,
    Disk = 4,
    Pid = 5
}

/// <summary>
/// Pure filtering and sorting engine for the live Ctrl+P Process Picker.
/// </summary>
public static class ProcessQueryEngine
{
    private static readonly ProcessSortColumn[] SortOrder =
    [
        ProcessSortColumn.Name,
        ProcessSortColumn.Cpu,
        ProcessSortColumn.Memory,
        ProcessSortColumn.Gpu,
        ProcessSortColumn.Disk,
        ProcessSortColumn.Pid
    ];

    /// <summary>
    /// Steps forward (+1 for Alt+Right) or backward (-1 for Alt+Left) with wrap-around.
    /// </summary>
    public static ProcessSortColumn CycleSort(ProcessSortColumn current, int delta)
    {
        int idx = Array.IndexOf(SortOrder, current);
        if (idx < 0)
        {
            idx = 0;
        }

        int next = ((idx + delta) % SortOrder.Length + SortOrder.Length) % SortOrder.Length;
        return SortOrder[next];
    }

    /// <summary>
    /// Returns true when a column naturally sorts highest-first (resource metrics),
    /// and false when it sorts ascending (Name, PID).
    /// </summary>
    public static bool IsDescendingByDefault(ProcessSortColumn column) => column switch
    {
        ProcessSortColumn.Name => false,
        ProcessSortColumn.Pid => false,
        _ => true
    };

    /// <summary>
    /// Human-readable short column label for the active sort indicator.
    /// </summary>
    public static string ColumnLabel(ProcessSortColumn column) => column switch
    {
        ProcessSortColumn.Name => "NAME",
        ProcessSortColumn.Cpu => "CPU",
        ProcessSortColumn.Memory => "MEM",
        ProcessSortColumn.Gpu => "GPU",
        ProcessSortColumn.Disk => "DISK",
        ProcessSortColumn.Pid => "PID",
        _ => "NAME"
    };

    /// <summary>
    /// Returns true for non-inspectable kernel idle placeholder entries
    /// (such as Windows PID 0 "System Idle Process") that should be omitted from the process list.
    /// </summary>
    public static bool IsSystemIdleProcess(int pid, string? name) =>
        pid <= 0 ||
        string.Equals(name?.Trim(), "System Idle Process", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns true when <paramref name="process"/> is a non-inspectable kernel idle placeholder entry.
    /// </summary>
    public static bool IsSystemIdleProcess(ProcessMetricsSnapshot process) =>
        IsSystemIdleProcess(process.Pid, process.Name);

    /// <summary>
    /// Filters processes by case-insensitive name substring or PID prefix and sorts deterministically.
    /// </summary>
    public static IReadOnlyList<ProcessMetricsSnapshot> FilterAndSort(
        IEnumerable<ProcessMetricsSnapshot> processes,
        string? query,
        ProcessSortColumn sortColumn)
    {
        string trimmed = (query ?? string.Empty).Trim();

        // Always omit non-inspectable System Idle Process entries
        IEnumerable<ProcessMetricsSnapshot> visible = processes.Where(p => !IsSystemIdleProcess(p));

        // Filter by name substring or PID prefix when a search query is provided
        IEnumerable<ProcessMetricsSnapshot> filtered = string.IsNullOrEmpty(trimmed)
            ? visible
            : visible.Where(p =>
                p.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                p.Pid.ToString().Contains(trimmed, StringComparison.Ordinal));

        // Sort by the active column with deterministic Name -> PID tie-breakers
        IOrderedEnumerable<ProcessMetricsSnapshot> ordered = sortColumn switch
        {
            ProcessSortColumn.Name => filtered
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pid),
            ProcessSortColumn.Cpu => filtered
                .OrderByDescending(p => p.CpuPercent)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pid),
            ProcessSortColumn.Memory => filtered
                .OrderByDescending(p => p.WorkingSetBytes)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pid),
            ProcessSortColumn.Gpu => filtered
                .OrderByDescending(p => p.GpuPercent ?? -1.0)
                .ThenByDescending(p => p.CpuPercent)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pid),
            ProcessSortColumn.Disk => filtered
                .OrderByDescending(p => p.DiskBytesPerSec)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pid),
            ProcessSortColumn.Pid => filtered
                .OrderBy(p => p.Pid),
            _ => filtered
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Pid)
        };

        return ordered.ToList();
    }
}
