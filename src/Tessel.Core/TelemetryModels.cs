namespace Tessel.Core;

/// <summary>
/// Sampling snapshot for a single physical core or logical thread.
/// </summary>
public sealed record CoreSample(
    int Index,
    string Label,
    double LoadPercent,
    double? ClockMHz,
    double? TemperatureC,
    double? PowerWatts = null);

/// <summary>
/// Aggregate and per-core CPU telemetry for a single polling tick.
/// </summary>
public sealed record CpuTelemetry(
    string Name,
    double TotalLoadPercent,
    double? ClockMHz,
    double? PackageTempC,
    double? PowerWatts,
    int PhysicalCoreCount,
    int LogicalThreadCount,
    IReadOnlyList<CoreSample> LogicalThreads,
    IReadOnlyList<CoreSample> PhysicalCores);

/// <summary>
/// Primary GPU telemetry for a single polling tick.
/// </summary>
public sealed record GpuTelemetry(
    string Name,
    double? UtilizationPercent,
    double? CoreClockMHz,
    double? TemperatureC,
    double? HotspotTempC,
    double? PowerWatts,
    double? VramUsedMB,
    double? VramTotalMB,
    double? SharedMemoryUsedMB,
    bool IsSharedPackagePower = false);

/// <summary>
/// System RAM utilization and commit/cache breakdown.
/// </summary>
public sealed record MemoryTelemetry(
    double UsedGB,
    double TotalGB,
    double AvailableGB,
    double? CommittedGB,
    double? CommitLimitGB,
    double? CachedGB,
    double UsedPercent);

/// <summary>
/// Per-drive storage telemetry including optional SSD temperature.
/// </summary>
public sealed record StorageDriveTelemetry(
    string Name,
    double? TemperatureC,
    double? ReadBytesPerSec,
    double? WriteBytesPerSec,
    double? ActivePercent);

/// <summary>
/// Aggregate storage I/O and drive sensors.
/// </summary>
public sealed record StorageTelemetry(
    double TotalReadBytesPerSec,
    double TotalWriteBytesPerSec,
    double? MaxActivePercent,
    IReadOnlyList<StorageDriveTelemetry> Drives);

/// <summary>
/// Active network adapter throughput summary.
/// </summary>
public sealed record NetworkTelemetry(
    string AdapterName,
    double DownloadBytesPerSec,
    double UploadBytesPerSec,
    string? LinkSpeedText,
    bool IsConnected);

/// <summary>
/// Individual fan tachometer reading.
/// </summary>
public sealed record FanReading(string Name, double Rpm);

/// <summary>
/// Laptop battery charge and discharge telemetry when present.
/// </summary>
public sealed record BatteryTelemetry(
    bool IsPresent,
    double? ChargePercent,
    double? PowerWatts,
    bool? IsCharging,
    string? StatusText);

/// <summary>
/// Power draw, cooling fans, and battery metrics.
/// </summary>
public sealed record PowerCoolingTelemetry(
    double? CpuPowerWatts,
    double? GpuPowerWatts,
    double? TotalSystemWatts,
    IReadOnlyList<FanReading> Fans,
    BatteryTelemetry Battery);

/// <summary>
/// Named hardware temperature sensor reading.
/// </summary>
public sealed record TemperatureReading(string Source, string Label, double TemperatureC);

/// <summary>
/// Dynamic NPU / AI accelerator telemetry (shown only when exposed by Windows).
/// </summary>
public sealed record NpuTelemetry(bool IsAvailable, string? Name, double? UtilizationPercent);

/// <summary>
/// Immutable snapshot of all live hardware telemetry produced on each sampling tick.
/// </summary>
public sealed record SystemTelemetrySnapshot(
    DateTimeOffset TimestampUtc,
    TimeSpan Uptime,
    int ProcessCount,
    int ThreadCount,
    bool IsElevated,
    bool HasHardwareSensors,
    CpuTelemetry Cpu,
    GpuTelemetry Gpu,
    MemoryTelemetry Memory,
    IReadOnlyList<TemperatureReading> Temperatures,
    PowerCoolingTelemetry PowerCooling,
    StorageTelemetry Storage,
    NetworkTelemetry Network,
    NpuTelemetry Npu);

/// <summary>
/// Live per-process telemetry shown in the Ctrl+P Process Picker and Process Detail modal.
/// </summary>
public sealed record ProcessMetricsSnapshot(
    int Pid,
    int? ParentPid,
    string Name,
    double CpuPercent,
    long WorkingSetBytes,
    long PrivateBytes,
    double DiskBytesPerSec,
    double? GpuPercent,
    int ThreadCount,
    int HandleCount,
    TimeSpan? Uptime,
    bool IsExited = false,
    DateTimeOffset? CreateTimeUtc = null);
