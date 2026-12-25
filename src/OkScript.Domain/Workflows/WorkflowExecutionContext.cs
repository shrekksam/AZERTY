namespace OkScript.Domain.Workflows;

public sealed class WorkflowExecutionContext
{
    public required string ExecutionId { get; init; }
    public required string DeviceSerial { get; init; }
    public required IWorkflowVariableStore Variables { get; init; }
    public required CancellationToken CancellationToken { get; init; }
    public string? CurrentNodeId { get; set; }
    public int ExecutedNodeCount { get; set; }
    public WorkflowExecutionState State { get; set; } = WorkflowExecutionState.Pending;
    public Dictionary<string, int> LoopCounters { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> CompletedNodes { get; } = [];
}
