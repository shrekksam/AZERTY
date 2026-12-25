using OkScript.Domain.Workflows;

namespace OkScript.Application.Compilation;

public interface IWorkflowGraphCompiler
{
    Task<GraphCompilationResult> CompileAsync(
        WorkflowGraph graph,
        CancellationToken cancellationToken);
}
