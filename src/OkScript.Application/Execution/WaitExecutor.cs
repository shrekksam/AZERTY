using OkScript.Application.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Execution;

/// <summary>Bounded WAIT node. Cancellation is propagated; excessive duration is rejected.</summary>
public sealed class WaitExecutor : IWorkflowNodeExecutor
{
    private readonly ExecutionLimits _limits;

    public WaitExecutor(ExecutionLimits? limits = null)
    {
        _limits = limits ?? ExecutionLimits.Default;
        _limits.Validate();
    }

    public string NodeType => WorkflowNodeType.Wait;

    public async Task<NodeExecutionResult> ExecuteAsync(
        WorkflowNode node,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(context);

        var durationMs = ConditionDefinitionReader.GetInt(node.Configuration, "duration_ms", "durationMs", "milliseconds", "delay_ms");
        if (durationMs is null or < 0)
            return new NodeExecutionResult(false, null, "INVALID_NODE_CONFIGURATION", "Noeud WAIT : duration_ms doit etre un entier positif ou nul.");
        if (durationMs > _limits.MaxWaitDuration.TotalMilliseconds)
            return new NodeExecutionResult(false, null, "WAIT_TOO_LONG",
                $"Noeud WAIT '{node.Id}' : {durationMs} ms depasse la duree maximale ({_limits.MaxWaitDuration.TotalMilliseconds:0} ms).");

        cancellationToken.ThrowIfCancellationRequested();
        context.CancellationToken.ThrowIfCancellationRequested();
        if (durationMs > 0)
            await Task.Delay(TimeSpan.FromMilliseconds(durationMs.Value), cancellationToken).ConfigureAwait(false);
        return new NodeExecutionResult(true, WorkflowPort.Out, null, $"WAIT termine ({durationMs} ms).");
    }
}
