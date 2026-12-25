namespace OkScript.Domain.Workflows;

public sealed record WorkflowConnection(
    string SourceNodeId,
    string SourcePort,
    string TargetNodeId,
    string TargetPort);
