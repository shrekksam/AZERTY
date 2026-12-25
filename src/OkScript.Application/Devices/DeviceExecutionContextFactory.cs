using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Devices;

/// <summary>Creates a fresh, isolated execution context (own variables and token) for one device execution.</summary>
public sealed class DeviceExecutionContextFactory
{
    private readonly WorkflowContextFactory _contexts = new();

    public WorkflowExecutionContext Create(string deviceSerial, string? executionId = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
        var id = string.IsNullOrWhiteSpace(executionId) ? Guid.NewGuid().ToString("N") : executionId.Trim();
        var context = _contexts.Create(id, deviceSerial, cancellationToken);
        context.State = WorkflowExecutionState.Pending;
        return context;
    }
}
