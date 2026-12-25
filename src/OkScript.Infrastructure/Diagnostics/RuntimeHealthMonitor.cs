using System.Diagnostics;

namespace OkScript.Infrastructure.Diagnostics;

public sealed record RuntimeHealthSnapshot(DateTimeOffset CapturedAt, bool ProcessAvailable, bool ProcessExited,
    int? ProcessId, double? CpuPercent, long? WorkingSetBytes, long? PrivateMemoryBytes, TimeSpan? Uptime, string Status);

/// <summary>Samples a known child process. CPU is an interval estimate and may be null on the first sample.</summary>
public sealed class RuntimeHealthMonitor
{
    private DateTimeOffset? _lastSampleAt;
    private TimeSpan? _lastCpu;
    public RuntimeHealthSnapshot Capture(Process? process)
    {
        var now = DateTimeOffset.UtcNow;
        if (process is null) return new(now, false, false, null, null, null, null, null, "Processus non attaché");
        try
        {
            if (process.HasExited) return new(now, true, true, process.Id, null, null, null, null, "Processus arrêté");
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            double? percent = null;
            if (_lastSampleAt is { } previousAt && _lastCpu is { } previousCpu)
            {
                var elapsed = (now - previousAt).TotalMilliseconds;
                if (elapsed > 0) percent = Math.Clamp((cpu - previousCpu).TotalMilliseconds / (elapsed * Environment.ProcessorCount) * 100d, 0, 100);
            }
            _lastSampleAt = now; _lastCpu = cpu;
            var started = process.StartTime;
            return new(now, true, false, process.Id, percent, process.WorkingSet64, process.PrivateMemorySize64,
                now - new DateTimeOffset(started), "Processus actif");
        }
        catch (InvalidOperationException) { return new(now, true, true, null, null, null, null, null, "Processus indisponible"); }
        catch (System.ComponentModel.Win32Exception) { return new(now, true, false, null, null, null, null, null, "Accès aux métriques refusé"); }
    }
}
