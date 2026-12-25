namespace OkScript.Infrastructure.Python;

/// <summary>Health of the supervised Python runtime at one point in time.</summary>
public sealed record WorkerHealthSnapshot(
    bool IsRunning,
    int? ProcessId,
    string State,
    DateTimeOffset CapturedAt,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? LastExitAt = null,
    int? LastExitCode = null,
    int RestartCount = 0,
    string? LastError = null)
{
    public bool IsHealthy => IsRunning && string.Equals(State, PythonRuntimeStates.Running, StringComparison.Ordinal);
}

public static class PythonRuntimeStates
{
    public const string Stopped = "stopped";
    public const string Starting = "starting";
    public const string Running = "running";
    public const string Restarting = "restarting";
    public const string Faulted = "faulted";
}

/// <summary>Thread-safe state machine behind the Python runtime health snapshot.</summary>
public sealed class PythonRuntimeHealthTracker
{
    private readonly object _gate = new();
    private string _state = PythonRuntimeStates.Stopped;
    private int? _processId;
    private DateTimeOffset? _startedAt;
    private DateTimeOffset? _lastExitAt;
    private int? _lastExitCode;
    private int _restartCount;
    private string? _lastError;

    public string State { get { lock (_gate) return _state; } }
    public int RestartCount { get { lock (_gate) return _restartCount; } }

    public TimeSpan Uptime(DateTimeOffset now)
    {
        lock (_gate)
        {
            return _startedAt is { } started && now > started ? now - started : TimeSpan.Zero;
        }
    }

    public void MarkStarting()
    {
        lock (_gate)
        {
            _state = PythonRuntimeStates.Starting;
            _processId = null;
            _lastError = null;
        }
    }

    public void MarkRunning(int? processId, DateTimeOffset startedAt)
    {
        lock (_gate)
        {
            _state = PythonRuntimeStates.Running;
            _processId = processId;
            _startedAt = startedAt;
            _lastError = null;
        }
    }

    public void MarkRestarting(string? reason)
    {
        lock (_gate)
        {
            _state = PythonRuntimeStates.Restarting;
            _processId = null;
            _lastError = string.IsNullOrWhiteSpace(reason) ? null : reason;
        }
    }

    public void IncrementRestartCount()
    {
        lock (_gate) _restartCount++;
    }

    public void MarkStopped(int? exitCode, DateTimeOffset at)
    {
        lock (_gate)
        {
            _state = PythonRuntimeStates.Stopped;
            _processId = null;
            _lastExitAt = at;
            _lastExitCode = exitCode;
            _lastError = null;
        }
    }

    public void MarkFaulted(string? error, int? exitCode, DateTimeOffset at)
    {
        lock (_gate)
        {
            _state = PythonRuntimeStates.Faulted;
            _processId = null;
            _lastExitAt = at;
            _lastExitCode = exitCode;
            _lastError = string.IsNullOrWhiteSpace(error) ? "Processus Python arrete de facon inattendue." : error;
        }
    }

    public WorkerHealthSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new WorkerHealthSnapshot(
                _state == PythonRuntimeStates.Running,
                _processId,
                _state,
                DateTimeOffset.UtcNow,
                _startedAt,
                _lastExitAt,
                _lastExitCode,
                _restartCount,
                _lastError);
        }
    }
}
