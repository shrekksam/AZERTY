namespace OkScript.Infrastructure.Persistence.Repositories;

public enum ActionState
{
    Prepared,
    Submitted,
    Confirmed,
    Failed,
    Unknown
}

public sealed record ExecutionRecord
{
    public required string ExecutionId { get; init; }
    public required string WorkflowId { get; init; }
    public int WorkflowVersion { get; init; } = 1;
    public required string DeviceSerial { get; init; }
    public required string State { get; init; }
    public string? CurrentNodeId { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record ActionJournalEntry
{
    public required string ActionId { get; init; }
    public required string ExecutionId { get; init; }
    public required string DeviceSerial { get; init; }
    public required string NodeId { get; init; }
    public required string ActionType { get; init; }
    public ActionState ActionState { get; init; } = ActionState.Prepared;
    public string? RequestJson { get; init; }
    public string? ResultJson { get; init; }
    public DateTimeOffset PreparedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SubmittedAt { get; init; }
    public DateTimeOffset? ConfirmedAt { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed record CheckpointRecord
{
    public required string CheckpointId { get; init; }
    public required string ExecutionId { get; init; }
    public required string DeviceSerial { get; init; }
    public string? NodeId { get; init; }
    public required string VariablesJson { get; init; }
    public required string LoopCountersJson { get; init; }
    public required string CompletedNodesJson { get; init; }
    public required string ExecutionState { get; init; }
    public required string StateHash { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record ExecutionEventRecord
{
    public required string EventId { get; init; }
    public required string ExecutionId { get; init; }
    public required string DeviceSerial { get; init; }
    public string? NodeId { get; init; }
    public required string EventType { get; init; }
    public string? PayloadJson { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
