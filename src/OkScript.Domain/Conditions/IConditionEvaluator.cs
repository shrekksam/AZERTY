using OkScript.Domain.Workflows;

namespace OkScript.Domain.Conditions;

public interface IConditionEvaluator
{
    string EvaluatorType { get; }
    Task<ConditionResult> EvaluateAsync(
        ConditionDefinition condition,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken);
}
