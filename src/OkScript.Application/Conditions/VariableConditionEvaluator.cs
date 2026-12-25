using System.Globalization;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Conditions;

/// <summary>Evaluates the boolean value of a variable or literal operand.</summary>
public sealed class VariableConditionEvaluator : IConditionEvaluator
{
    public string EvaluatorType => "variable";

    public Task<ConditionResult> EvaluateAsync(
        ConditionDefinition condition,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(context);
        ConditionOperandResolver.ThrowIfCancelled(context, cancellationToken);

        var value = ConditionOperandResolver.Resolve(condition.Left, context, "gauche");
        var satisfied = ToBoolean(value, out var actual);
        var message = satisfied ? "Condition de variable vraie." : "Condition de variable fausse.";
        return Task.FromResult(new ConditionResult(satisfied, EvaluatorType, actual, message));
    }

    internal static bool ToBoolean(object? value, out string? actual)
    {
        switch (value)
        {
            case null:
                actual = null;
                return false;
            case bool flag:
                actual = flag ? "true" : "false";
                return flag;
            case string text:
            {
                var trimmed = text.Trim();
                actual = trimmed;
                if (trimmed.Length == 0) return false;
                if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("oui", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("on", StringComparison.OrdinalIgnoreCase) ||
                    trimmed == "1") return true;
                if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("no", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("non", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                    trimmed == "0") return false;
                if (decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                    return parsed != 0m;
                throw new ConditionEvaluationException("TYPE_INCOMPATIBLE", $"Valeur textuelle non booleenne : '{text}'.");
            }
            default:
                if (ConditionOperandResolver.TryGetDecimal(value, out var number))
                {
                    actual = ConditionOperandResolver.ToInvariantString(value);
                    return number != 0m;
                }
                throw new ConditionEvaluationException("TYPE_INCOMPATIBLE", $"Type incompatible pour une condition de variable : {value.GetType().Name}.");
        }
    }
}
