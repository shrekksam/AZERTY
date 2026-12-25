using OkScript.Infrastructure.Security;

namespace OkScript.Infrastructure.Mcp;

public sealed record McpHealthSnapshot(
    bool IsHealthy,
    string State,
    string? Endpoint,
    int? ProcessId,
    int ToolCount,
    IReadOnlyList<string> Capabilities,
    int ConsecutiveFailures,
    DateTimeOffset? LastSuccessAt,
    DateTimeOffset? LastFailureAt,
    string? LastError,
    DateTimeOffset CapturedAt);

public interface IMcpHealthMonitor
{
    Task<McpHealthSnapshot> CheckAsync(CancellationToken cancellationToken);
}

/// <summary>Probes the MCP server: connection discovery, Bearer session, exposed tools, timeout and error masking.</summary>
public delegate Task<IReadOnlyList<McpTool>> McpToolProbe(McpConnectionInfo connection, CancellationToken cancellationToken);

/// <summary>
/// Health monitor of the local MCP server. The connection comes from dynamic discovery
/// (<c>logs/mcp/connections/&lt;pid&gt;-&lt;port&gt;.json</c>); each check runs under the request timeout
/// policy, refreshes the exposed capabilities and never stores or logs the Bearer token.
/// </summary>
public sealed class McpHealthMonitor : IMcpHealthMonitor, IDisposable
{
    private readonly McpConnectionDiscovery _discovery;
    private readonly McpRequestTimeoutPolicy _timeouts;
    private readonly McpCapabilityRegistry _capabilities;
    private readonly McpToolProbe _probe;
    private readonly ISensitiveDataRedactor _redactor;
    private readonly Func<DateTimeOffset> _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _consecutiveFailures;
    private DateTimeOffset? _lastSuccessAt;
    private DateTimeOffset? _lastFailureAt;
    private string? _lastError;

    public McpHealthMonitor(
        McpConnectionDiscovery discovery,
        McpRequestTimeoutPolicy? timeouts = null,
        McpCapabilityRegistry? capabilities = null,
        McpToolProbe? probe = null,
        ISensitiveDataRedactor? redactor = null,
        Func<DateTimeOffset>? clock = null)
    {
        _discovery = discovery ?? throw new ArgumentNullException(nameof(discovery));
        _timeouts = timeouts ?? new McpRequestTimeoutPolicy();
        _capabilities = capabilities ?? new McpCapabilityRegistry();
        _probe = probe ?? DefaultProbe;
        _redactor = redactor ?? new SensitiveDataRedactor();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public McpCapabilityRegistry Capabilities => _capabilities;

    public async Task<McpHealthSnapshot> CheckAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock();
            var candidate = _discovery.DiscoverLatest();
            if (candidate is null)
                return Failure(cancellationToken, "unavailable", null, null, "Aucune connexion MCP locale trouvee.", now);

            var info = candidate.Info;
            try
            {
                var tools = await _timeouts.ExecuteAsync(
                    "tools/list",
                    token => _probe(info, token),
                    cancellationToken).ConfigureAwait(false);

                _capabilities.Replace(tools, now);
                _consecutiveFailures = 0;
                _lastSuccessAt = now;
                _lastError = null;
                var names = _capabilities.Names;
                return new McpHealthSnapshot(
                    true, "healthy", info.Url, candidate.ProcessId, names.Count, names,
                    0, _lastSuccessAt, _lastFailureAt, null, now);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var message = ex is OperationCanceledException
                    ? "Delai MCP depasse."
                    : _redactor.Redact(ex.Message.Length == 0 ? ex.GetType().Name : ex.Message);
                return Failure(cancellationToken, "unhealthy", info.Url, candidate.ProcessId, message, now);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private McpHealthSnapshot Failure(
        CancellationToken cancellationToken, string state, string? endpoint, int? processId, string error, DateTimeOffset now)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _consecutiveFailures++;
        _lastFailureAt = now;
        _lastError = error;
        return new McpHealthSnapshot(
            false, state, endpoint, processId, _capabilities.Count, _capabilities.Names,
            _consecutiveFailures, _lastSuccessAt, _lastFailureAt, _lastError, now);
    }

    private static async Task<IReadOnlyList<McpTool>> DefaultProbe(McpConnectionInfo connection, CancellationToken cancellationToken)
    {
        await using var client = new McpClient(connection);
        await client.InitializeAsync(cancellationToken).ConfigureAwait(false);
        return await client.ListToolsAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _gate.Dispose();
}
