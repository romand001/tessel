using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// Live display wrapper around a <see cref="ProcessMetricsSnapshot"/> row in the Process Picker.
/// Supports in-place updates so virtualized lists refresh with zero collection-clear visual thrash.
/// </summary>
public sealed class ProcessRowViewModel : ObservableObject
{
    private ProcessMetricsSnapshot _snapshot;
    private string _pidText;
    private string _cpuText;
    private string _memoryText;
    private string _diskText;
    private string _gpuText;
    private MetricSeverity _cpuSeverity;

    public ProcessRowViewModel(ProcessMetricsSnapshot snapshot)
    {
        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        _pidText = snapshot.Pid.ToString(CultureInfo.InvariantCulture);
        _cpuText = TelemetryFormatter.Percent(snapshot.CpuPercent, 1);
        _memoryText = TelemetryFormatter.Bytes(snapshot.WorkingSetBytes);
        _diskText = TelemetryFormatter.BytesPerSec(snapshot.DiskBytesPerSec);
        _gpuText = TelemetryFormatter.Percent(snapshot.GpuPercent, 1);
        _cpuSeverity = ThermalThresholdClassifier.ClassifyLoad(snapshot.CpuPercent);
    }

    public ProcessMetricsSnapshot Snapshot => _snapshot;

    public int Pid => _snapshot.Pid;
    public string Name => _snapshot.Name;
    public double CpuPercent => _snapshot.CpuPercent;
    public long WorkingSetBytes => _snapshot.WorkingSetBytes;
    public double DiskBytesPerSec => _snapshot.DiskBytesPerSec;
    public double? GpuPercent => _snapshot.GpuPercent;

    public string PidText => _pidText;
    public string CpuText => _cpuText;
    public string MemoryText => _memoryText;
    public string DiskText => _diskText;
    public string GpuText => _gpuText;
    public MetricSeverity CpuSeverity => _cpuSeverity;

    /// <summary>
    /// Updates row display values in-place, raising notifications only for fields that changed.
    /// </summary>
    public void Update(ProcessMetricsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ProcessMetricsSnapshot prev = _snapshot;
        _snapshot = snapshot;

        if (prev.Pid != snapshot.Pid)
        {
            _pidText = snapshot.Pid.ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(Pid));
            OnPropertyChanged(nameof(PidText));
        }

        if (!string.Equals(prev.Name, snapshot.Name, StringComparison.Ordinal))
        {
            OnPropertyChanged(nameof(Name));
        }

        string nextCpu = TelemetryFormatter.Percent(snapshot.CpuPercent, 1);
        if (!string.Equals(_cpuText, nextCpu, StringComparison.Ordinal))
        {
            _cpuText = nextCpu;
            OnPropertyChanged(nameof(CpuPercent));
            OnPropertyChanged(nameof(CpuText));
        }

        MetricSeverity nextSev = ThermalThresholdClassifier.ClassifyLoad(snapshot.CpuPercent);
        if (_cpuSeverity != nextSev)
        {
            _cpuSeverity = nextSev;
            OnPropertyChanged(nameof(CpuSeverity));
        }

        string nextMem = TelemetryFormatter.Bytes(snapshot.WorkingSetBytes);
        if (!string.Equals(_memoryText, nextMem, StringComparison.Ordinal))
        {
            _memoryText = nextMem;
            OnPropertyChanged(nameof(WorkingSetBytes));
            OnPropertyChanged(nameof(MemoryText));
        }

        string nextDisk = TelemetryFormatter.BytesPerSec(snapshot.DiskBytesPerSec);
        if (!string.Equals(_diskText, nextDisk, StringComparison.Ordinal))
        {
            _diskText = nextDisk;
            OnPropertyChanged(nameof(DiskBytesPerSec));
            OnPropertyChanged(nameof(DiskText));
        }

        string nextGpu = TelemetryFormatter.Percent(snapshot.GpuPercent, 1);
        if (!string.Equals(_gpuText, nextGpu, StringComparison.Ordinal))
        {
            _gpuText = nextGpu;
            OnPropertyChanged(nameof(GpuPercent));
            OnPropertyChanged(nameof(GpuText));
        }
    }
}

