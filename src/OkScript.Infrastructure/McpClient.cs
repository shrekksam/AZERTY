using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OkScript.Infrastructure;

/// <summary>Client MCP Streamable HTTP pour le serveur local ok-script.</summary>
public sealed class McpClient : IAsyncDisposable
{
    public const string SupportedProtocolVersion = "2025-03-26";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Uri _endpoint;
    private readonly string _token;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _nextId;
    private string? _sessionId;
    private string _protocolVersion = SupportedProtocolVersion;
    private bool _initialized;
    private bool _disposed;

    public McpClient(McpConnectionInfo connection, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (!Uri.TryCreate(connection.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !(uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(uri.DnsSafeHost, out var ip) && IPAddress.IsLoopback(ip))))
            throw new ArgumentException("L'URL MCP doit être une adresse HTTP loopback.", nameof(connection));
        if (string.IsNullOrWhiteSpace(connection.Token))
            throw new ArgumentException("Le jeton MCP est manquant.", nameof(connection));
        _endpoint = uri;
        _token = connection.Token;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _ownsHttp = httpClient is null;
    }

    public bool IsInitialized => _initialized;
    public string? SessionId => _sessionId;

    public async Task<McpServerInfo?> InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_initialized) return null;
            var result = await SendRequestAsync("initialize", new JsonObject
            {
                ["protocolVersion"] = SupportedProtocolVersion,
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "OkScript-Hybrid-WPF", ["version"] = "0.2.0" }
            }, cancellationToken, includeProtocolHeader: false).ConfigureAwait(false);

            var root = result;
            var version = root.TryGetProperty("protocolVersion", out var pv) ? pv.GetString() : null;
            if (string.IsNullOrWhiteSpace(version))
                throw new McpProtocolException("Le serveur MCP n'a pas retourné de version de protocole.");
            _protocolVersion = version;
            McpServerInfo? server = null;
            if (root.TryGetProperty("serverInfo", out var serverInfo) && serverInfo.ValueKind == JsonValueKind.Object)
                server = serverInfo.Deserialize<McpServerInfo>(JsonOptions);

            await SendNotificationAsync("notifications/initialized", cancellationToken).ConfigureAwait(false);
            _initialized = true;
            return server;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<McpTool>> ListToolsAsync(CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        var result = await SendRequestAsync("tools/list", new JsonObject(), cancellationToken).ConfigureAwait(false);
        if (!result.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Array)
            throw new McpProtocolException("Réponse tools/list invalide : tableau 'tools' absent.");
        return tools.Deserialize<List<McpTool>>(JsonOptions) ?? [];
    }

    public async Task<McpToolCallResult> CallToolAsync(string name, JsonObject? arguments = null, CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Le nom de l'outil est obligatoire.", nameof(name));
        var parameters = new JsonObject { ["name"] = name, ["arguments"] = arguments?.DeepClone() ?? new JsonObject() };
        var result = await SendRequestAsync("tools/call", parameters, cancellationToken).ConfigureAwait(false);
        var call = result.Deserialize<McpToolCallResult>(JsonOptions) ?? throw new McpProtocolException("Réponse tools/call vide.");
        if (call.IsError) throw new McpProtocolException($"L'outil MCP '{name}' a signalé une erreur.");
        return call;
    }

    private async Task<JsonElement> SendRequestAsync(string method, JsonObject parameters, CancellationToken ct, bool includeProtocolHeader = true)
    {
        var id = Interlocked.Increment(ref _nextId);
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters };
        using var request = CreateRequest(body, includeProtocolHeader);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        CaptureSession(response);
        var payload = await ReadJsonRpcPayloadAsync(response, ct).ConfigureAwait(false);
        if (!payload.TryGetProperty("id", out var responseId) || responseId.GetInt32() != id)
            throw new McpProtocolException("Identifiant JSON-RPC de réponse incohérent.");
        if (payload.TryGetProperty("error", out var error))
        {
            var code = error.TryGetProperty("code", out var c) && c.TryGetInt32(out var ci) ? ci : (int?)null;
            var message = error.TryGetProperty("message", out var m) ? m.GetString() : "Erreur JSON-RPC inconnue.";
            throw new McpProtocolException(message ?? "Erreur JSON-RPC.", code, error.ToString());
        }
        if (!payload.TryGetProperty("result", out var result)) throw new McpProtocolException("Champ JSON-RPC 'result' absent.");
        return result.Clone();
    }

    private async Task SendNotificationAsync(string method, CancellationToken ct)
    {
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        using var request = CreateRequest(body, includeProtocolHeader: true);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        CaptureSession(response);
        if (response.StatusCode is not (HttpStatusCode.Accepted or HttpStatusCode.OK or HttpStatusCode.NoContent))
            throw new McpProtocolException($"Notification MCP refusée (HTTP {(int)response.StatusCode}).");
    }

    private HttpRequestMessage CreateRequest(JsonObject body, bool includeProtocolHeader)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (includeProtocolHeader) request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", _protocolVersion);
        if (!string.IsNullOrEmpty(_sessionId)) request.Headers.TryAddWithoutValidation("MCP-Session-Id", _sessionId);
        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return request;
    }

    private void CaptureSession(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("MCP-Session-Id", out var values))
            _sessionId = values.FirstOrDefault();
    }

    private static async Task<JsonElement> ReadJsonRpcPayloadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
            throw new McpProtocolException($"Erreur HTTP MCP {(int)response.StatusCode} ({response.ReasonPhrase}).");
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) throw new McpProtocolException("Réponse MCP vide.");
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            var data = text.Split('\n').Where(line => line.StartsWith("data:", StringComparison.Ordinal))
                .Select(line => line[5..].Trim()).Where(line => line.Length > 0 && line != "[DONE]").LastOrDefault();
            if (data is null) throw new McpProtocolException("Flux SSE MCP sans événement data exploitable.");
            text = data;
        }
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException ex) { throw new McpProtocolException($"Réponse JSON MCP invalide : {ex.Message}"); }
    }

    private void EnsureInitialized()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized) throw new InvalidOperationException("Initialiser la session MCP avant d'appeler les outils.");
    }

    /// <summary>Releases the session once; later calls are no-ops and later requests are refused.</summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _initialized = false;
        _sessionId = null;
        _gate.Dispose();
        if (_ownsHttp) _http.Dispose();
        return ValueTask.CompletedTask;
    }
}
