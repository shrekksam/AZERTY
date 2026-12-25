using System.Diagnostics;
using System.IO;
using System.Text.Json;
using OkScript.App.Composition;
using OkScript.Application.Workflows;
using OkScript.Infrastructure;
using OkScript.Infrastructure.LdPlayer;

namespace OkScript.App.Services;

/// <summary>
/// Owns the MCP connection: reads the local connection file, initializes the client, builds the
/// task/run/device services and the live workflow engine, and releases everything on reset or stop.
/// </summary>
public sealed class McpConnectionService : IMcpConnectionService
{
    private readonly McpConnectionInfoReader _reader = new();
    private readonly WorkflowEngineAccessor _engines;
    private readonly LdPlayerManager _ldPlayer;
    private readonly AdbBinaryCaptureService _capture;
    private readonly IAppLog _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private McpClient? _client;
    private OkScriptTaskService? _tasks;
    private OkScriptRunService? _runs;
    private McpDeviceService? _devices;
    private Process? _runtimeProcess;
    private IReadOnlyList<string> _deviceLines = [];
    private bool _disposed;

    public McpConnectionService(
        WorkflowEngineAccessor engines,
        LdPlayerManager ldPlayer,
        AdbBinaryCaptureService capture,
        IAppLog log)
    {
        _engines = engines ?? throw new ArgumentNullException(nameof(engines));
        _ldPlayer = ldPlayer ?? throw new ArgumentNullException(nameof(ldPlayer));
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public bool IsConnected { get; private set; }
    public bool HasVision { get; private set; }

    /// <summary>Vision service bound to the current MCP client, or null when analyze_image is unavailable.</summary>
    public VisionService? Vision { get; private set; }

    public int? RuntimeProcessId
    {
        get
        {
            try { return _runtimeProcess is { HasExited: false } process ? process.Id : null; }
            catch (InvalidOperationException) { return null; }
        }
    }

    public async Task<McpConnectionOutcome> ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var projectPath = Environment.GetEnvironmentVariable("OK_SCRIPT_PROJECT");
            if (string.IsNullOrWhiteSpace(projectPath) || !Directory.Exists(projectPath))
                return await ResetAsync("Non configuré", "Définir OK_SCRIPT_PROJECT vers le dossier du projet Python ok-script.").ConfigureAwait(false);

            try
            {
                var info = await _reader.ReadLatestAsync(projectPath, "logs/mcp/connections", cancellationToken).ConfigureAwait(false);
                if (info is null)
                    return await ResetAsync("Déconnecté", "Aucun fichier de connexion MCP valide trouvé.").ConfigureAwait(false);

                await ReleaseClientAsync().ConfigureAwait(false);
                try { _runtimeProcess = Process.GetProcessById(info.ProcessId); }
                catch (ArgumentException) { _runtimeProcess = null; }

                var client = new McpClient(info);
                _client = client;
                _log.Write(AppLogLevel.Information, "mcp", $"Connexion candidate détectée pour PID {info.ProcessId}.");
                var server = await client.InitializeAsync(cancellationToken).ConfigureAwait(false);
                var tools = await client.ListToolsAsync(cancellationToken).ConfigureAwait(false);

                _tasks = new OkScriptTaskService(client);
                _runs = new OkScriptRunService(_tasks);
                _devices = new McpDeviceService(client);
                var workers = new List<IWorkflowWorker>
                {
                    new OkScriptTaskWorkflowWorker(_runs, _tasks),
                    new LdPlayerAdbWorkflowWorker(new AdbInputService(_ldPlayer), _capture)
                };
                if (tools.Any(t => t.Name == "analyze_image"))
                {
                    Vision = new VisionService(client);
                    HasVision = true;
                    workers.Add(new VisionAnalysisWorkflowWorker(Vision));
                }
                else
                {
                    Vision = null;
                    HasVision = false;
                }

                _engines.Current = new WorkflowEngine(new WorkerManager(workers));
                IsConnected = true;
                var serverLabel = server?.Name is { Length: > 0 } serverName ? serverName : "serveur MCP";
                var details = $"{serverLabel} · PID {info.ProcessId}\n{tools.Count} outils disponibles : {string.Join(", ", tools.Select(t => t.Name))}";
                _log.Write(AppLogLevel.Information, "mcp", $"Connexion MCP établie : {tools.Count} outils.");
                return new McpConnectionOutcome(true, "Connecté", details, null);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _log.Write(AppLogLevel.Error, "mcp-connect", ex.Message, ex);
                return await ResetAsync("Erreur MCP", ex.Message).ConfigureAwait(false);
            }
        }
        finally { _gate.Release(); }
    }

    public async Task<string> ListTasksAsync(CancellationToken cancellationToken = default)
    {
        var tasks = _tasks ?? throw new InvalidOperationException("Connectez d'abord le runtime MCP.");
        var result = await tasks.ListTasksAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        return McpResultReader.ToDisplayText(result);
    }

    public async Task<TaskRunSubmission> StartTaskAsync(string absoluteTaskPath, CancellationToken cancellationToken = default)
    {
        var runs = _runs ?? throw new InvalidOperationException("Connectez d'abord le runtime MCP.");
        var record = await runs.StartTaskAsync(absoluteTaskPath, cancellationToken).ConfigureAwait(false);
        return new TaskRunSubmission(record.RunId, record.State, record.Phase, record.IsTerminal);
    }

    public async Task<TaskRunStatus> GetRunStatusAsync(string runId, CancellationToken cancellationToken = default)
    {
        var runs = _runs ?? throw new InvalidOperationException("Connectez d'abord le runtime MCP.");
        var record = await runs.GetStatusAsync(runId, cancellationToken).ConfigureAwait(false);
        var result = record.Result is { } value && value.ValueKind != JsonValueKind.Null ? value.ToString() : null;
        return new TaskRunStatus(record.RunId, record.State, record.Phase, record.IsTerminal, record.Error, record.LogPath, result);
    }

    public async Task<string> StopRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        var runs = _runs ?? throw new InvalidOperationException("Connectez d'abord le runtime MCP.");
        var result = await runs.StopAsync(runId).WaitAsync(cancellationToken).ConfigureAwait(false);
        return McpResultReader.ToDisplayText(result);
    }

    public async Task<string> RefreshDevicesAsync(CancellationToken cancellationToken = default)
    {
        var devices = _devices ?? throw new InvalidOperationException("Connectez d'abord le runtime MCP.");
        await devices.RefreshDevicesAsync(cancellationToken).ConfigureAwait(false);
        await Task.Delay(700, cancellationToken).ConfigureAwait(false);
        var list = await devices.ListDevicesAsync(cancellationToken).ConfigureAwait(false);
        _deviceLines = list.Select(device => device.ToString()).ToArray();
        return $"Inventaire périphériques : {list.Count} élément(s).";
    }

    public Task<IReadOnlyList<string>> GetDeviceLinesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_deviceLines);

    public async Task<string> CaptureConfiguredTargetAsync(CancellationToken cancellationToken = default)
    {
        var devices = _devices ?? throw new InvalidOperationException("Connectez d'abord le runtime MCP.");
        var result = await devices.CaptureConfiguredTargetAsync(cancellationToken).ConfigureAwait(false);
        return McpResultReader.ToDisplayText(result);
    }

    private Task<McpConnectionOutcome> ResetAsync(string status, string details)
    {
        return ResetCoreAsync(new McpConnectionOutcome(false, status, details, status == "Erreur MCP" ? details : null));
    }

    private async Task<McpConnectionOutcome> ResetCoreAsync(McpConnectionOutcome outcome)
    {
        await ReleaseClientAsync().ConfigureAwait(false);
        return outcome;
    }

    private async Task ReleaseClientAsync()
    {
        IsConnected = false;
        _tasks = null;
        _runs = null;
        _devices = null;
        Vision = null;
        HasVision = false;
        _deviceLines = [];

        if (_client is { } client)
        {
            _client = null;
            await client.DisposeAsync().ConfigureAwait(false);
        }
        if (_engines.Current is { } engine)
        {
            _engines.Current = null;
            await engine.DisposeAsync().ConfigureAwait(false);
        }
        if (_runtimeProcess is { } process)
        {
            _runtimeProcess = null;
            process.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { await ReleaseClientAsync().ConfigureAwait(false); }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
