namespace OkScript.Domain.Workflows;

public sealed record WorkflowGraph(
    int SchemaVersion,
    string Id,
    string Name,
    IReadOnlyList<WorkflowNode> Nodes,
    IReadOnlyList<WorkflowConnection> Connections)
{
    public WorkflowGraphMetadata? Metadata { get; init; }
}
