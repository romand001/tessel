using System.Globalization;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// Strictly read-only ViewModel for the Process Detail modal.
/// Tracks live process metrics and freezes cleanly with an EXITED badge upon termination.
/// </summary>
public sealed class ProcessDetailViewModel : ObservableObject
{
    private IProcessTelemetryProvider _processProvider;
    private string _targetDeviceName = string.Empty;

    private ProcessMetricsSnapshot? _lastKnown;
    private int _pid;
    private int? _parentPid;
    private string _name = TelemetryFormatter.Unavailable;
    private bool _isExited;
    private double _cpuPercent;
    private long _workingSetBytes;
    private long _privateBytes;
    private double _diskBytesPerSec;
    private double? _gpuPercent;
    private int _threadCount;
    private int _handleCount;
    private TimeSpan? _uptime;

    private string _pidText = TelemetryFormatter.Unavailable;
    private string _parentPidText = TelemetryFormatter.Unavailable;
    private string _statusText = "RUNNING";
    private string _cpuText = TelemetryFormatter.Unavailable;
    private MetricSeverity _cpuSeverity = MetricSeverity.Unknown;
    private string _workingSetText = TelemetryFormatter.Unavailable;
    private string _privateRamText = TelemetryFormatter.Unavailable;
    private string _diskIoText = TelemetryFormatter.Unavailable;
    private string _gpuText = TelemetryFormatter.Unavailable;
    private string _threadCountText = TelemetryFormatter.Unavailable;
    private string _handleCountText = TelemetryFormatter.Unavailable;
    private string _uptimeText = TelemetryFormatter.Unavailable;

    public ProcessDetailViewModel(IProcessTelemetryProvider processProvider)
    {
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
    }

    public ProcessMetricsSnapshot? LastKnownSnapshot => _lastKnown;

