namespace OkScript.Domain.Workflows;

public interface IWorkflowVariableStore
{
    bool TryGetValue(string name, out object? value);
    void SetValue(string name, object? value);
    bool Remove(string name);
    IReadOnlyDictionary<string, object?> Snapshot();
}
