using System.Globalization;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Conditions;

internal static class ConditionOperandResolver
{
    public static object? Resolve(ConditionOperand? operand, WorkflowExecutionContext context, string role)
    {
        if (operand is null)
            throw new ConditionEvaluationException("INVALID_CONDITION", $"Operande {role} manquant.");
        switch (operand.Kind)
        {
            case ConditionOperandKind.Literal:
                return operand.Literal;
            case ConditionOperandKind.Variable:
                if (string.IsNullOrWhiteSpace(operand.VariableName))
                    throw new ConditionEvaluationException("INVALID_CONDITION", $"Nom de variable manquant pour l'operande {role}.");
                if (!context.Variables.TryGetValue(operand.VariableName, out var value))
                    throw new ConditionEvaluationException("VARIABLE_NOT_FOUND", $"Variable introuvable : '{operand.VariableName}'.");
                return value;
            default:
                throw new ConditionEvaluationException("INVALID_CONDITION", $"Type d'operande inconnu pour {role} : {operand.Kind}.");
        }
    }

    public static string? ToInvariantString(object? value) => value switch
    {
        null => null,
        string text => text,
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    public static bool TryGetDecimal(object? value, out decimal number)
    {
        number = 0;
        switch (value)
        {
            case null:
                return false;
            case decimal dec:
                number = dec;
                return true;
            case double dbl:
                if (!double.IsFinite(dbl) || dbl > (double)decimal.MaxValue || dbl < (double)decimal.MinValue) return false;
                number = (decimal)dbl;
                return true;
            case float flt:
                if (!float.IsFinite(flt)) return false;
                number = (decimal)flt;
                return true;
            case byte or sbyte or short or ushort or int or uint or long or ulong:
                try
                {
                    number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
                    return true;
                }
                catch (OverflowException)
                {
                    return false;
                }
            case string text:
                return decimal.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
            default:
                return false;
        }
    }

    public static void ThrowIfCancelled(WorkflowExecutionContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        context.CancellationToken.ThrowIfCancellationRequested();
    }
}
