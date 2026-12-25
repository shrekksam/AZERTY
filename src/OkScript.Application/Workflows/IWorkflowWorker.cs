namespace OkScript.Application.Workflows;

public sealed record WorkerExecutionResult(bool Succeeded, string? RunId, string? Error = null);

public interface IWorkflowWorker
{
    string Name { get; }
    Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken);
}
