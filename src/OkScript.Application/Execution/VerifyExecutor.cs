using OkScript.Application.Conditions;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Execution;

/// <summary>
/// VERIFY node: evaluates a variable, comparison, YOLO, OCR or execution-state condition
/// and routes to "out" when satisfied or "error" otherwise.
/// </summary>
public sealed class VerifyExecutor : IWorkflowNodeExecutor
{
    public const string ExecutionEvaluatorType = "execution";

    private readonly ConditionEvaluatorRegistry _conditions;

    public VerifyExecutor(ConditionEvaluatorRegistry conditions)
        => _conditions = conditions ?? throw new ArgumentNullException(nameof(conditions));

    public string NodeType => WorkflowNodeType.Verify;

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
            return new NodeExecutionResult(false, null, "INVALID_NODE_CONFIGURATION", "Noeud VERIFY : condition absente.");

        if (condition.EvaluatorType.Equals(ExecutionEvaluatorType, StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.IsDefined(condition.Operator))
                return new NodeExecutionResult(false, null, "UNKNOWN_OPERATOR", $"Operateur inconnu : {(int)condition.Operator}.");
            var expected = condition.ExpectedText ?? condition.Right?.Literal;
            if (string.IsNullOrWhiteSpace(expected))
                return new NodeExecutionResult(false, null, "INVALID_NODE_CONFIGURATION", "VERIFY execution : expected_text obligatoire.");
            var actual = context.State.ToString();
            var equal = actual.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase);
            var satisfied = condition.Operator switch
            {
                ConditionOperator.Equals => equal,
                ConditionOperator.NotEquals => !equal,
                _ => throw new InvalidDataException($"VERIFY execution : operateur non supporte {condition.Operator}.")
            };
            var port = satisfied ? WorkflowPort.Out : WorkflowPort.Error;
            return new NodeExecutionResult(true, port, null,
                $"Etat d'execution '{actual}' {(satisfied ? "conforme" : "non conforme")} a '{expected}'.");
        }

        try
        {
            var result = await _conditions.EvaluateAsync(condition, context, cancellationToken).ConfigureAwait(false);
            var port = result.IsSatisfied ? WorkflowPort.Out : WorkflowPort.Error;
            return new NodeExecutionResult(true, port, null, result.Message);
        }
        catch (ConditionEvaluationException ex)
        {
            return new NodeExecutionResult(false, null, ex.Code, ex.Message);
        }
    }
}
