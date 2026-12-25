namespace OkScript.Domain.Conditions;

public enum ConditionOperandKind
{
    Literal,
    Variable
}

public sealed record ConditionOperand(
    ConditionOperandKind Kind,
    string? Literal = null,
    string? VariableName = null)
{
    public static ConditionOperand FromLiteral(string? value) =>
        new ConditionOperand(ConditionOperandKind.Literal, Literal: value);

    public static ConditionOperand FromVariable(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Le nom de variable est obligatoire.", nameof(name));
        return new ConditionOperand(ConditionOperandKind.Variable, VariableName: name.Trim());
    }
}
