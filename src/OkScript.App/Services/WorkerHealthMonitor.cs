using System.Diagnostics;
using OkScript.Infrastructure.Diagnostics;

namespace OkScript.App.Services;

/// <summary>Captures the Python runtime health (PID, RAM, CPU, status) for the status bar.</summary>
public sealed class WorkerHealthMonitor : IWorkerHealthMonitor
{
    private readonly RuntimeHealthMonitor _monitor = new();
    private readonly IMcpConnectionService _connection;
    private RuntimeHealthSnapshot? _last;

    public WorkerHealthMonitor(IMcpConnectionService connection)
        => _connection = connection ?? throw new ArgumentNullException(nameof(connection));

    public object? CaptureSnapshot() => _last;

    public string CaptureStatus()
    {
        var snapshot = _monitor.Capture(null);
        if (_connection.RuntimeProcessId is int processId)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                snapshot = _monitor.Capture(process);
            }
            catch (ArgumentException) { /* process exited between lookup and capture */ }
        }
        _last = snapshot;
        return snapshot.ProcessAvailable
            ? $"Python PID {snapshot.ProcessId} · RAM {FormatBytes(snapshot.WorkingSetBytes)} · CPU {(snapshot.CpuPercent?.ToString("F1") ?? "—")}% · {snapshot.Status}"
            : snapshot.Status;
    }

    private static string FormatBytes(long? value) => value is null ? "—" : $"{value.Value / 1024d / 1024d:F0} Mo";
}
