using OkScript.Domain.Workflows;

namespace OkScript.Application.Workflows;

/// <summary>Creates one isolated execution context and variable store per device serial.</summary>
public sealed class WorkflowContextFactory
{
    public WorkflowExecutionContext Create(string executionId, string deviceSerial, CancellationToken cancellationToken = default)
        => Create(executionId, deviceSerial, new WorkflowVariableStore(), cancellationToken);

    public WorkflowExecutionContext Create(
        string executionId,
        string deviceSerial,
        IWorkflowVariableStore variables,
        CancellationToken cancellationToken = default)
    {
        Validate(executionId, deviceSerial);
        ArgumentNullException.ThrowIfNull(variables);
        return new WorkflowExecutionContext
        {
            ExecutionId = executionId,
            DeviceSerial = deviceSerial.Trim(),
            Variables = variables,
            CancellationToken = cancellationToken
        };
    }

    public WorkflowExecutionContext CreateFromSnapshot(
        string executionId,
        string deviceSerial,
        IReadOnlyDictionary<string, object?> snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Create(executionId, deviceSerial, new WorkflowVariableStore(snapshot), cancellationToken);
    }

    /// <summary>
    /// Builds independent contexts keyed by device serial. Duplicate or empty serials are rejected,
    /// so no variable store can ever be shared between two devices.
    /// </summary>
    public IReadOnlyDictionary<string, WorkflowExecutionContext> CreateForDevices(
        string executionId,
        IEnumerable<string> deviceSerials,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceSerials);
        var serials = deviceSerials.ToArray();
        if (serials.Length == 0) throw new ArgumentException("Au moins un serial appareil est requis.", nameof(deviceSerials));
        if (serials.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Un serial appareil est vide.", nameof(deviceSerials));
        if (serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serials.Length)
            throw new ArgumentException("Les serials appareil doivent etre uniques.", nameof(deviceSerials));

        var contexts = new Dictionary<string, WorkflowExecutionContext>(StringComparer.OrdinalIgnoreCase);
        foreach (var serial in serials)
            contexts[serial] = Create(executionId, serial, cancellationToken);
        return contexts;
    }

    private static void Validate(string executionId, string deviceSerial)
    {
        if (string.IsNullOrWhiteSpace(executionId))
            throw new ArgumentException("L'identifiant d'execution est obligatoire.", nameof(executionId));
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
    }
}
