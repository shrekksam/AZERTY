namespace OkScript.Domain.Workflows;

public sealed record WorkflowVariable(string Name, string Type = "string", object? InitialValue = null)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
            throw new ArgumentException("Le nom de variable est obligatoire.", nameof(Name));
        if (string.IsNullOrWhiteSpace(Type))
            throw new ArgumentException("Le type de variable est obligatoire.", nameof(Type));
    }
}
