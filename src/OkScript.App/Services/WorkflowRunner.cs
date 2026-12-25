using OkScript.App.Composition;
using OkScript.Application.Workflows;

namespace OkScript.App.Services;

/// <summary>Executes workflows through the live engine published after an MCP connection.</summary>
public sealed class WorkflowRunner(WorkflowEngineAccessor engines) : IWorkflowRunner
{
    private readonly WorkflowEngineAccessor _engines = engines ?? throw new ArgumentNullException(nameof(engines));

    public bool IsReady => _engines.Current is not null;

    public Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        IProgress<(string StepId, string State, int Attempt)>? progress,
        CancellationToken cancellationToken)
    {
        var engine = _engines.Current ?? throw new InvalidOperationException("Connectez d'abord le runtime MCP.");
        return engine.ExecuteAsync(definition, progress, cancellationToken);
    }
}
