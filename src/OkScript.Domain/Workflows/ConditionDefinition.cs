using OkScript.Domain.Conditions;

namespace OkScript.Domain.Workflows;

public sealed record ConditionDefinition(
    string EvaluatorType,
    ConditionOperator Operator = ConditionOperator.Equals,
    ConditionOperand? Left = null,
    ConditionOperand? Right = null,
    double? Threshold = null,
    string? TargetClass = null,
    string? ExpectedText = null,
    int? TimeoutMilliseconds = null);
