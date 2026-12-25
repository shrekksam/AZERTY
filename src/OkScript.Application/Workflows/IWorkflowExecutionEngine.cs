using OkScript.Domain.Workflows;

namespace OkScript.Application.Workflows;

/// <summary>Common execution contract implemented by <see cref="WorkflowEngine"/>; faked in device tests.</summary>
public interface IWorkflowExecutionEngine
{
    Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        WorkflowExecutionContext context,
        IProgress<(string StepId, string State, int Attempt)>? progress = null,
        CancellationToken cancellationToken = default);
}
