namespace OkScript.Domain.Workflows;

public sealed record WorkflowGraphMetadata(
    string? Description = null,
    string? Author = null,
    string? CreatedAt = null,
    string? UpdatedAt = null,
    int MaxParallelism = 1);
