using System.Text.Json.Nodes;

namespace OkScript.Infrastructure;

/// <summary>Façade typée sur les outils de tâches réellement exposés par ok-script 3.0.28.</summary>
public sealed class OkScriptTaskService(McpClient client, bool allowArbitraryCodeExecution = false)
{
    private readonly McpClient _client = client ?? throw new ArgumentNullException(nameof(client));
    private readonly bool _allowArbitraryCodeExecution = allowArbitraryCodeExecution;

    public Task<McpToolCallResult> ListTasksAsync(CancellationToken cancellationToken = default) =>
        _client.CallToolAsync("list_tasks", cancellationToken: cancellationToken);

    public Task<McpToolCallResult> ReloadTasksAsync(IReadOnlyCollection<string>? taskIds = null, CancellationToken cancellationToken = default)
    {
        JsonObject? args = null;
        if (taskIds is not null)
        {
            if (taskIds.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("Chaque task_id doit être renseigné.", nameof(taskIds));
            args = new JsonObject { ["task_ids"] = new JsonArray(taskIds.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()) };
        }
        return _client.CallToolAsync("reload_tasks", args, cancellationToken);
    }

    public Task<McpToolCallResult> RunTaskAsync(string absoluteFilePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(absoluteFilePath) || !Path.IsPathFullyQualified(absoluteFilePath))
            throw new ArgumentException("run_task exige le chemin absolu du fichier de tâche.", nameof(absoluteFilePath));
        return _client.CallToolAsync("run_task", new JsonObject { ["file_path"] = absoluteFilePath }, cancellationToken);
    }

    /// <summary>Exécute du Python arbitraire avec les droits du runtime ; désactivé par défaut.</summary>
    public Task<McpToolCallResult> RunCodeAsync(string source, CancellationToken cancellationToken = default)
    {
        if (!_allowArbitraryCodeExecution)
            throw new InvalidOperationException("run_code est désactivé. Activez explicitement le mode développeur pour autoriser du Python arbitraire.");
        if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("Le code source est vide.", nameof(source));
        return _client.CallToolAsync("run_code", new JsonObject { ["source"] = source }, cancellationToken);
    }

    public Task<McpToolCallResult> GetRunStatusAsync(string runId, CancellationToken cancellationToken = default) =>
        _client.CallToolAsync("get_run_status", RequiredId("run_id", runId), cancellationToken);

    public Task<McpToolCallResult> StopTaskAsync(string runId, CancellationToken cancellationToken = default) =>
        _client.CallToolAsync("stop_task", RequiredId("run_id", runId), cancellationToken);

    public Task<McpToolCallResult> RequestRuntimeExitAsync(string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("Une raison d'arrêt est obligatoire.", nameof(reason));
        return _client.CallToolAsync("exit_process", new JsonObject { ["reason"] = reason }, cancellationToken);
    }

    public Task<McpToolCallResult> ScreenshotAsync(CancellationToken cancellationToken = default) =>
        _client.CallToolAsync("screenshot", cancellationToken: cancellationToken);

    private static JsonObject RequiredId(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("L'identifiant est obligatoire.", key);
        return new JsonObject { [key] = value };
    }
}
