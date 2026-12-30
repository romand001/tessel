using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Tessel.Core;

namespace Tessel.App.ViewModels;

/// <summary>
/// ViewModel for a single core/thread tile inside the Compact Core Matrix.
/// </summary>
public sealed class CoreTileViewModel : ObservableObject
{
    private int _index;
    private string _label = string.Empty;
    private double _loadPercent;
    private string _loadText = TelemetryFormatter.Unavailable;
    private MetricSeverity _severity = MetricSeverity.Unknown;
    private double? _clockMHz;
    private double? _temperatureC;
    private double? _powerWatts;
    private string _clockText = TelemetryFormatter.Unavailable;
    private string _tempText = TelemetryFormatter.Unavailable;
    private string _powerText = TelemetryFormatter.Unavailable;
    private string _tooltipText = string.Empty;
    private double?[] _history = Array.Empty<double?>();
    private HeatmapCellVisual _heatmapVisual = SiliconDieHeatmapMapper.Map(null);

    public int Index
    {
        get => _index;
        private set => SetProperty(ref _index, value);
    }

    public string Label
    {
        get => _label;
        private set => SetProperty(ref _label, value);
    }

    public double LoadPercent
    {
        get => _loadPercent;
        private set => SetProperty(ref _loadPercent, value);
    }

    public string LoadText
    {
        get => _loadText;
        private set => SetProperty(ref _loadText, value);
    }

    public MetricSeverity Severity
    {
        get => _severity;
        private set => SetProperty(ref _severity, value);
    }

    public double? ClockMHz
    {
        get => _clockMHz;
        private set => SetProperty(ref _clockMHz, value);
    }

    public double? TemperatureC
    {
        get => _temperatureC;
        private set => SetProperty(ref _temperatureC, value);
    }

    public double? PowerWatts
    {
        get => _powerWatts;
        private set => SetProperty(ref _powerWatts, value);
    }

    public string ClockText
    {
        get => _clockText;
        private set => SetProperty(ref _clockText, value);
    }

    public string TempText
    {
        get => _tempText;
        private set => SetProperty(ref _tempText, value);
    }

    public string PowerText
    {
        get => _powerText;
        private set => SetProperty(ref _powerText, value);
    }

    public string TooltipText
    {
        get => _tooltipText;
        private set => SetProperty(ref _tooltipText, value);
    }

    public double?[] History
    {
        get => _history;
        private set => SetProperty(ref _history, value);
    }

    public HeatmapCellVisual HeatmapVisual
    {
        get => _heatmapVisual;
        private set => SetProperty(ref _heatmapVisual, value);
    }

    public void Update(
        CoreSample sample,
        double?[] history,
        TemperatureUnit temperatureUnit = TemperatureUnit.Celsius,
        double warmLoadPercent = ThermalThresholdClassifier.WarmLoadPercent,
        double hotLoadPercent = ThermalThresholdClassifier.HotLoadPercent,
        bool showHeatmapGlow = true)
    {
        Index = sample.Index;
        Label = sample.Label;
        double safeLoad = double.IsFinite(sample.LoadPercent) ? Math.Clamp(sample.LoadPercent, 0.0, 100.0) : 0.0;
        LoadPercent = safeLoad;
        LoadText = TelemetryFormatter.Percent(safeLoad);
        Severity = ThermalThresholdClassifier.ClassifyLoad(safeLoad, warmLoadPercent, hotLoadPercent);
        HeatmapCellVisual visual = SiliconDieHeatmapMapper.Map(safeLoad);
        HeatmapVisual = showHeatmapGlow ? visual : visual with { GlowOpacity = 0.0 };

        ClockMHz = sample.ClockMHz;
        TemperatureC = sample.TemperatureC;
        PowerWatts = sample.PowerWatts;
        ClockText = TelemetryFormatter.FrequencyMHz(sample.ClockMHz);
        TempText = TelemetryFormatter.Temperature(sample.TemperatureC, temperatureUnit);
        PowerText = TelemetryFormatter.Watts(sample.PowerWatts);
        TooltipText = CoreTooltipFormatter.Format(sample with { LoadPercent = safeLoad }, temperatureUnit);
        History = history;
    }
}

/// <summary>
/// Live display item for the Temperatures card supporting in-place updates without ItemsControl container churn.
/// </summary>
public sealed class TemperatureItemViewModel : ObservableObject
{
    private string _source = string.Empty;
    private string _label = string.Empty;
    private double _temperatureC;
    private string _tempText = TelemetryFormatter.Unavailable;
    private MetricSeverity _severity = MetricSeverity.Unknown;
    private double _thermalBarRatio;

    public TemperatureItemViewModel(
        TemperatureReading reading,
        TemperatureUnit temperatureUnit = TemperatureUnit.Celsius,
        double warmTempC = ThermalThresholdClassifier.WarmTempC,
        double hotTempC = ThermalThresholdClassifier.HotTempC)
    {
        Update(reading, temperatureUnit, warmTempC, hotTempC);
    }

    public string Source => _source;
    public string Label => _label;
    public double TemperatureC => _temperatureC;
    public string TempText => _tempText;
    public MetricSeverity Severity => _severity;
    public double ThermalBarRatio => _thermalBarRatio;

    public void Update(
        TemperatureReading reading,
        TemperatureUnit temperatureUnit = TemperatureUnit.Celsius,
        double warmTempC = ThermalThresholdClassifier.WarmTempC,
        double hotTempC = ThermalThresholdClassifier.HotTempC)
    {
        SetProperty(ref _source, reading.Source, nameof(Source));
        SetProperty(ref _label, reading.Label, nameof(Label));
        SetProperty(ref _temperatureC, reading.TemperatureC, nameof(TemperatureC));
        SetProperty(ref _tempText, TelemetryFormatter.Temperature(reading.TemperatureC, temperatureUnit), nameof(TempText));
        SetProperty(ref _severity, ThermalThresholdClassifier.ClassifyTemperature(reading.TemperatureC, warmTempC, hotTempC), nameof(Severity));
        SetProperty(ref _thermalBarRatio, ThermalThresholdClassifier.ComputeThermalBarRatio(reading.TemperatureC), nameof(ThermalBarRatio));
    }
}

/// <summary>
/// Live display item for a physical storage drive supporting in-place updates without container churn.
/// </summary>
public sealed class StorageDriveItemViewModel : ObservableObject
{
    private string _name = string.Empty;
    private string _readText = TelemetryFormatter.Unavailable;
    private string _writeText = TelemetryFormatter.Unavailable;
    private string _activeText = TelemetryFormatter.Unavailable;
    private string _tempText = TelemetryFormatter.Unavailable;
    private MetricSeverity _tempSeverity = MetricSeverity.Unknown;

    public StorageDriveItemViewModel(
        StorageDriveTelemetry drive,
        TemperatureUnit temperatureUnit = TemperatureUnit.Celsius,
        double warmTempC = ThermalThresholdClassifier.WarmTempC,
        double hotTempC = ThermalThresholdClassifier.HotTempC)
    {
        Update(drive, temperatureUnit, warmTempC, hotTempC);
    }

    public string Name => _name;
    public string ReadText => _readText;
    public string WriteText => _writeText;
    public string ActiveText => _activeText;
    public string TempText => _tempText;
    public MetricSeverity TempSeverity => _tempSeverity;

    public void Update(
        StorageDriveTelemetry drive,
        TemperatureUnit temperatureUnit = TemperatureUnit.Celsius,
        double warmTempC = ThermalThresholdClassifier.WarmTempC,
        double hotTempC = ThermalThresholdClassifier.HotTempC)
    {
        SetProperty(ref _name, drive.Name, nameof(Name));
        SetProperty(ref _readText, TelemetryFormatter.BytesPerSec(drive.ReadBytesPerSec), nameof(ReadText));
        SetProperty(ref _writeText, TelemetryFormatter.BytesPerSec(drive.WriteBytesPerSec), nameof(WriteText));
        SetProperty(ref _activeText, TelemetryFormatter.Percent(drive.ActivePercent), nameof(ActiveText));
        SetProperty(ref _tempText, TelemetryFormatter.Temperature(drive.TemperatureC, temperatureUnit), nameof(TempText));
        SetProperty(ref _tempSeverity, ThermalThresholdClassifier.ClassifyTemperature(drive.TemperatureC, warmTempC, hotTempC), nameof(TempSeverity));
    }
}

