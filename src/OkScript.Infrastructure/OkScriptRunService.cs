namespace OkScript.Infrastructure;

/// <summary>Commandes typées et suivi d'exécution des runs MCP ok-script.</summary>
public sealed class OkScriptRunService(OkScriptTaskService tasks)
{
    private readonly OkScriptTaskService _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));

    public async Task<McpRunRecord> StartTaskAsync(string absoluteFilePath, CancellationToken cancellationToken = default)
    {
        var result = await _tasks.RunTaskAsync(absoluteFilePath, cancellationToken).ConfigureAwait(false);
        return McpRunRecord.FromToolResult(result);
    }

    public async Task<McpRunRecord> GetStatusAsync(string runId, CancellationToken cancellationToken = default)
    {
        var result = await _tasks.GetRunStatusAsync(runId, cancellationToken).ConfigureAwait(false);
        return McpRunRecord.FromToolResult(result);
    }

    public Task<McpToolCallResult> StopAsync(string runId, CancellationToken cancellationToken = default) =>
        _tasks.StopTaskAsync(runId, cancellationToken);
}
