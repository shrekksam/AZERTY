namespace OkScript.Domain;

public enum RuntimeStatus
{
    Stopped,
    Starting,
    WaitingForConnection,
    Connected,
    Stopping,
    Faulted
}

public sealed record RuntimeState(
    RuntimeStatus Status,
    int? ProcessId = null,
    string? Endpoint = null,
    string? ProjectDirectory = null,
    string? Message = null);