/// <summary>
/// ViewModel for the Ctrl+P searchable, keyboard-driven Process Picker modal.
/// </summary>
public sealed class ProcessPickerViewModel : ObservableObject
{
    private IProcessTelemetryProvider _processProvider;
    private IReadOnlyList<ProcessMetricsSnapshot> _rawProcesses = Array.Empty<ProcessMetricsSnapshot>();

    private string _searchQuery = string.Empty;
    private string _targetDeviceName = string.Empty;
    private ProcessSortColumn _sortColumn = ProcessSortColumn.Name;
    private int? _selectedPid;
    private ProcessRowViewModel? _selectedProcess;
    private int _totalProcessCount;
    private int _filteredCount;
    private bool _isLoading;

    public ProcessPickerViewModel(IProcessTelemetryProvider processProvider)
    {
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        FilteredProcesses = new ObservableCollection<ProcessRowViewModel>();

        CycleSortLeftCommand = new RelayCommand(CycleSortLeft);
        CycleSortRightCommand = new RelayCommand(CycleSortRight);
        SetSortColumnCommand = new RelayCommand(param =>
        {
            if (param is ProcessSortColumn col)
            {
                SortColumn = col;
            }
            else if (param is string s && Enum.TryParse(s, ignoreCase: true, out ProcessSortColumn parsed))
            {
                SortColumn = parsed;
            }
        });
    }

    public ObservableCollection<ProcessRowViewModel> FilteredProcesses { get; }

