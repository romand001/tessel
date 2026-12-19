namespace Tessel.Core;

/// <summary>
/// Provides live system hardware, memory, storage, network, and optional NPU telemetry snapshots.
/// </summary>
public interface ITelemetryProvider : IDisposable
{
    /// <summary>
    /// Samples the current hardware and operating system telemetry snapshot.
    /// </summary>
    Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default);
}

/// <summary>
/// Provides on-demand live per-process telemetry for the Process Picker and Process Detail modals.
/// </summary>
public interface IProcessTelemetryProvider : IDisposable
{
    /// <summary>
    /// Samples all currently visible processes with CPU, memory, disk I/O, and optional GPU utilization.
    /// </summary>
    Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default);

    /// <summary>
    /// Samples a single process by PID, returning an exited snapshot based on <paramref name="lastKnown"/>
    /// if the process has terminated or its PID was reused.
    /// </summary>
    Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        CancellationToken ct = default);
}

/// <summary>
/// Persists and restores user dashboard preferences locally.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Loads persisted settings or returns defaults if unavailable or corrupt.
    /// </summary>
    AppSettings Load();

    /// <summary>
    /// Persists the supplied user settings.
    /// </summary>
    void Save(AppSettings settings);
}