    public string TargetDeviceName
    {
        get => _targetDeviceName;
        private set
        {
            if (SetProperty(ref _targetDeviceName, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasTargetDeviceLabel));
            }
        }
    }

    public bool HasTargetDeviceLabel => !string.IsNullOrWhiteSpace(_targetDeviceName);

    /// <summary>
    /// Re-scopes the Process Detail modal to a different pane's process provider (local or remote).
    /// </summary>
    public void SetProcessSource(IProcessTelemetryProvider provider, string? targetDeviceName)
    {
        _processProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        TargetDeviceName = targetDeviceName ?? string.Empty;
    }

    public int Pid
    {
        get => _pid;
        private set => SetProperty(ref _pid, value);
    }

    public int? ParentPid
    {
        get => _parentPid;
        private set => SetProperty(ref _parentPid, value);
    }

    public string Name
    {
        get => _name;
        private set => SetProperty(ref _name, value);
    }

    public bool IsExited
    {
        get => _isExited;
        private set
        {
            if (SetProperty(ref _isExited, value))
            {
                StatusText = value ? "EXITED" : "RUNNING";
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public double CpuPercent
    {
        get => _cpuPercent;
        private set => SetProperty(ref _cpuPercent, value);
    }

    public long WorkingSet
    {
        get => _workingSetBytes;
        private set => SetProperty(ref _workingSetBytes, value);
    }

    public long PrivateRam
    {
        get => _privateBytes;
        private set => SetProperty(ref _privateBytes, value);
    }

    public double DiskIo
    {
        get => _diskBytesPerSec;
        private set => SetProperty(ref _diskBytesPerSec, value);
    }

    public double? GpuPercent
    {
        get => _gpuPercent;
        private set => SetProperty(ref _gpuPercent, value);
    }

    public int ThreadCount
    {
        get => _threadCount;
        private set => SetProperty(ref _threadCount, value);
    }

    public int HandleCount
    {
        get => _handleCount;
        private set => SetProperty(ref _handleCount, value);
    }

    public TimeSpan? Uptime
    {
        get => _uptime;
        private set => SetProperty(ref _uptime, value);
    }

    public string PidText
    {
        get => _pidText;
        private set => SetProperty(ref _pidText, value);
    }

    public string ParentPidText
    {
        get => _parentPidText;
        private set => SetProperty(ref _parentPidText, value);
    }

    public string CpuText
    {
        get => _cpuText;
        private set => SetProperty(ref _cpuText, value);
    }

    public MetricSeverity CpuSeverity
    {
        get => _cpuSeverity;
        private set => SetProperty(ref _cpuSeverity, value);
    }

    public string WorkingSetText
    {
        get => _workingSetText;
        private set => SetProperty(ref _workingSetText, value);
    }

    public string PrivateRamText
    {
        get => _privateRamText;
        private set => SetProperty(ref _privateRamText, value);
    }

    public string DiskIoText
    {
        get => _diskIoText;
        private set => SetProperty(ref _diskIoText, value);
    }

    public string GpuText
    {
        get => _gpuText;
        private set => SetProperty(ref _gpuText, value);
    }

    public string ThreadCountText
    {
        get => _threadCountText;
        private set => SetProperty(ref _threadCountText, value);
    }

    public string HandleCountText
    {
        get => _handleCountText;
        private set => SetProperty(ref _handleCountText, value);
    }

    public string UptimeText
    {
        get => _uptimeText;
        private set => SetProperty(ref _uptimeText, value);
    }

    /// <summary>
    /// Initializes inspection for <paramref name="pid"/> and performs an immediate live sample.
    /// </summary>
    public async Task LoadAsync(int pid, ProcessMetricsSnapshot? initialSnapshot = null, CancellationToken ct = default)
    {
        _lastKnown = initialSnapshot;
        Pid = pid;
        IsExited = initialSnapshot?.IsExited ?? false;

        if (initialSnapshot is not null)
        {
            ApplySnapshot(initialSnapshot);
        }
        else
        {
            ResetToUnavailable(pid);
        }

        await RefreshAsync(ct);
    }

    /// <summary>
    /// Polls updated metrics for the inspected process, freezing values when the process exits.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_pid <= 0 || _isExited)
        {
            return;
        }

        try
        {
            ProcessMetricsSnapshot? updated = await _processProvider.SampleSingleProcessAsync(_pid, _lastKnown, ct);
            if (updated is null)
            {
                if (_lastKnown is not null)
                {
                    _lastKnown = _lastKnown with { IsExited = true };
                }

                IsExited = true;
                return;
            }

            if (updated.IsExited)
            {
                // Preserve frozen metrics from the returned exited snapshot (or lastKnown)
                _lastKnown = updated;
                ApplySnapshot(updated);
                IsExited = true;
                return;
            }

            _lastKnown = updated;
            ApplySnapshot(updated);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation on modal close
        }
    }

    private void ApplySnapshot(ProcessMetricsSnapshot snapshot)
    {
        Pid = snapshot.Pid;
        ParentPid = snapshot.ParentPid;
        Name = snapshot.Name;
        IsExited = snapshot.IsExited;
        CpuPercent = snapshot.CpuPercent;
        WorkingSet = snapshot.WorkingSetBytes;
        PrivateRam = snapshot.PrivateBytes;
        DiskIo = snapshot.DiskBytesPerSec;
        GpuPercent = snapshot.GpuPercent;
        ThreadCount = snapshot.ThreadCount;
        HandleCount = snapshot.HandleCount;
        Uptime = snapshot.Uptime;

        PidText = snapshot.Pid.ToString(CultureInfo.InvariantCulture);
        ParentPidText = snapshot.ParentPid?.ToString(CultureInfo.InvariantCulture) ?? TelemetryFormatter.Unavailable;
        CpuText = TelemetryFormatter.Percent(snapshot.CpuPercent, 1);
        CpuSeverity = ThermalThresholdClassifier.ClassifyLoad(snapshot.CpuPercent);
        WorkingSetText = TelemetryFormatter.Bytes(snapshot.WorkingSetBytes);
        PrivateRamText = TelemetryFormatter.Bytes(snapshot.PrivateBytes);
        DiskIoText = TelemetryFormatter.BytesPerSec(snapshot.DiskBytesPerSec);
        GpuText = TelemetryFormatter.Percent(snapshot.GpuPercent, 1);
        ThreadCountText = snapshot.ThreadCount.ToString("N0", CultureInfo.InvariantCulture);
        HandleCountText = snapshot.HandleCount.ToString("N0", CultureInfo.InvariantCulture);
        UptimeText = TelemetryFormatter.Uptime(snapshot.Uptime);
    }

    private void ResetToUnavailable(int pid)
    {
        ParentPid = null;
        Name = $"PID {pid}";
        IsExited = false;
        CpuPercent = 0;
        WorkingSet = 0;
        PrivateRam = 0;
        DiskIo = 0;
        GpuPercent = null;
        ThreadCount = 0;
        HandleCount = 0;
        Uptime = null;

        PidText = pid.ToString(CultureInfo.InvariantCulture);
        ParentPidText = TelemetryFormatter.Unavailable;
        CpuText = TelemetryFormatter.Unavailable;
        CpuSeverity = MetricSeverity.Unknown;
        WorkingSetText = TelemetryFormatter.Unavailable;
        PrivateRamText = TelemetryFormatter.Unavailable;
        DiskIoText = TelemetryFormatter.Unavailable;
        GpuText = TelemetryFormatter.Unavailable;
        ThreadCountText = TelemetryFormatter.Unavailable;
        HandleCountText = TelemetryFormatter.Unavailable;
        UptimeText = TelemetryFormatter.Unavailable;
    }
}
