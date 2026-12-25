using OkScript.Application.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Execution;

/// <summary>IF/ELSE node: routes to the "true" or "false" port; ELSE is the false branch.</summary>
public sealed class IfElseExecutor : IWorkflowNodeExecutor
{
    private readonly ConditionEvaluatorRegistry _conditions;

    public IfElseExecutor(ConditionEvaluatorRegistry conditions)
        => _conditions = conditions ?? throw new ArgumentNullException(nameof(conditions));

    public string NodeType => WorkflowNodeType.If;

    public async Task<NodeExecutionResult> ExecuteAsync(
        WorkflowNode node,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(context);
        ConditionDefinition? condition;
        try
        {
            condition = ConditionDefinitionReader.TryRead(node.Configuration);
        }
        catch (InvalidDataException ex)
        {
            return new NodeExecutionResult(false, null, "INVALID_NODE_CONFIGURATION", ex.Message);
        }
        if (condition is null)
            return new NodeExecutionResult(false, null, "INVALID_NODE_CONFIGURATION", "Noeud IF : condition absente.");

        try
        {
            var result = await _conditions.EvaluateAsync(condition, context, cancellationToken).ConfigureAwait(false);
            return new NodeExecutionResult(true, result.IsSatisfied ? WorkflowPort.True : WorkflowPort.False, null, result.Message);
        }
        catch (ConditionEvaluationException ex)
        {
            return new NodeExecutionResult(false, null, ex.Code, ex.Message);
        }
    }
}