    public ICommand CycleSortLeftCommand { get; }
    public ICommand CycleSortRightCommand { get; }
    public ICommand SetSortColumnCommand { get; }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value ?? string.Empty))
            {
                ApplyFilterAndSort();
            }
        }
    }

    public ProcessSortColumn SortColumn
    {
        get => _sortColumn;
        set
        {
            if (SetProperty(ref _sortColumn, value))
            {
                OnPropertyChanged(nameof(SortColumnLabel));
                OnPropertyChanged(nameof(SortDirectionGlyph));
                OnPropertyChanged(nameof(IsNameSort));
                OnPropertyChanged(nameof(IsCpuSort));
                OnPropertyChanged(nameof(IsMemorySort));
                OnPropertyChanged(nameof(IsGpuSort));
                OnPropertyChanged(nameof(IsDiskSort));
                OnPropertyChanged(nameof(IsPidSort));
                ApplyFilterAndSort();
            }
        }
    }

    public string SortColumnLabel => ProcessQueryEngine.ColumnLabel(_sortColumn);

    public string SortDirectionGlyph => ProcessQueryEngine.IsDescendingByDefault(_sortColumn) ? "▼" : "▲";

    public bool IsNameSort => _sortColumn == ProcessSortColumn.Name;
    public bool IsCpuSort => _sortColumn == ProcessSortColumn.Cpu;
    public bool IsMemorySort => _sortColumn == ProcessSortColumn.Memory;
    public bool IsGpuSort => _sortColumn == ProcessSortColumn.Gpu;
    public bool IsDiskSort => _sortColumn == ProcessSortColumn.Disk;
    public bool IsPidSort => _sortColumn == ProcessSortColumn.Pid;

    public int? SelectedPid
    {
        get => _selectedPid;
        private set => SetProperty(ref _selectedPid, value);
    }

    public ProcessRowViewModel? SelectedProcess
    {
        get => _selectedProcess;
        set
        {
            SetProperty(ref _selectedProcess, value);
            // Always synchronize SelectedPid because in-place row updates can change PID on the same instance
            SelectedPid = value?.Pid;
        }
    }

    public int TotalProcessCount
    {
        get => _totalProcessCount;
        private set => SetProperty(ref _totalProcessCount, value);
    }

    public int FilteredCount
    {
        get => _filteredCount;
        private set => SetProperty(ref _filteredCount, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public string TargetDeviceName
    {
        get => _targetDeviceName;
        private set
        {
            if (SetProperty(ref _targetDeviceName, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasTargetDeviceLabel));
                OnPropertyChanged(nameof(TargetDeviceBadgeText));
            }
        }
    }

    public bool HasTargetDeviceLabel => !string.IsNullOrWhiteSpace(_targetDeviceName);
    public string TargetDeviceBadgeText => HasTargetDeviceLabel ? $"PROCESSES · {_targetDeviceName}" : string.Empty;

    /// <summary>
    /// Re-scopes the Process Picker to a different pane's process provider (local or remote).
    /// </summary>
    public void SetProcessSource(IProcessTelemetryProvider provider, string? targetDeviceName)
    {
        _processProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        TargetDeviceName = targetDeviceName ?? string.Empty;
        _rawProcesses = Array.Empty<ProcessMetricsSnapshot>();
        TotalProcessCount = 0;
        FilteredProcesses.Clear();
        FilteredCount = 0;
        SelectedProcess = null;
    }

    /// <summary>
    /// Samples live processes from the provider and updates the filtered list in-place while preserving <see cref="SelectedPid"/>.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        IsLoading = _rawProcesses.Count == 0;
        try
        {
            IReadOnlyList<ProcessMetricsSnapshot> sampled = await _processProvider.SampleProcessesAsync(ct);
            // Omit System Idle Process from both the visible list and total process count
            _rawProcesses = sampled is null
                ? Array.Empty<ProcessMetricsSnapshot>()
                : sampled.Where(p => !ProcessQueryEngine.IsSystemIdleProcess(p)).ToArray();
            TotalProcessCount = _rawProcesses.Count;
            ApplyFilterAndSort();
        }
        catch (OperationCanceledException)
        {
            // Ignore modal cancellation
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Steps the active sort column backward (Alt+Left).
    /// </summary>
    public void CycleSortLeft()
    {
        SortColumn = ProcessQueryEngine.CycleSort(SortColumn, -1);
    }

    /// <summary>
    /// Steps the active sort column forward (Alt+Right).
    /// </summary>
    public void CycleSortRight()
    {
        SortColumn = ProcessQueryEngine.CycleSort(SortColumn, 1);
    }

    /// <summary>
    /// Moves row selection up by one item in <see cref="FilteredProcesses"/>.
    /// </summary>
    public void MoveSelectionUp()
    {
        if (FilteredProcesses.Count == 0)
        {
            SelectedProcess = null;
            return;
        }

        int currentIdx = FindSelectedIndex();
        int nextIdx = currentIdx <= 0 ? 0 : currentIdx - 1;
        SelectedProcess = FilteredProcesses[nextIdx];
    }

    /// <summary>
    /// Moves row selection down by one item in <see cref="FilteredProcesses"/>.
    /// </summary>
    public void MoveSelectionDown()
    {
        if (FilteredProcesses.Count == 0)
        {
            SelectedProcess = null;
            return;
        }

        int currentIdx = FindSelectedIndex();
        int nextIdx = currentIdx < 0
            ? 0
            : Math.Min(FilteredProcesses.Count - 1, currentIdx + 1);
        SelectedProcess = FilteredProcesses[nextIdx];
    }

    private int FindSelectedIndex()
    {
        if (_selectedPid is not int pid)
        {
            return -1;
        }

        for (int i = 0; i < FilteredProcesses.Count; i++)
        {
            if (FilteredProcesses[i].Pid == pid)
            {
                return i;
            }
        }

        return -1;
    }

    private void ApplyFilterAndSort()
    {
        IReadOnlyList<ProcessMetricsSnapshot> sorted = ProcessQueryEngine.FilterAndSort(
            _rawProcesses,
            _searchQuery,
            _sortColumn);

        int? targetPid = _selectedPid;
        ProcessRowViewModel? preserved = null;

        // Update existing row ViewModels in-place to avoid Clear() + 330x Add() container churn
        int commonCount = Math.Min(FilteredProcesses.Count, sorted.Count);
        for (int i = 0; i < commonCount; i++)
        {
            ProcessRowViewModel existing = FilteredProcesses[i];
            existing.Update(sorted[i]);
            if (targetPid is int pid && sorted[i].Pid == pid)
            {
                preserved = existing;
            }
        }

        for (int i = commonCount; i < sorted.Count; i++)
        {
            var row = new ProcessRowViewModel(sorted[i]);
            FilteredProcesses.Add(row);
            if (targetPid is int pid && sorted[i].Pid == pid)
            {
                preserved = row;
            }
        }

        for (int i = FilteredProcesses.Count - 1; i >= sorted.Count; i--)
        {
            FilteredProcesses.RemoveAt(i);
        }

        FilteredCount = FilteredProcesses.Count;
        SelectedProcess = preserved ?? (FilteredProcesses.Count > 0 ? FilteredProcesses[0] : null);
    }
}
