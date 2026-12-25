namespace OkScript.Domain.Workflows;

public enum WorkflowExecutionState
{
    Pending,
    Running,
    Waiting,
    Paused,
    Interrupted,
    Succeeded,
    Failed,
    Cancelled
}
