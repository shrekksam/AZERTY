namespace OkScript.Application.Persistence;

/// <summary>Persistence contract for workflow executions.</summary>
public interface IExecutionRepository
{
    /// <summary>Inserts or updates an execution. Required fields: ExecutionId, WorkflowId, DeviceSerial, State.</summary>
    Task SaveAsync(ExecutionRecord execution, CancellationToken cancellationToken = default);

    Task<ExecutionRecord?> GetAsync(string executionId, CancellationToken cancellationToken = default);

    /// <summary>Returns executions still in a non-terminal state (running, waiting or interrupted), oldest first.</summary>
    Task<IReadOnlyList<ExecutionRecord>> GetInterruptedAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the executions of one device serial, newest first.</summary>
    Task<IReadOnlyList<ExecutionRecord>> GetByDeviceAsync(string deviceSerial, CancellationToken cancellationToken = default);
}
