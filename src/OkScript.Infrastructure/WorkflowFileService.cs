using OkScript.Application.Workflows;

namespace OkScript.Infrastructure;

public sealed class WorkflowFileService
{
    public Task<WorkflowDefinition> LoadAsync(string path, CancellationToken cancellationToken = default) =>
        WorkflowDefinitionLoader.LoadAsync(path, cancellationToken);
}
