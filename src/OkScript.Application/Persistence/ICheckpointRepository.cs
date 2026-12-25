namespace OkScript.Application.Persistence;

/// <summary>Persistence contract for execution checkpoints.</summary>
public interface ICheckpointRepository
{
    /// <summary>Inserts or updates a checkpoint. Required fields: CheckpointId, ExecutionId, DeviceSerial, ExecutionState, StateHash and the three JSON payloads.</summary>
    Task SaveAsync(CheckpointRecord checkpoint, CancellationToken cancellationToken = default);

    /// <summary>Returns the most recent checkpoint for one execution and one device serial, or null.</summary>
    Task<CheckpointRecord?> GetLatestAsync(string executionId, string deviceSerial, CancellationToken cancellationToken = default);

    /// <summary>Returns all checkpoints of one execution, oldest first.</summary>
    Task<IReadOnlyList<CheckpointRecord>> ListByExecutionAsync(string executionId, CancellationToken cancellationToken = default);
}
