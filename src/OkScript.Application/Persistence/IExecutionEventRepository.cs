namespace OkScript.Application.Persistence;

/// <summary>Persistence contract for execution timeline events.</summary>
public interface IExecutionEventRepository
{
    /// <summary>Appends one event. Required fields: EventId, ExecutionId, DeviceSerial, EventType.</summary>
    Task AppendAsync(ExecutionEventRecord entry, CancellationToken cancellationToken = default);

    /// <summary>Returns the events of one execution, oldest first (insertion order when timestamps are equal).</summary>
    Task<IReadOnlyList<ExecutionEventRecord>> GetByExecutionAsync(string executionId, CancellationToken cancellationToken = default);
}
