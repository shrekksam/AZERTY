using System.Collections.Concurrent;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Workflows;

public sealed class WorkflowVariableStore : IWorkflowVariableStore
{
    private readonly ConcurrentDictionary<string, object?> _values = new(StringComparer.Ordinal);

    public WorkflowVariableStore()
    {
    }

    public WorkflowVariableStore(IReadOnlyDictionary<string, object?> initialValues)
    {
        ArgumentNullException.ThrowIfNull(initialValues);
        Restore(initialValues);
    }

    public bool TryGetValue(string name, out object? value)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Le nom de variable est obligatoire.", nameof(name));
        return _values.TryGetValue(name, out value);
    }

    public void SetValue(string name, object? value)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Le nom de variable est obligatoire.", nameof(name));
        _values[name] = value;
    }

    public bool Remove(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Le nom de variable est obligatoire.", nameof(name));
        return _values.TryRemove(name, out _);
    }

    public IReadOnlyDictionary<string, object?> Snapshot() =>
        new Dictionary<string, object?>(_values, StringComparer.Ordinal);

    /// <summary>Replaces the current content with a previously captured snapshot.</summary>
    public void Restore(IReadOnlyDictionary<string, object?> snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _values.Clear();
        foreach (var pair in snapshot)
            _values[pair.Key] = pair.Value;
    }
}
