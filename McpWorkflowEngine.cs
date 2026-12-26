using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;
using OkScript.Infrastructure;
using OkScript.Infrastructure.LdPlayer;
using OkScript.Infrastructure.Mcp;

namespace OkScript.ControlApi.Services;

/// <summary>
/// Lazily connects to the local ok-script MCP runtime (dynamic port from the connection file)
/// and runs workflows with the shared workflow engine and the same workers as the WPF application.
/// </summary>
public sealed class McpWorkflowEngine : IWorkflowExecutionEngine, IAsyncDisposable
{
    private readonly string _projectDirectory;
    private readonly LdPlayerManager _ldPlayer;
    private readonly AdbBinaryCaptureService _capture;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WorkflowEngine? _engine;
    private McpClient? _client;
    private bool _disposed;

    public McpWorkflowEngine(string projectDirectory, LdPlayerManager ldPlayer, AdbBinaryCaptureService capture)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            throw new ArgumentException("Le repertoire du projet est obligatoire.", nameof(projectDirectory));
        _projectDirectory = Path.GetFullPath(projectDirectory);
        _ldPlayer = ldPlayer ?? throw new ArgumentNullException(nameof(ldPlayer));
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
    }

    public async Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        WorkflowExecutionContext context,
        IProgress<(string StepId, string State, int Attempt)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var engine = await GetEngineAsync(cancellationToken).ConfigureAwait(false);
        return await engine.ExecuteAsync(definition, context, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<WorkflowEngine> GetEngineAsync(CancellationToken cancellationToken)
    {
        if (_engine is not null) return _engine;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_engine is not null) return _engine;

            var discovery = new McpConnectionDiscovery(_projectDirectory);
            var connection = await discovery.ReadLatestAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException(
                    "Runtime MCP introuvable : aucun fichier de connexion valide dans logs/mcp/connections.");
            var client = new McpClient(connection);
            _client = client;
            await client.InitializeAsync(cancellationToken).ConfigureAwait(false);
            var tools = await client.ListToolsAsync(cancellationToken).ConfigureAwait(false);
            var tasks = new OkScriptTaskService(client);
            var runs = new OkScriptRunService(tasks);
            var workers = new List<IWorkflowWorker>
            {
                new OkScriptTaskWorkflowWorker(runs, tasks),
                new LdPlayerAdbWorkflowWorker(new AdbInputService(_ldPlayer), _capture)
            };
            if (tools.Any(tool => tool.Name == "analyze_image"))
                workers.Add(new VisionAnalysisWorkflowWorker(new VisionService(client)));
            _engine = new WorkflowEngine(new WorkerManager(workers));
            return _engine;
        }
        catch
        {
            if (_client is not null)
            {
                await _client.DisposeAsync().ConfigureAwait(false);
                _client = null;
            }
            throw;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_engine is not null) await _engine.DisposeAsync().ConfigureAwait(false);
        if (_client is not null) await _client.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
