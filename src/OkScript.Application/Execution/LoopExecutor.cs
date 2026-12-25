using OkScript.Application.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Execution;

/// <summary>
/// Bounded LOOP node. Each entry checks the maximum iteration count and optional condition,
/// then routes to "body" for the next iteration or "done" when the loop ends.
/// </summary>
public sealed class LoopExecutor : IWorkflowNodeExecutor
{
    private readonly ConditionEvaluatorRegistry _conditions;
    private readonly ExecutionLimits _limits;

    public LoopExecutor(ConditionEvaluatorRegistry conditions, ExecutionLimits? limits = null)
    {
        _conditions = conditions ?? throw new ArgumentNullException(nameof(conditions));
        _limits = limits ?? ExecutionLimits.Default;
        _limits.Validate();
    }

    public string NodeType => WorkflowNodeType.Loop;

    public async Task<NodeExecutionResult> ExecuteAsync(
        WorkflowNode node,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(context);

        var maxIterations = ConditionDefinitionReader.GetInt(node.Configuration, "max_iterations", "maxIterations", "iterations", "count");
        if (maxIterations is null or < 1)
            return new NodeExecutionResult(false, null, "INVALID_NODE_CONFIGURATION", "Noeud LOOP : max_iterations doit etre un entier positif.");
        if (maxIterations > _limits.MaxLoopIterations)
            return new NodeExecutionResult(false, null, "LOOP_LIMIT_EXCEEDED",
                $"Noeud LOOP '{node.Id}' : max_iterations ({maxIterations}) depasse le plafond ({_limits.MaxLoopIterations}).");

        context.LoopCounters.TryGetValue(node.Id, out var completed);
        if (completed >= maxIterations.Value)
            return new NodeExecutionResult(true, WorkflowPort.Done, null, $"Boucle terminee apres {completed} iteration(s).");

        ConditionDefinition? condition;
        try
        {
            condition = ConditionDefinitionReader.TryRead(node.Configuration);
        }
        catch (InvalidDataException ex)
        {
            return new NodeExecutionResult(false, null, "INVALID_NODE_CONFIGURATION", ex.Message);
        }

        if (condition is not null)
        {
            try
            {
                var evaluation = await _conditions.EvaluateAsync(condition, context, cancellationToken).ConfigureAwait(false);
                if (!evaluation.IsSatisfied)
                    return new NodeExecutionResult(true, WorkflowPort.Done, null, "Condition de boucle fausse : sortie.");
            }
            catch (ConditionEvaluationException ex)
            {
                return new NodeExecutionResult(false, null, ex.Code, ex.Message);
            }
        }

        var next = completed + 1;
        if (next > _limits.MaxLoopIterations)
            return new NodeExecutionResult(false, null, "LOOP_LIMIT_EXCEEDED", $"Plafond d'iterations atteint : {_limits.MaxLoopIterations}.");

        cancellationToken.ThrowIfCancellationRequested();
        context.CancellationToken.ThrowIfCancellationRequested();

        context.LoopCounters[node.Id] = next;
        var indexVariable = ConditionDefinitionReader.GetString(node.Configuration, "index_variable", "indexVariable");
        if (!string.IsNullOrWhiteSpace(indexVariable))
            context.Variables.SetValue(indexVariable.Trim(), next - 1);

        return new NodeExecutionResult(true, WorkflowPort.Body, null, $"Iteration {next}/{maxIterations}.");
    }
}