/// <summary>
/// Live display item for a cooling fan tachometer supporting in-place updates.
/// </summary>
public sealed class FanItemViewModel : ObservableObject
{
    private string _name = string.Empty;
    private string _rpmText = TelemetryFormatter.Unavailable;

    public FanItemViewModel(FanReading fan)
    {
        Update(fan);
    }

    public string Name => _name;
    public string RpmText => _rpmText;

    public void Update(FanReading fan)
    {
        SetProperty(ref _name, fan.Name, nameof(Name));
        SetProperty(ref _rpmText, TelemetryFormatter.Rpm(fan.Rpm), nameof(RpmText));
    }
}

/// <summary>
/// Primary dashboard ViewModel coordinating live hardware telemetry, 60-second sparkline history,
/// responsive layout modes, persisted preferences, and keyboard-first process modals.
/// </summary>
public sealed class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly ITelemetryProvider _telemetryProvider;
    private readonly IProcessTelemetryProvider _processProvider;
    private readonly ISettingsStore _settingsStore;
    private readonly SemaphoreSlim _sampleGate = new(1, 1);
    private readonly SemaphoreSlim _processGate = new(1, 1);

    private CancellationTokenSource? _pollingCts;
    private CancellationTokenSource? _pickerFollowUpCts;
    private Task? _pollingTask;
    private bool _disposed;

    private SystemTelemetrySnapshot? _latestSnapshot;
    private double _viewportWidth = 1240.0;
    private double _viewportHeight = 720.0;
    private double _contentSurfaceWidth = 1240.0;
    private double _contentSurfaceHeight = 720.0;
    private DashboardLayoutMode _layoutMode = DashboardLayoutMode.Wide;
    private PackingDisposition _layoutDisposition = PackingDisposition.LeftAnchored;
    private BentoPackingPlan _currentPackingPlan;
    private int _coreMatrixColumns = 6;

    // Modal state
    private bool _isPickerOpen;
    private bool _isDetailOpen;

    // Header / Settings
    private int _samplingIntervalMs;
    private bool _alwaysOnTop;
    private CoreDisplayMode _coreDisplayMode;
    private string _uptimeText = TelemetryFormatter.Unavailable;
    private string _processCountText = TelemetryFormatter.Unavailable;
    private string _threadCountText = TelemetryFormatter.Unavailable;
    private bool _isElevated;
    private bool _hasHardwareSensors;

    // CPU
    private string _cpuName = "CPU";
    private double _cpuLoadPercent;
    private string _cpuLoadText = TelemetryFormatter.Unavailable;
    private MetricSeverity _cpuSeverity = MetricSeverity.Unknown;
    private string _cpuClockText = TelemetryFormatter.Unavailable;
    private string _cpuTempText = TelemetryFormatter.Unavailable;
    private MetricSeverity _cpuTempSeverity = MetricSeverity.Unknown;
    private string _cpuPowerText = TelemetryFormatter.Unavailable;
    private string _coreCountSummary = TelemetryFormatter.Unavailable;
    private double?[] _cpuHistory = Array.Empty<double?>();

    // GPU
    private string _gpuName = "GPU";
    private double? _gpuUtilPercent;
    private string _gpuUtilText = TelemetryFormatter.Unavailable;
    private MetricSeverity _gpuSeverity = MetricSeverity.Unknown;
    private string _gpuClockText = TelemetryFormatter.Unavailable;
    private string _gpuTempText = TelemetryFormatter.Unavailable;
    private MetricSeverity _gpuTempSeverity = MetricSeverity.Unknown;
    private string _gpuHotspotTempText = TelemetryFormatter.Unavailable;
    private string _gpuPowerText = TelemetryFormatter.Unavailable;
    private string _gpuVramText = TelemetryFormatter.Unavailable;
    private string _gpuSharedMemText = TelemetryFormatter.Unavailable;
    private double?[] _gpuHistory = Array.Empty<double?>();

    // Memory
    private double _memoryUsedPercent;
    private string _memoryPercentText = TelemetryFormatter.Unavailable;
    private MetricSeverity _memorySeverity = MetricSeverity.Unknown;
    private string _memoryUsedTotalText = TelemetryFormatter.Unavailable;
    private string _memoryAvailableText = TelemetryFormatter.Unavailable;
    private string _memoryCommittedText = TelemetryFormatter.Unavailable;
    private string _memoryCachedText = TelemetryFormatter.Unavailable;
    private double?[] _memoryHistory = Array.Empty<double?>();

    // Temperatures
    private double? _peakTemperatureC;
    private string _peakTempText = TelemetryFormatter.Unavailable;
    private MetricSeverity _peakTempSeverity = MetricSeverity.Unknown;
    private double _peakTempBarRatio;

    // Customization / live display toggles
    private bool _showSparklineFill = true;
    private bool _showHeatmapGlow = true;
    private bool _isPollingPaused;
    private IReadOnlyList<DashboardTileId> _visibleTiles = AppSettings.CoreNonNpuTiles;

    // Storage
    private double? _storageActivePercent;
    private string _storageReadText = TelemetryFormatter.Unavailable;
    private string _storageWriteText = TelemetryFormatter.Unavailable;
    private string _storageActiveText = TelemetryFormatter.Unavailable;
    private MetricSeverity _storageSeverity = MetricSeverity.Unknown;
    private double?[] _storageReadHistory = Array.Empty<double?>();
    private double?[] _storageWriteHistory = Array.Empty<double?>();

    // Network
    private string _networkAdapterName = TelemetryFormatter.Unavailable;
    private string _networkDownloadText = TelemetryFormatter.Unavailable;
    private string _networkUploadText = TelemetryFormatter.Unavailable;
    private string _networkLinkSpeedText = TelemetryFormatter.Unavailable;
    private bool _networkIsConnected;
    private string _networkStatusText = "Disconnected";
    private double?[] _networkDownloadHistory = Array.Empty<double?>();
    private double?[] _networkUploadHistory = Array.Empty<double?>();

    // Power & Cooling
    private string _powerCpuText = TelemetryFormatter.Unavailable;
    private string _powerGpuText = TelemetryFormatter.Unavailable;
    private string _powerTotalText = TelemetryFormatter.Unavailable;
    private string _thermalsPowerMicroWattText = TelemetryFormatter.Unavailable;
    private string _fansSummaryText = TelemetryFormatter.Unavailable;
    private bool _batteryIsPresent;
    private string _batteryChargeText = TelemetryFormatter.Unavailable;
    private string _batteryPowerText = TelemetryFormatter.Unavailable;
    private string _batteryStatusText = TelemetryFormatter.Unavailable;
    private string _batterySummaryText = TelemetryFormatter.Unavailable;

    // NPU
    private bool _hasNpu;
    private string _npuName = "NPU";
    private double? _npuUtilPercent;
    private string _npuUtilText = TelemetryFormatter.Unavailable;
    private MetricSeverity _npuSeverity = MetricSeverity.Unknown;
    private double?[] _npuHistory = Array.Empty<double?>();

    // Collapsed-tile tooltips
    private string _cpuTileTooltip = "CPU";
    private string _gpuTileTooltip = "GPU";
    private string _memoryTileTooltip = "Memory";
    private string _thermalsPowerTileTooltip = "Thermals & Power";
    private string _storageTileTooltip = "Storage";
    private string _networkTileTooltip = "Network";
    private string _npuTileTooltip = "NPU / AI";

    public DashboardViewModel(
        ITelemetryProvider telemetryProvider,
        IProcessTelemetryProvider processProvider,
        ISettingsStore settingsStore,
        bool autoStartPolling = true)
    {
        _telemetryProvider = telemetryProvider ?? throw new ArgumentNullException(nameof(telemetryProvider));
        _processProvider = processProvider ?? throw new ArgumentNullException(nameof(processProvider));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));

        Settings = _settingsStore.Load() ?? new AppSettings();
        Settings.SamplingIntervalMs = AppSettings.NormalizeSamplingIntervalMs(Settings.SamplingIntervalMs);
        if (!Enum.IsDefined(Settings.CoreDisplayMode))
        {
            Settings.CoreDisplayMode = CoreDisplayMode.Physical;
        }

        _samplingIntervalMs = Settings.SamplingIntervalMs;
        _alwaysOnTop = Settings.AlwaysOnTop;
        _coreDisplayMode = Settings.CoreDisplayMode;
        _showSparklineFill = Settings.ShowSparklineFill;
        _showHeatmapGlow = Settings.ShowHeatmapGlow;
        _visibleTiles = Settings.ResolveVisibleTiles(includeNpu: false);

        HistoryStore = new TelemetryHistoryStore(_samplingIntervalMs, Settings.HistoryWindowSeconds);
        ProcessPicker = new ProcessPickerViewModel(processProvider);
        ProcessDetail = new ProcessDetailViewModel(processProvider);

        CoreTiles = new ObservableCollection<CoreTileViewModel>();
        Temperatures = new ObservableCollection<TemperatureItemViewModel>();
        StorageDrives = new ObservableCollection<StorageDriveItemViewModel>();
        Fans = new ObservableCollection<FanItemViewModel>();

        SetSamplingIntervalCommand = new RelayCommand(param =>
        {
            if (param is int ms)
            {
                SetSamplingInterval(ms);
            }
            else if (param is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                SetSamplingInterval(parsed);
            }
        });

        ToggleAlwaysOnTopCommand = new RelayCommand(ToggleAlwaysOnTop);

        SetCoreDisplayModeCommand = new RelayCommand(param =>
        {
            if (param is CoreDisplayMode mode)
            {
                SetCoreDisplayMode(mode);
            }
            else if (param is string s && Enum.TryParse(s, ignoreCase: true, out CoreDisplayMode parsed))
            {
                SetCoreDisplayMode(parsed);
            }
        });

        ToggleCoreDisplayModeCommand = new RelayCommand(() =>
            SetCoreDisplayMode(CoreDisplayMode == CoreDisplayMode.Physical
                ? CoreDisplayMode.Logical
                : CoreDisplayMode.Physical));

        OpenProcessPickerCommand = new AsyncRelayCommand(() => OpenProcessPickerAsync());
        OpenProcessDetailCommand = new AsyncRelayCommand(param =>
        {
            int? pid = param switch
            {
                int id => id,
                ProcessRowViewModel row => row.Pid,
                ProcessMetricsSnapshot snap => snap.Pid,
                _ => ProcessPicker.SelectedPid
            };

            return pid is int targetPid ? OpenProcessDetailAsync(targetPid) : Task.CompletedTask;
        });

        CloseActiveModalCommand = new RelayCommand(CloseActiveModal);

        UpdateViewportWidth(Settings.WindowWidth);

        if (autoStartPolling)
        {
            StartPolling();
        }
    }

    public AppSettings Settings { get; }
    public TelemetryHistoryStore HistoryStore { get; }
    public ProcessPickerViewModel ProcessPicker { get; }
    public ProcessDetailViewModel ProcessDetail { get; }
    internal IProcessTelemetryProvider ProcessProvider => _processProvider;
    public double? PeakTemperatureC => _peakTemperatureC;

    public bool ShowSparklineFill
    {
        get => _showSparklineFill;
        private set => SetProperty(ref _showSparklineFill, value);
    }

    public bool ShowHeatmapGlow
    {
        get => _showHeatmapGlow;
        private set => SetProperty(ref _showHeatmapGlow, value);
    }

    public bool IsPollingPaused
    {
        get => _isPollingPaused;
        private set => SetProperty(ref _isPollingPaused, value);
    }

    public IReadOnlyList<DashboardTileId> VisibleTiles
    {
        get => _visibleTiles;
        private set => SetProperty(ref _visibleTiles, value);
    }

    public event EventHandler<SystemTelemetrySnapshot>? SnapshotApplied;

    public ObservableCollection<CoreTileViewModel> CoreTiles { get; }
    public ObservableCollection<TemperatureItemViewModel> Temperatures { get; }
    public ObservableCollection<StorageDriveItemViewModel> StorageDrives { get; }
    public ObservableCollection<FanItemViewModel> Fans { get; }

    public ICommand SetSamplingIntervalCommand { get; }
    public ICommand ToggleAlwaysOnTopCommand { get; }
    public ICommand SetCoreDisplayModeCommand { get; }
    public ICommand ToggleCoreDisplayModeCommand { get; }
    public ICommand OpenProcessPickerCommand { get; }
    public ICommand OpenProcessDetailCommand { get; }
    public ICommand CloseActiveModalCommand { get; }

    public SystemTelemetrySnapshot? LatestSnapshot => _latestSnapshot;

    public DashboardLayoutMode LayoutMode
    {
        get => _layoutMode;
        private set
        {
            if (SetProperty(ref _layoutMode, value))
            {
                OnPropertyChanged(nameof(IsMiniStrip));
                OnPropertyChanged(nameof(IsCompact));
                OnPropertyChanged(nameof(IsMedium));
                OnPropertyChanged(nameof(IsWide));
                OnPropertyChanged(nameof(BentoColumns));
            }
        }
    }

    public bool IsMiniStrip => _layoutMode == DashboardLayoutMode.MiniStrip;
    public bool IsCompact => _layoutMode == DashboardLayoutMode.Compact;
    public bool IsMedium => _layoutMode == DashboardLayoutMode.Medium;
    public bool IsWide => _layoutMode == DashboardLayoutMode.Wide;

    public int BentoColumns => _layoutMode switch
    {
        DashboardLayoutMode.Wide => 3,
        DashboardLayoutMode.Medium => 2,
        _ => 1
    };

    public int CoreMatrixColumns
    {
        get => _coreMatrixColumns;
        private set => SetProperty(ref _coreMatrixColumns, value);
    }

    public PackingDisposition LayoutDisposition
    {
        get => _layoutDisposition;
        private set => SetProperty(ref _layoutDisposition, value);
    }

    public BentoPackingPlan CurrentPackingPlan
    {
        get => _currentPackingPlan;
        private set => SetProperty(ref _currentPackingPlan, value);
    }

    public bool IsPickerOpen
    {
        get => _isPickerOpen;
        private set
        {
            if (SetProperty(ref _isPickerOpen, value))
            {
                OnPropertyChanged(nameof(IsAnyModalOpen));
            }
        }
    }

    public bool IsDetailOpen
    {
        get => _isDetailOpen;
        private set
        {
            if (SetProperty(ref _isDetailOpen, value))
            {
                OnPropertyChanged(nameof(IsAnyModalOpen));
            }
        }
    }

    public bool IsAnyModalOpen => _isPickerOpen || _isDetailOpen;

    public int SamplingIntervalMs
    {
        get => _samplingIntervalMs;
        private set
        {
            if (SetProperty(ref _samplingIntervalMs, value))
            {
                OnPropertyChanged(nameof(IsFastCadence));
                OnPropertyChanged(nameof(IsDefaultCadence));
                OnPropertyChanged(nameof(IsSlowCadence));
            }
        }
    }

    public bool IsFastCadence => _samplingIntervalMs == AppSettings.FastIntervalMs;
    public bool IsDefaultCadence => _samplingIntervalMs == AppSettings.DefaultIntervalMs;
    public bool IsSlowCadence => _samplingIntervalMs == AppSettings.SlowIntervalMs;

    public bool AlwaysOnTop
    {
        get => _alwaysOnTop;
        private set => SetProperty(ref _alwaysOnTop, value);
    }

    public CoreDisplayMode CoreDisplayMode
    {
        get => _coreDisplayMode;
        private set
        {
            if (SetProperty(ref _coreDisplayMode, value))
            {
                OnPropertyChanged(nameof(IsPhysicalCoresMode));
                OnPropertyChanged(nameof(IsLogicalThreadsMode));
            }
        }
    }

    public bool IsPhysicalCoresMode => _coreDisplayMode == CoreDisplayMode.Physical;
    public bool IsLogicalThreadsMode => _coreDisplayMode == CoreDisplayMode.Logical;

    public string UptimeText { get => _uptimeText; private set => SetProperty(ref _uptimeText, value); }
    public string ProcessCountText { get => _processCountText; private set => SetProperty(ref _processCountText, value); }
    public string ThreadCountText { get => _threadCountText; private set => SetProperty(ref _threadCountText, value); }
    public bool IsElevated { get => _isElevated; private set => SetProperty(ref _isElevated, value); }
    public bool HasHardwareSensors { get => _hasHardwareSensors; private set => SetProperty(ref _hasHardwareSensors, value); }

    // CPU
    public string CpuName { get => _cpuName; private set => SetProperty(ref _cpuName, value); }
    public double CpuLoadPercent { get => _cpuLoadPercent; private set => SetProperty(ref _cpuLoadPercent, value); }
    public string CpuLoadText { get => _cpuLoadText; private set => SetProperty(ref _cpuLoadText, value); }
    public MetricSeverity CpuSeverity { get => _cpuSeverity; private set => SetProperty(ref _cpuSeverity, value); }
    public string CpuClockText { get => _cpuClockText; private set => SetProperty(ref _cpuClockText, value); }
    public string CpuTempText { get => _cpuTempText; private set => SetProperty(ref _cpuTempText, value); }
    public MetricSeverity CpuTempSeverity { get => _cpuTempSeverity; private set => SetProperty(ref _cpuTempSeverity, value); }
    public string CpuPowerText { get => _cpuPowerText; private set => SetProperty(ref _cpuPowerText, value); }
    public string CoreCountSummary { get => _coreCountSummary; private set => SetProperty(ref _coreCountSummary, value); }
    public double?[] CpuHistory { get => _cpuHistory; private set => SetProperty(ref _cpuHistory, value); }

    // GPU
    public string GpuName { get => _gpuName; private set => SetProperty(ref _gpuName, value); }
    public double? GpuUtilPercent { get => _gpuUtilPercent; private set => SetProperty(ref _gpuUtilPercent, value); }
    public string GpuUtilText { get => _gpuUtilText; private set => SetProperty(ref _gpuUtilText, value); }
    public MetricSeverity GpuSeverity { get => _gpuSeverity; private set => SetProperty(ref _gpuSeverity, value); }
    public string GpuClockText { get => _gpuClockText; private set => SetProperty(ref _gpuClockText, value); }
    public string GpuTempText { get => _gpuTempText; private set => SetProperty(ref _gpuTempText, value); }
    public MetricSeverity GpuTempSeverity { get => _gpuTempSeverity; private set => SetProperty(ref _gpuTempSeverity, value); }
    public string GpuHotspotTempText { get => _gpuHotspotTempText; private set => SetProperty(ref _gpuHotspotTempText, value); }
    public string GpuPowerText { get => _gpuPowerText; private set => SetProperty(ref _gpuPowerText, value); }
    public string GpuVramText { get => _gpuVramText; private set => SetProperty(ref _gpuVramText, value); }
    public string GpuSharedMemText { get => _gpuSharedMemText; private set => SetProperty(ref _gpuSharedMemText, value); }
    public double?[] GpuHistory { get => _gpuHistory; private set => SetProperty(ref _gpuHistory, value); }

    // Memory
    public double MemoryUsedPercent { get => _memoryUsedPercent; private set => SetProperty(ref _memoryUsedPercent, value); }
    public string MemoryPercentText { get => _memoryPercentText; private set => SetProperty(ref _memoryPercentText, value); }
    public MetricSeverity MemorySeverity { get => _memorySeverity; private set => SetProperty(ref _memorySeverity, value); }
    public string MemoryUsedTotalText { get => _memoryUsedTotalText; private set => SetProperty(ref _memoryUsedTotalText, value); }
    public string MemoryAvailableText { get => _memoryAvailableText; private set => SetProperty(ref _memoryAvailableText, value); }
    public string MemoryCommittedText { get => _memoryCommittedText; private set => SetProperty(ref _memoryCommittedText, value); }
    public string MemoryCachedText { get => _memoryCachedText; private set => SetProperty(ref _memoryCachedText, value); }
    public double?[] MemoryHistory { get => _memoryHistory; private set => SetProperty(ref _memoryHistory, value); }

    // Temperatures
    public bool HasTemperatures => Temperatures.Count > 0;
    public string PeakTempText { get => _peakTempText; private set => SetProperty(ref _peakTempText, value); }
    public MetricSeverity PeakTempSeverity { get => _peakTempSeverity; private set => SetProperty(ref _peakTempSeverity, value); }
    public double PeakTempBarRatio { get => _peakTempBarRatio; private set => SetProperty(ref _peakTempBarRatio, value); }

    // Storage
    public double? StorageActivePercent { get => _storageActivePercent; private set => SetProperty(ref _storageActivePercent, value); }
    public string StorageReadText { get => _storageReadText; private set => SetProperty(ref _storageReadText, value); }
    public string StorageWriteText { get => _storageWriteText; private set => SetProperty(ref _storageWriteText, value); }
    public string StorageActiveText { get => _storageActiveText; private set => SetProperty(ref _storageActiveText, value); }
    public MetricSeverity StorageSeverity { get => _storageSeverity; private set => SetProperty(ref _storageSeverity, value); }
    public double?[] StorageReadHistory { get => _storageReadHistory; private set => SetProperty(ref _storageReadHistory, value); }
    public double?[] StorageWriteHistory { get => _storageWriteHistory; private set => SetProperty(ref _storageWriteHistory, value); }

    // Network
    public string NetworkAdapterName { get => _networkAdapterName; private set => SetProperty(ref _networkAdapterName, value); }
    public string NetworkDownloadText { get => _networkDownloadText; private set => SetProperty(ref _networkDownloadText, value); }
    public string NetworkUploadText { get => _networkUploadText; private set => SetProperty(ref _networkUploadText, value); }
    public string NetworkLinkSpeedText { get => _networkLinkSpeedText; private set => SetProperty(ref _networkLinkSpeedText, value); }
    public bool NetworkIsConnected { get => _networkIsConnected; private set => SetProperty(ref _networkIsConnected, value); }
    public string NetworkStatusText { get => _networkStatusText; private set => SetProperty(ref _networkStatusText, value); }
    public double?[] NetworkDownloadHistory { get => _networkDownloadHistory; private set => SetProperty(ref _networkDownloadHistory, value); }
    public double?[] NetworkUploadHistory { get => _networkUploadHistory; private set => SetProperty(ref _networkUploadHistory, value); }

    // Power & Cooling
    public string PowerCpuText { get => _powerCpuText; private set => SetProperty(ref _powerCpuText, value); }
    public string PowerGpuText { get => _powerGpuText; private set => SetProperty(ref _powerGpuText, value); }
    public string PowerTotalText { get => _powerTotalText; private set => SetProperty(ref _powerTotalText, value); }
    public string ThermalsPowerMicroWattText { get => _thermalsPowerMicroWattText; private set => SetProperty(ref _thermalsPowerMicroWattText, value); }
    public bool HasFans => Fans.Count > 0;
    public string FansSummaryText { get => _fansSummaryText; private set => SetProperty(ref _fansSummaryText, value); }
    public bool BatteryIsPresent { get => _batteryIsPresent; private set => SetProperty(ref _batteryIsPresent, value); }
    public string BatteryChargeText { get => _batteryChargeText; private set => SetProperty(ref _batteryChargeText, value); }
    public string BatteryPowerText { get => _batteryPowerText; private set => SetProperty(ref _batteryPowerText, value); }
    public string BatteryStatusText { get => _batteryStatusText; private set => SetProperty(ref _batteryStatusText, value); }
    public string BatterySummaryText { get => _batterySummaryText; private set => SetProperty(ref _batterySummaryText, value); }

    // NPU
    public bool HasNpu { get => _hasNpu; private set => SetProperty(ref _hasNpu, value); }
    public string NpuName { get => _npuName; private set => SetProperty(ref _npuName, value); }
    public double? NpuUtilPercent { get => _npuUtilPercent; private set => SetProperty(ref _npuUtilPercent, value); }
    public string NpuUtilText { get => _npuUtilText; private set => SetProperty(ref _npuUtilText, value); }
    public MetricSeverity NpuSeverity { get => _npuSeverity; private set => SetProperty(ref _npuSeverity, value); }
    public double?[] NpuHistory { get => _npuHistory; private set => SetProperty(ref _npuHistory, value); }

    // Hover tooltips preserving full telemetry when tiles collapse to Compact/Micro density
    public string CpuTileTooltip { get => _cpuTileTooltip; private set => SetProperty(ref _cpuTileTooltip, value); }
    public string GpuTileTooltip { get => _gpuTileTooltip; private set => SetProperty(ref _gpuTileTooltip, value); }
    public string MemoryTileTooltip { get => _memoryTileTooltip; private set => SetProperty(ref _memoryTileTooltip, value); }
    public string ThermalsPowerTileTooltip { get => _thermalsPowerTileTooltip; private set => SetProperty(ref _thermalsPowerTileTooltip, value); }
    public string StorageTileTooltip { get => _storageTileTooltip; private set => SetProperty(ref _storageTileTooltip, value); }
    public string NetworkTileTooltip { get => _networkTileTooltip; private set => SetProperty(ref _networkTileTooltip, value); }
    public string NpuTileTooltip { get => _npuTileTooltip; private set => SetProperty(ref _npuTileTooltip, value); }

    /// <summary>
    /// Captures a single hardware telemetry tick (and refreshes the active process modal if one is open).
    /// </summary>
    public async Task SampleOnceAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        if (!await TryEnterGateAsync(_sampleGate, ct))
        {
            return;
        }

        try
        {
            if (_disposed)
            {
                return;
            }

            SystemTelemetrySnapshot snapshot = await _telemetryProvider.SampleAsync(ct);
            if (_disposed)
            {
                return;
            }

            ApplyTelemetrySnapshot(snapshot);

            // Poll per-process telemetry strictly on demand while a modal is open
            if (_isPickerOpen || _isDetailOpen)
            {
                if (await TryEnterGateAsync(_processGate, ct))
                {
                    try
                    {
                        if (_isPickerOpen)
                        {
                            await ProcessPicker.RefreshAsync(ct);
                        }
                        else if (_isDetailOpen)
                        {
                            await ProcessDetail.RefreshAsync(ct);
                        }
                    }
                    finally
                    {
                        SafeReleaseGate(_processGate);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during cancellation/shutdown
        }
        catch (ObjectDisposedException)
        {
            // Expected if disposed mid-tick
        }
        finally
        {
            SafeReleaseGate(_sampleGate);
        }
    }

    /// <summary>
    /// Starts the background sampling loop on the current synchronization context.
    /// </summary>
    public void StartPolling()
    {
        if (_disposed || _pollingCts is not null)
        {
            return;
        }

        _pollingCts = new CancellationTokenSource();
        CancellationToken token = _pollingCts.Token;
        _pollingTask = PollLoopAsync(token);
        _ = _pollingTask.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Stops any active background polling loop cleanly.
    /// </summary>
    public void StopPolling()
    {
        CancellationTokenSource? cts = _pollingCts;
        Task? pollingTask = _pollingTask;
        _pollingCts = null;
        _pollingTask = null;

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions on teardown
            }
            finally
            {
                cts.Dispose();
            }
        }

        if (pollingTask is not null && !pollingTask.IsCompleted)
        {
            _ = pollingTask.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    /// <summary>
    /// Applies updated display, unit, threshold, history-window, and tile-visibility preferences live.
    /// </summary>
    public void ApplyPreferences(AppSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);

        Settings.TemperatureUnit = source.TemperatureUnit;
        Settings.NetworkUnit = source.NetworkUnit;
        Settings.HistoryWindowSeconds = AppSettings.NormalizeHistoryWindowSeconds(source.HistoryWindowSeconds);
        Settings.WarmTempC = source.WarmTempC;
        Settings.HotTempC = source.HotTempC;
        Settings.WarmLoadPercent = source.WarmLoadPercent;
        Settings.HotLoadPercent = source.HotLoadPercent;
        Settings.HiddenTiles = AppSettings.NormalizeHiddenTiles(source.HiddenTiles);
        Settings.ShowSparklineFill = source.ShowSparklineFill;
        Settings.ShowHeatmapGlow = source.ShowHeatmapGlow;
        Settings.CoreDisplayMode = source.CoreDisplayMode;

        ShowSparklineFill = Settings.ShowSparklineFill;
        ShowHeatmapGlow = Settings.ShowHeatmapGlow;
        CoreDisplayMode = Settings.CoreDisplayMode;

        HistoryStore.ResizeForWindow(Settings.HistoryWindowSeconds, _samplingIntervalMs);
        RefreshHistoriesFromStore();
        VisibleTiles = Settings.ResolveVisibleTiles(_hasNpu);

        if (_latestSnapshot is not null)
        {
            ApplyTelemetrySnapshot(_latestSnapshot, recordHistory: false);
        }
        else
        {
            UpdatePackingPlan();
        }

        // Force WPF severity-to-brush bindings to re-evaluate after theme/accent palette changes
        OnPropertyChanged(nameof(CpuSeverity));
        OnPropertyChanged(nameof(CpuTempSeverity));
        OnPropertyChanged(nameof(GpuSeverity));
        OnPropertyChanged(nameof(GpuTempSeverity));
        OnPropertyChanged(nameof(MemorySeverity));
        OnPropertyChanged(nameof(PeakTempSeverity));
        OnPropertyChanged(nameof(StorageSeverity));
        OnPropertyChanged(nameof(NpuSeverity));
    }

    /// <summary>
    /// Clears all buffered sparkline history series immediately.
    /// </summary>
    public void ClearHistory()
    {
        HistoryStore.Clear();
        RefreshHistoriesFromStore();
    }

    /// <summary>
    /// Pauses or resumes live background telemetry polling.
    /// </summary>
    public void TogglePausePolling()
    {
        if (IsPollingPaused)
        {
            IsPollingPaused = false;
            StartPolling();
        }
        else
        {
            IsPollingPaused = true;
            StopPolling();
        }
    }

    /// <summary>
    /// Applies a pre-sampled snapshot pushed by a remote streaming agent without running local polling.
    /// </summary>
    public void ApplyExternalSnapshot(SystemTelemetrySnapshot snapshot)
    {
        if (_disposed || snapshot is null || _isPollingPaused)
        {
            return;
        }

        ApplyTelemetrySnapshot(snapshot, recordHistory: true);
    }

    /// <summary>
    /// Updates cadence and history buffer capacity for secondary/remote panes without duplicating settings writes.
    /// </summary>
    public void SyncCadenceFromWorkspace(int ms)
    {
        int normalized = AppSettings.NormalizeSamplingIntervalMs(ms);
        SamplingIntervalMs = normalized;
        Settings.SamplingIntervalMs = normalized;
        HistoryStore.ResizeForInterval(normalized);
        RefreshHistoriesFromStore();
    }

    /// <summary>
    /// Updates the sampling cadence (0.5s, 1s, or 2s), resizes the 60s history window, and persists settings.
    /// </summary>
    public void SetSamplingInterval(int ms)
    {
        int normalized = AppSettings.NormalizeSamplingIntervalMs(ms);
        bool changed = normalized != _samplingIntervalMs;

        SamplingIntervalMs = normalized;
        Settings.SamplingIntervalMs = normalized;
        HistoryStore.ResizeForInterval(normalized);
        RefreshHistoriesFromStore();
        _settingsStore.Save(Settings);

        if (changed && _pollingCts is not null)
        {
            StopPolling();
            StartPolling();
        }
    }

    /// <summary>
    /// Toggles the Always-on-Top state and persists settings.
    /// </summary>
    public void ToggleAlwaysOnTop()
    {
        AlwaysOnTop = !AlwaysOnTop;
        Settings.AlwaysOnTop = AlwaysOnTop;
        _settingsStore.Save(Settings);
    }

    /// <summary>
    /// Switches the Core Matrix between Physical Cores and Logical Threads while preserving rolling history.
    /// </summary>
    public void SetCoreDisplayMode(CoreDisplayMode mode)
    {
        if (!Enum.IsDefined(mode))
        {
            mode = CoreDisplayMode.Physical;
        }

        CoreDisplayMode = mode;
        Settings.CoreDisplayMode = mode;
        _settingsStore.Save(Settings);

        if (_latestSnapshot is not null)
        {
            RefreshCoreTiles(_latestSnapshot);
        }
    }

    /// <summary>
    /// Opens the Ctrl+P Process Picker modal, performs an immediate progressive snapshot (&lt;= 50 ms),
    /// and schedules a fast ~250 ms follow-up delta tick so CPU % and Disk I/O populate rapidly.
    /// </summary>
    public async Task OpenProcessPickerAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        CancelPickerFollowUp();
        IsDetailOpen = false;
        IsPickerOpen = true;

        if (!await TryEnterGateAsync(_processGate, ct))
        {
            return;
        }

        bool needsFastDeltaFollowUp = false;
        try
        {
            if (!_disposed && _isPickerOpen)
            {
                await ProcessPicker.RefreshAsync(ct);
                // If initial progressive snapshot returned baseline zeroes, schedule a fast ~250 ms delta pass
                needsFastDeltaFollowUp = _isPickerOpen &&
                    ProcessPicker.FilteredProcesses.Count > 0 &&
                    ProcessPicker.FilteredProcesses.All(r => r.CpuPercent <= 0.0 && r.DiskBytesPerSec <= 0.0);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during modal dismissal/shutdown
        }
        catch (ObjectDisposedException)
        {
            // Expected if disposed mid-refresh
        }
        finally
        {
            SafeReleaseGate(_processGate);
        }

        if (needsFastDeltaFollowUp && !_disposed && _isPickerOpen)
        {
            SchedulePickerFastFollowUp();
        }
    }

    private void SchedulePickerFastFollowUp()
    {
        CancelPickerFollowUp();
        var cts = new CancellationTokenSource();
        _pickerFollowUpCts = cts;
        CancellationToken followCt = cts.Token;

        _ = RunPickerFastFollowUpAsync(followCt);
    }

    private async Task RunPickerFastFollowUpAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(250, ct);
            if (_disposed || !_isPickerOpen || ct.IsCancellationRequested)
            {
                return;
            }

            if (!await TryEnterGateAsync(_processGate, ct))
            {
                return;
            }

            try
            {
                if (!_disposed && _isPickerOpen)
                {
                    await ProcessPicker.RefreshAsync(ct);
                }
            }
            finally
            {
                SafeReleaseGate(_processGate);
            }
        }
        catch (OperationCanceledException)
        {
            // Modal closed before follow-up tick elapsed
        }
        catch (ObjectDisposedException)
        {
            // Disposed before follow-up tick elapsed
        }
    }

    private void CancelPickerFollowUp()
    {
        CancellationTokenSource? cts = _pickerFollowUpCts;
        _pickerFollowUpCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
        }
    }

    /// <summary>
    /// Transitions to the read-only Process Detail modal for <paramref name="pid"/>.
    /// </summary>
    public async Task OpenProcessDetailAsync(int pid, CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        ProcessMetricsSnapshot? known = ProcessPicker.FilteredProcesses
            .FirstOrDefault(r => r.Pid == pid)?.Snapshot;

        IsPickerOpen = false;
        IsDetailOpen = true;

        if (!await TryEnterGateAsync(_processGate, ct))
        {
            return;
        }

        try
        {
            if (!_disposed && _isDetailOpen)
            {
                await ProcessDetail.LoadAsync(pid, known, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected during modal dismissal/shutdown
        }
        catch (ObjectDisposedException)
        {
            // Expected if disposed mid-load
        }
        finally
        {
            SafeReleaseGate(_processGate);
        }
    }

    /// <summary>
    /// Closes whichever modal overlay is currently active.
    /// </summary>
    public void CloseActiveModal()
    {
        CancelPickerFollowUp();
        if (IsDetailOpen)
        {
            IsDetailOpen = false;
            return;
        }

        if (IsPickerOpen)
        {
            IsPickerOpen = false;
        }
    }

    /// <summary>
    /// Updates the active responsive breakpoint and core matrix column count for <paramref name="width"/>.
    /// </summary>
    public void UpdateViewportWidth(double width)
    {
        UpdateViewportSize(width, _viewportHeight);
    }

    /// <summary>
    /// Updates the active responsive layout mode, aspect-ratio packing plan, and core matrix columns
    /// for the dashboard content surface bounds (<paramref name="width"/> x <paramref name="height"/>).
    /// </summary>
    public void UpdateViewportSize(double width, double height)
    {
        _viewportWidth = double.IsFinite(width) && width > 0 ? width : 1240.0;
        _viewportHeight = double.IsFinite(height) && height > 0 ? height : 720.0;
        _contentSurfaceWidth = _viewportWidth;
        _contentSurfaceHeight = _viewportHeight;
        LayoutMode = LayoutModeResolver.Resolve(_viewportWidth);
        UpdatePackingPlan();
        UpdateCoreMatrixColumnCount();
    }

    /// <summary>
    /// Refreshes the packing plan from the actual rendered dashboard surface size without altering
    /// the window-width-driven <see cref="LayoutMode"/> breakpoint.
    /// </summary>
    public void UpdateContentSurfaceSize(double width, double height)
    {
        _contentSurfaceWidth = double.IsFinite(width) && width > 0 ? width : _viewportWidth;
        _contentSurfaceHeight = double.IsFinite(height) && height > 0 ? height : _viewportHeight;
        UpdatePackingPlan();
    }

    /// <summary>
    /// Persists normal (non-minimized) window bounds without altering other settings.
    /// </summary>
    public void SaveWindowBounds(double left, double top, double width, double height)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top) ||
            !double.IsFinite(width) || !double.IsFinite(height))
        {
            return;
        }

        Settings.WindowLeft = left;
        Settings.WindowTop = top;
        Settings.WindowWidth = Math.Max(WindowBoundsClamper.MinWidth, width);
        Settings.WindowHeight = Math.Max(WindowBoundsClamper.MinHeight, height);
        _settingsStore.Save(Settings);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelPickerFollowUp();
        StopPolling();
        _sampleGate.Dispose();
        _processGate.Dispose();
    }

    private static async Task<bool> TryEnterGateAsync(SemaphoreSlim gate, CancellationToken ct)
    {
        try
        {
            await gate.WaitAsync(ct);
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static void SafeReleaseGate(SemaphoreSlim gate)
    {
        try
        {
            gate.Release();
        }
        catch (ObjectDisposedException)
        {
            // Ignore release after disposal
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            await SampleOnceAsync(ct);

            while (!ct.IsCancellationRequested && !_disposed)
            {
                await Task.Delay(_samplingIntervalMs, ct);

                if (ct.IsCancellationRequested || _disposed)
                {
                    break;
                }

                await SampleOnceAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on StopPolling / Dispose
        }
        catch (ObjectDisposedException)
        {
            // Expected on Dispose
        }
    }

    private void ApplyTelemetrySnapshot(SystemTelemetrySnapshot snapshot, bool recordHistory = true)
    {
        _latestSnapshot = snapshot;
        if (recordHistory)
        {
            HistoryStore.RecordSnapshot(snapshot);
        }

        TemperatureUnit tempUnit = Settings.TemperatureUnit;
        NetworkUnit netUnit = Settings.NetworkUnit;
        double warmTemp = Settings.WarmTempC;
        double hotTemp = Settings.HotTempC;
        double warmLoad = Settings.WarmLoadPercent;
        double hotLoad = Settings.HotLoadPercent;

        // System metadata
        UptimeText = TelemetryFormatter.Uptime(snapshot.Uptime);
        ProcessCountText = snapshot.ProcessCount > 0
            ? snapshot.ProcessCount.ToString("N0", CultureInfo.InvariantCulture)
            : TelemetryFormatter.Unavailable;
        ThreadCountText = snapshot.ThreadCount > 0
            ? snapshot.ThreadCount.ToString("N0", CultureInfo.InvariantCulture)
            : TelemetryFormatter.Unavailable;
        IsElevated = snapshot.IsElevated;
        HasHardwareSensors = snapshot.HasHardwareSensors;

        // CPU
        CpuTelemetry cpu = snapshot.Cpu;
        CpuName = string.IsNullOrWhiteSpace(cpu.Name) ? "CPU" : cpu.Name;
        CpuLoadPercent = Math.Clamp(cpu.TotalLoadPercent, 0.0, 100.0);
        CpuLoadText = TelemetryFormatter.Percent(CpuLoadPercent);
        CpuSeverity = ThermalThresholdClassifier.ClassifyLoad(CpuLoadPercent, warmLoad, hotLoad);
        CpuClockText = TelemetryFormatter.FrequencyMHz(cpu.ClockMHz);
        CpuTempText = TelemetryFormatter.Temperature(cpu.PackageTempC, tempUnit);
        CpuTempSeverity = ThermalThresholdClassifier.ClassifyTemperature(cpu.PackageTempC, warmTemp, hotTemp);
        CpuPowerText = TelemetryFormatter.Watts(cpu.PowerWatts);
        CoreCountSummary = cpu.PhysicalCoreCount > 0 && cpu.LogicalThreadCount > 0
            ? $"{cpu.PhysicalCoreCount}C / {cpu.LogicalThreadCount}T"
            : TelemetryFormatter.Unavailable;

        RefreshCoreTiles(snapshot);

        // GPU
        GpuTelemetry gpu = snapshot.Gpu;
        GpuName = string.IsNullOrWhiteSpace(gpu.Name) ? "GPU" : gpu.Name;
        GpuUtilPercent = gpu.UtilizationPercent;
        GpuUtilText = TelemetryFormatter.Percent(gpu.UtilizationPercent);
        GpuSeverity = ThermalThresholdClassifier.ClassifyLoad(gpu.UtilizationPercent, warmLoad, hotLoad);
        GpuClockText = TelemetryFormatter.FrequencyMHz(gpu.CoreClockMHz);
        GpuTempText = TelemetryFormatter.Temperature(gpu.TemperatureC, tempUnit);
        GpuTempSeverity = ThermalThresholdClassifier.ClassifyTemperature(gpu.TemperatureC, warmTemp, hotTemp);
        GpuHotspotTempText = TelemetryFormatter.Temperature(gpu.HotspotTempC, tempUnit);
        GpuPowerText = TelemetryFormatter.GpuPower(gpu.PowerWatts, gpu.IsSharedPackagePower, compact: false);
        GpuVramText = FormatVram(gpu.VramUsedMB, gpu.VramTotalMB);
        GpuSharedMemText = TelemetryFormatter.Megabytes(gpu.SharedMemoryUsedMB);

        // Memory
        MemoryTelemetry mem = snapshot.Memory;
        MemoryUsedPercent = Math.Clamp(mem.UsedPercent, 0.0, 100.0);
        MemoryPercentText = TelemetryFormatter.Percent(MemoryUsedPercent);
        MemorySeverity = ThermalThresholdClassifier.ClassifyLoad(MemoryUsedPercent, warmLoad, hotLoad);
        MemoryUsedTotalText = mem.TotalGB > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{mem.UsedGB:0.0} / {mem.TotalGB:0.0} GB")
            : TelemetryFormatter.Unavailable;
        MemoryAvailableText = mem.AvailableGB >= 0 && mem.TotalGB > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{mem.AvailableGB:0.0} GB")
            : TelemetryFormatter.Unavailable;
        MemoryCommittedText = FormatCommitted(mem.CommittedGB, mem.CommitLimitGB);
        MemoryCachedText = mem.CachedGB is double cached && double.IsFinite(cached) && cached >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"{cached:0.0} GB")
            : TelemetryFormatter.Unavailable;

        // Temperatures (update in-place to prevent per-second ItemsControl visual container rebuilds)
        double? maxTemp = cpu.PackageTempC;
        int tempCount = snapshot.Temperatures.Count;
        int commonTemps = Math.Min(Temperatures.Count, tempCount);
        for (int i = 0; i < commonTemps; i++)
        {
            TemperatureReading reading = snapshot.Temperatures[i];
            Temperatures[i].Update(reading, tempUnit, warmTemp, hotTemp);
            if (double.IsFinite(reading.TemperatureC))
            {
                maxTemp = maxTemp is null ? reading.TemperatureC : Math.Max(maxTemp.Value, reading.TemperatureC);
            }
        }
        for (int i = commonTemps; i < tempCount; i++)
        {
            TemperatureReading reading = snapshot.Temperatures[i];
            Temperatures.Add(new TemperatureItemViewModel(reading, tempUnit, warmTemp, hotTemp));
            if (double.IsFinite(reading.TemperatureC))
            {
                maxTemp = maxTemp is null ? reading.TemperatureC : Math.Max(maxTemp.Value, reading.TemperatureC);
            }
        }
        for (int i = Temperatures.Count - 1; i >= tempCount; i--)
        {
            Temperatures.RemoveAt(i);
        }

        if (gpu.TemperatureC is double gpuT && double.IsFinite(gpuT))
        {
            maxTemp = maxTemp is null ? gpuT : Math.Max(maxTemp.Value, gpuT);
        }

        _peakTemperatureC = maxTemp;
        OnPropertyChanged(nameof(HasTemperatures));
        PeakTempText = TelemetryFormatter.Temperature(maxTemp, tempUnit);
        PeakTempSeverity = ThermalThresholdClassifier.ClassifyTemperature(maxTemp, warmTemp, hotTemp);
        PeakTempBarRatio = ThermalThresholdClassifier.ComputeThermalBarRatio(maxTemp);

        // Storage
        StorageTelemetry storage = snapshot.Storage;
        StorageReadText = TelemetryFormatter.BytesPerSec(storage.TotalReadBytesPerSec);
        StorageWriteText = TelemetryFormatter.BytesPerSec(storage.TotalWriteBytesPerSec);
        StorageActivePercent = storage.MaxActivePercent;
        StorageActiveText = TelemetryFormatter.Percent(storage.MaxActivePercent);
        StorageSeverity = ThermalThresholdClassifier.ClassifyLoad(storage.MaxActivePercent, warmLoad, hotLoad);

        int driveCount = storage.Drives.Count;
        int commonDrives = Math.Min(StorageDrives.Count, driveCount);
        for (int i = 0; i < commonDrives; i++)
        {
            StorageDrives[i].Update(storage.Drives[i], tempUnit, warmTemp, hotTemp);
        }
        for (int i = commonDrives; i < driveCount; i++)
        {
            StorageDrives.Add(new StorageDriveItemViewModel(storage.Drives[i], tempUnit, warmTemp, hotTemp));
        }
        for (int i = StorageDrives.Count - 1; i >= driveCount; i--)
        {
            StorageDrives.RemoveAt(i);
        }

        // Network
        NetworkTelemetry net = snapshot.Network;
        NetworkAdapterName = string.IsNullOrWhiteSpace(net.AdapterName)
            ? TelemetryFormatter.Unavailable
            : net.AdapterName;
        NetworkDownloadText = TelemetryFormatter.NetworkRate(net.DownloadBytesPerSec, netUnit);
        NetworkUploadText = TelemetryFormatter.NetworkRate(net.UploadBytesPerSec, netUnit);
        NetworkLinkSpeedText = string.IsNullOrWhiteSpace(net.LinkSpeedText)
            ? TelemetryFormatter.Unavailable
            : net.LinkSpeedText!;
        NetworkIsConnected = net.IsConnected;
        NetworkStatusText = net.IsConnected ? "Connected" : "Disconnected";

        // Power & Cooling
        PowerCoolingTelemetry power = snapshot.PowerCooling;
        PowerCpuText = TelemetryFormatter.Watts(power.CpuPowerWatts ?? cpu.PowerWatts);
        PowerGpuText = TelemetryFormatter.GpuPower(power.GpuPowerWatts ?? gpu.PowerWatts, gpu.IsSharedPackagePower, compact: true);
        PowerTotalText = TelemetryFormatter.Watts(power.TotalSystemWatts);
        ThermalsPowerMicroWattText = PowerTotalText != TelemetryFormatter.Unavailable
            ? PowerTotalText
            : PowerCpuText;

        int fanCount = power.Fans.Count;
        int commonFans = Math.Min(Fans.Count, fanCount);
        for (int i = 0; i < commonFans; i++)
        {
            Fans[i].Update(power.Fans[i]);
        }
        for (int i = commonFans; i < fanCount; i++)
        {
            Fans.Add(new FanItemViewModel(power.Fans[i]));
        }
        for (int i = Fans.Count - 1; i >= fanCount; i--)
        {
            Fans.RemoveAt(i);
        }

        OnPropertyChanged(nameof(HasFans));
        FansSummaryText = Fans.Count > 0
            ? Fans[0].RpmText
            : TelemetryFormatter.Unavailable;

        BatteryTelemetry bat = power.Battery;
        BatteryIsPresent = bat.IsPresent;
        BatteryChargeText = bat.IsPresent ? TelemetryFormatter.Percent(bat.ChargePercent) : TelemetryFormatter.Unavailable;
        BatteryPowerText = bat.IsPresent && bat.PowerWatts is double bw
            ? TelemetryFormatter.Watts(Math.Abs(bw))
            : TelemetryFormatter.Unavailable;
        BatteryStatusText = bat.IsPresent && !string.IsNullOrWhiteSpace(bat.StatusText)
            ? bat.StatusText!
            : (bat.IsPresent ? (bat.IsCharging == true ? "Charging" : "Discharging") : "AC Power");
        BatterySummaryText = bat.IsPresent
            ? $"{BatteryChargeText} ({BatteryStatusText})"
            : "AC / Desktop";

        // NPU
        NpuTelemetry npu = snapshot.Npu;
        HasNpu = npu.IsAvailable;
        NpuName = npu.IsAvailable && !string.IsNullOrWhiteSpace(npu.Name) ? npu.Name! : "NPU / AI Accelerator";
        NpuUtilPercent = npu.IsAvailable ? npu.UtilizationPercent : null;
        NpuUtilText = npu.IsAvailable ? TelemetryFormatter.Percent(npu.UtilizationPercent) : TelemetryFormatter.Unavailable;
        NpuSeverity = npu.IsAvailable ? ThermalThresholdClassifier.ClassifyLoad(npu.UtilizationPercent, warmLoad, hotLoad) : MetricSeverity.Unknown;

        VisibleTiles = Settings.ResolveVisibleTiles(_hasNpu);
        RefreshHistoriesFromStore();
        UpdatePackingPlan();
        UpdateTileTooltips();

        if (recordHistory)
        {
            SnapshotApplied?.Invoke(this, snapshot);
        }
    }

    private void UpdatePackingPlan()
    {
        bool allowMiniStrip = _layoutMode == DashboardLayoutMode.MiniStrip;
        IReadOnlyList<DashboardTileId> visible = Settings.ResolveVisibleTiles(_hasNpu);
        VisibleTiles = visible;
        BentoPackingPlan plan = BentoGridPackingSolver.SolveVisible(_contentSurfaceWidth, _contentSurfaceHeight, visible, allowMiniStrip);
        CurrentPackingPlan = plan;
        LayoutDisposition = plan.Disposition;
    }

    private void UpdateTileTooltips()
    {
        bool isSharedApuGpuPower = _latestSnapshot is not null
            && (_latestSnapshot.PowerCooling.GpuPowerWatts ?? _latestSnapshot.Gpu.PowerWatts) is null
            && _latestSnapshot.Gpu.IsSharedPackagePower;

        string gpuPowerTooltipText = isSharedApuGpuPower
            ? $"Shared with CPU Package ({PowerCpuText})"
            : GpuPowerText;

        CpuTileTooltip = $"{CpuName} ({CoreCountSummary})\nLoad: {CpuLoadText}  •  Clock: {CpuClockText}  •  Temp: {CpuTempText}  •  Power: {CpuPowerText}";
        GpuTileTooltip = $"{GpuName}\nUtil: {GpuUtilText}  •  Temp: {GpuTempText} (Hotspot: {GpuHotspotTempText})\nClock: {GpuClockText}  •  Power: {gpuPowerTooltipText}\nVRAM: {GpuVramText}  •  Shared: {GpuSharedMemText}";
        MemoryTileTooltip = $"Memory: {MemoryPercentText} ({MemoryUsedTotalText})\nAvailable: {MemoryAvailableText}  •  Committed: {MemoryCommittedText}  •  Cached: {MemoryCachedText}";

        string tempLines = Temperatures.Count > 0
            ? string.Join("\n", Temperatures.Select(t => $"  {t.Source} • {t.Label}: {t.TempText}"))
            : "  No thermal sensors exposed (—)";
        string fanLines = Fans.Count > 0
            ? string.Join(", ", Fans.Select(f => $"{f.Name}: {f.RpmText}"))
            : TelemetryFormatter.Unavailable;
        ThermalsPowerTileTooltip = $"Thermals & Power (Peak {PeakTempText})\nCPU: {PowerCpuText}  •  GPU: {gpuPowerTooltipText}  •  System: {PowerTotalText}\nSensors:\n{tempLines}\nFans: {fanLines}\nBattery: {BatterySummaryText} ({BatteryPowerText})";

        string driveLines = StorageDrives.Count > 0
            ? "\n" + string.Join("\n", StorageDrives.Select(d => $"  {d.Name}: Active {d.ActiveText} • {d.TempText}"))
            : string.Empty;
        StorageTileTooltip = $"Storage (Active {StorageActiveText})\nRead: {StorageReadText}  •  Write: {StorageWriteText}{driveLines}";

        NetworkTileTooltip = $"Network ({NetworkStatusText})\nDown: {NetworkDownloadText}  •  Up: {NetworkUploadText}\nAdapter: {NetworkAdapterName}  •  Link: {NetworkLinkSpeedText}";
        NpuTileTooltip = $"{NpuName}\nUtilization: {NpuUtilText}";
    }

    private void RefreshCoreTiles(SystemTelemetrySnapshot snapshot)
    {
        IReadOnlyList<CoreSample> sourceCores;
        if (_coreDisplayMode == CoreDisplayMode.Physical)
        {
            sourceCores = snapshot.Cpu.PhysicalCores is { Count: > 0 } phys
                ? phys
                : CoreAggregator.AggregatePhysicalCores(snapshot.Cpu.LogicalThreads, snapshot.Cpu.PhysicalCoreCount);
        }
        else
        {
            sourceCores = snapshot.Cpu.LogicalThreads ?? Array.Empty<CoreSample>();
        }

        if (CoreTiles.Count != sourceCores.Count)
        {
            CoreTiles.Clear();
            for (int i = 0; i < sourceCores.Count; i++)
            {
                var tile = new CoreTileViewModel();
                tile.Update(
                    sourceCores[i],
                    HistoryStore.GetCoreHistory(_coreDisplayMode, sourceCores[i].Index),
                    Settings.TemperatureUnit,
                    Settings.WarmLoadPercent,
                    Settings.HotLoadPercent,
                    Settings.ShowHeatmapGlow);
                CoreTiles.Add(tile);
            }
        }
        else
        {
            for (int i = 0; i < sourceCores.Count; i++)
            {
                CoreTiles[i].Update(
                    sourceCores[i],
                    HistoryStore.GetCoreHistory(_coreDisplayMode, sourceCores[i].Index),
                    Settings.TemperatureUnit,
                    Settings.WarmLoadPercent,
                    Settings.HotLoadPercent,
                    Settings.ShowHeatmapGlow);
            }
        }

        UpdateCoreMatrixColumnCount();
    }

    private void UpdateCoreMatrixColumnCount()
    {
        CoreMatrixColumns = LayoutModeResolver.ResolveCoreMatrixColumns(_viewportWidth, CoreTiles.Count);
    }

    private void RefreshHistoriesFromStore()
    {
        CpuHistory = HistoryStore.GetCpuHistory();
        GpuHistory = HistoryStore.GetGpuHistory();
        MemoryHistory = HistoryStore.GetMemoryHistory();
        StorageReadHistory = HistoryStore.GetStorageReadHistory();
        StorageWriteHistory = HistoryStore.GetStorageWriteHistory();
        NetworkDownloadHistory = HistoryStore.GetNetworkDownloadHistory();
        NetworkUploadHistory = HistoryStore.GetNetworkUploadHistory();
        NpuHistory = HistoryStore.GetNpuHistory();
    }

    private static string FormatVram(double? usedMb, double? totalMb)
    {
        string used = TelemetryFormatter.Megabytes(usedMb);
        if (used == TelemetryFormatter.Unavailable)
        {
            return TelemetryFormatter.Unavailable;
        }

        string total = TelemetryFormatter.Megabytes(totalMb);
        return total == TelemetryFormatter.Unavailable ? used : $"{used} / {total}";
    }

    private static string FormatCommitted(double? committedGb, double? limitGb)
    {
        if (committedGb is not double c || !double.IsFinite(c) || c < 0)
        {
            return TelemetryFormatter.Unavailable;
        }

        if (limitGb is double l && double.IsFinite(l) && l > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{c:0.0} / {l:0.0} GB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{c:0.0} GB");
    }
}
