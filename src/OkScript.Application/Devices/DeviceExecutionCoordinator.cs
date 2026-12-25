using System.Diagnostics;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Devices;

/// <summary>Terminal states reported for one device execution.</summary>
public static class DeviceExecutionStates
{
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
    public const string Busy = "busy";
}

public sealed record DeviceExecutionResult(
    string DeviceSerial,
    string ExecutionId,
    string State,
    IReadOnlyList<WorkflowStepResult> Steps,
    string? Error,
    bool RejectedBecauseBusy,
    TimeSpan Duration)
{
    public bool Succeeded => string.Equals(State, DeviceExecutionStates.Succeeded, StringComparison.OrdinalIgnoreCase);
}

public sealed record DeviceExecutionOptions
{
    /// <summary>False (default): a concurrent execution on the same device is refused. True: it waits (bounded).</summary>
    public bool WaitWhenBusy { get; init; }

    /// <summary>Maximum wait when <see cref="WaitWhenBusy"/> is true; null waits until the running execution ends.</summary>
    public TimeSpan? WaitTimeout { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Coordinates workflow executions per device: explicit serial, one lock per device, isolated
/// context and cancellation per execution, errors kept on the failing device, and refusal or wait
/// of concurrent executions on the same device.
/// </summary>
public interface IDeviceExecutionCoordinator
{
    Task<DeviceExecutionResult> ExecuteAsync(string deviceSerial, WorkflowDefinition workflow, CancellationToken cancellationToken);
}

public sealed class DeviceExecutionCoordinator : IDeviceExecutionCoordinator
{
    private readonly IWorkflowExecutionEngine _engine;
    private readonly DeviceExecutionLockManager _locks;
    private readonly DeviceCancellationRegistry _cancellations;
    private readonly DeviceExecutionContextFactory _contexts;
    private readonly DeviceFailurePolicy _failures;
    private readonly DeviceExecutionOptions _options;

    public DeviceExecutionCoordinator(
        IWorkflowExecutionEngine engine,
        DeviceExecutionLockManager locks,
        DeviceCancellationRegistry cancellations,
        DeviceExecutionContextFactory contexts,
        DeviceFailurePolicy failures,
        DeviceExecutionOptions? options = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _locks = locks ?? throw new ArgumentNullException(nameof(locks));
        _cancellations = cancellations ?? throw new ArgumentNullException(nameof(cancellations));
        _contexts = contexts ?? throw new ArgumentNullException(nameof(contexts));
        _failures = failures ?? throw new ArgumentNullException(nameof(failures));
        _options = options ?? new DeviceExecutionOptions();
    }

    /// <summary>Cancels one running execution without touching the others.</summary>
    public bool CancelExecution(string executionId) => _cancellations.Cancel(executionId);

    /// <summary>Cancels every running execution of one device; returns how many were cancelled.</summary>
    public int CancelDevice(string deviceSerial) => _cancellations.CancelDevice(deviceSerial);

    public async Task<DeviceExecutionResult> ExecuteAsync(string deviceSerial, WorkflowDefinition workflow, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
        ArgumentNullException.ThrowIfNull(workflow);

        var serial = deviceSerial.Trim();
        var executionId = Guid.NewGuid().ToString("N");
        var started = Stopwatch.GetTimestamp();

        IDisposable? lease = null;
        var token = CancellationToken.None;
        var registered = false;
        try
        {
            token = _cancellations.Register(executionId, serial, cancellationToken);
            registered = true;

            if (_options.WaitWhenBusy)
            {
                try { lease = await _locks.AcquireAsync(serial, _options.WaitTimeout, token).ConfigureAwait(false); }
                catch (DeviceBusyException ex)
                {
                    return _failures.Busy(serial, executionId, ex.Message, Elapsed(started));
                }
                catch (OperationCanceledException)
                {
                    return _failures.FromException(serial, executionId, new OperationCanceledException("Execution annulee."), Elapsed(started), cancelled: true);
                }
            }
            else
            {
                lease = _locks.TryAcquire(serial);
                if (lease is null)
                    return _failures.Busy(serial, executionId,
                        $"L'appareil '{serial}' execute deja une autre tache : execution refusee.", Elapsed(started));
            }

            if (token.IsCancellationRequested)
                return _failures.FromException(serial, executionId, new OperationCanceledException("Execution annulee."), Elapsed(started), cancelled: true);

            var context = _contexts.Create(serial, executionId, token);
            try
            {
                var result = await _engine.ExecuteAsync(workflow, context, null, token).ConfigureAwait(false);
                return _failures.FromWorkflowResult(serial, executionId, result, Elapsed(started));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                context.State = WorkflowExecutionState.Cancelled;
                return _failures.FromException(serial, executionId, new OperationCanceledException("Execution annulee."), Elapsed(started), cancelled: true);
            }
            catch (Exception ex)
            {
                context.State = WorkflowExecutionState.Failed;
                return _failures.FromException(serial, executionId, ex, Elapsed(started));
            }
        }
        finally
        {
            lease?.Dispose();
            if (registered) _cancellations.Unregister(executionId);
        }
    }

    private static TimeSpan Elapsed(long started) => Stopwatch.GetElapsedTime(started);
}
