namespace OkScript.Domain.Conditions;

public sealed record ConditionResult(
    bool IsSatisfied,
    string EvaluatorType,
    string? ActualValue,
    string? Message);
