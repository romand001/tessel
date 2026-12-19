using Tessel.Core;

namespace Tessel.App.Services;

/// <summary>
/// Deterministic static telemetry provider for <c>--mock-snapshot</c> mode without OS/driver access.
/// </summary>
public sealed class StaticMockTelemetryProvider : ITelemetryProvider
{
    private readonly SystemTelemetrySnapshot _snapshot;

    public StaticMockTelemetryProvider(SystemTelemetrySnapshot snapshot)
    {
        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
    }

    public Task<SystemTelemetrySnapshot> SampleAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_snapshot);
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// Deterministic static process provider for <c>--mock-snapshot</c> mode without OS process enumeration.
/// </summary>
public sealed class StaticMockProcessTelemetryProvider : IProcessTelemetryProvider
{
    private readonly IReadOnlyList<ProcessMetricsSnapshot> _processes;

    public StaticMockProcessTelemetryProvider(IReadOnlyList<ProcessMetricsSnapshot> processes)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
    }

    public Task<IReadOnlyList<ProcessMetricsSnapshot>> SampleProcessesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_processes);
    }

    public Task<ProcessMetricsSnapshot?> SampleSingleProcessAsync(
        int pid,
        ProcessMetricsSnapshot? lastKnown,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ProcessMetricsSnapshot? match = _processes.FirstOrDefault(p => p.Pid == pid);
        if (match is not null)
        {
            return Task.FromResult<ProcessMetricsSnapshot?>(match);
        }

        return Task.FromResult(lastKnown is not null ? lastKnown with { IsExited = true } : null);
    }

    public void Dispose()
    {
    }
}
