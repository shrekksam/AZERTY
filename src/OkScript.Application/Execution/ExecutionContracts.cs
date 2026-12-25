using OkScript.Domain.Workflows;

namespace OkScript.Application.Execution;

public interface IWorkflowNodeExecutor
{
    string NodeType { get; }
    Task<NodeExecutionResult> ExecuteAsync(
        WorkflowNode node,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken);
}

public sealed record NodeExecutionResult(
    bool Success,
    string? NextPort,
    string? ErrorCode,
    string? Message);

public sealed record WorkflowExecutionResult(
    bool Success,
    string State,
    string? ErrorCode = null,
    string? Message = null,
    IReadOnlyList<NodeExecutionResult>? NodeResults = null,
    string? LastNodeId = null,
    int ExecutedNodes = 0);

public interface IControlFlowEngine
{
    Task<WorkflowExecutionResult> ExecuteAsync(
        WorkflowGraph graph,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken);
}
