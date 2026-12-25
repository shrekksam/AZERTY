using System.IO;
using OkScript.Application.Workflows;

namespace OkScript.App.Services;

/// <summary>Validates and loads workflow and task files for the main window.</summary>
public sealed class WorkflowFileService : IWorkflowFileService
{
    public bool IsValidWorkflowPath(string? path) => IsValidFile(path);

    public bool IsValidTaskPath(string? path) =>
        IsValidFile(path) && path!.EndsWith(".py", StringComparison.OrdinalIgnoreCase);

    public Task<WorkflowDefinition> LoadWorkflowAsync(string path, CancellationToken cancellationToken = default) =>
        WorkflowDefinitionLoader.LoadAsync(path, cancellationToken);

    private static bool IsValidFile(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(path);
}
