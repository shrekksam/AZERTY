using System.Text.Json;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Conditions;

/// <summary>Reads ConditionDefinition values from workflow node JSON configuration.</summary>
public static class ConditionDefinitionReader
{
    public static ConditionDefinition? TryRead(JsonElement configuration)
    {
        if (configuration.ValueKind != JsonValueKind.Object) return null;
        if (TryGetProperty(configuration, out var nested, "condition") && nested.ValueKind == JsonValueKind.Object)
            return TryRead(nested);

        var evaluator = GetString(configuration, "evaluator_type", "evaluatorType", "evaluator", "type");
        if (string.IsNullOrWhiteSpace(evaluator)) return null;

        var op = ConditionOperator.Equals;
        if (TryGetProperty(configuration, out var operatorElement, "operator", "op"))
        {
            if (operatorElement.ValueKind == JsonValueKind.String)
            {
                if (!Enum.TryParse<ConditionOperator>(operatorElement.GetString(), ignoreCase: true, out op))
                    op = (ConditionOperator)(-1);
            }
            else if (operatorElement.ValueKind == JsonValueKind.Number && operatorElement.TryGetInt32(out var numeric))
            {
                op = (ConditionOperator)numeric;
            }
            else
            {
                op = (ConditionOperator)(-1);
            }
        }

        return new ConditionDefinition(
            evaluator.Trim(),
            op,
            ReadOperand(configuration, "left"),
            ReadOperand(configuration, "right"),
            GetDouble(configuration, "threshold", "confidence_threshold", "confidenceThreshold"),
            GetString(configuration, "target_class", "targetClass", "label"),
            GetString(configuration, "expected_text", "expectedText", "text"),
            GetInt(configuration, "timeout_ms", "timeoutMilliseconds"));
    }

    public static string? GetString(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in names)
        {
            if (!TryGetProperty(element, out var value, name)) continue;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            };
        }
        return null;
    }

    public static int? GetInt(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in names)
        {
            if (!TryGetProperty(element, out var value, name)) continue;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var parsed)) return parsed;
            return null;
        }
        return null;
    }

    public static double? GetDouble(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        foreach (var name in names)
        {
            if (!TryGetProperty(element, out var value, name)) continue;
            if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)) return number;
            if (value.ValueKind == JsonValueKind.String &&
                double.TryParse(value.GetString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return parsed;
            return null;
        }
        return null;
    }

    public static bool TryGetProperty(JsonElement element, out JsonElement value, params string[] names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (names.Any(n => property.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static ConditionOperand? ReadOperand(JsonElement parent, string key)
    {
        if (!TryGetProperty(parent, out var operand, key)) return null;
        switch (operand.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            case JsonValueKind.String:
                return ConditionOperand.FromLiteral(operand.GetString());
            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                return ConditionOperand.FromLiteral(operand.GetRawText());
            case JsonValueKind.Object:
            {
                var kind = GetString(operand, "kind");
                var variableName = GetString(operand, "variable", "name", "variable_name", "variableName");
                var literal = GetString(operand, "literal", "value");
                var isVariable = string.Equals(kind, "variable", StringComparison.OrdinalIgnoreCase) ||
                                 (string.IsNullOrWhiteSpace(kind) && !string.IsNullOrWhiteSpace(variableName) && literal is null);
                if (isVariable)
                {
                    if (string.IsNullOrWhiteSpace(variableName))
                        throw new InvalidDataException($"Operande '{key}' : nom de variable manquant.");
                    return ConditionOperand.FromVariable(variableName);
                }
                return ConditionOperand.FromLiteral(literal);
            }
            default:
                throw new InvalidDataException($"Operande '{key}' : format non supporte ({operand.ValueKind}).");
        }
    }
}
