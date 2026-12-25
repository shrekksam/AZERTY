using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Compilation;

public sealed record GraphCompilationResult(
    bool Success,
    WorkflowGraph? ExecutableGraph,
    IReadOnlyList<WorkflowValidationIssue> Issues,
    string? Summary = null)
{
    public bool IsExecutable => Success && ExecutableGraph is not null;

    public static GraphCompilationResult Ok(WorkflowGraph graph) =>
        new(true, graph, Array.Empty<WorkflowValidationIssue>(), "Graphe compile.");

    public static GraphCompilationResult Failed(IReadOnlyList<WorkflowValidationIssue> issues) =>
        new(false, null, issues, $"{issues.Count} probleme(s) de compilation.");
}
