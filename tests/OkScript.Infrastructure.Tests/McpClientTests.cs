using Xunit;
using System.Net;
using System.Text;
using OkScript.Infrastructure;

namespace OkScript.Infrastructure.Tests;

public sealed class McpClientTests
{
    [Fact]
    public async Task Initialize_ThenListTools_UsesBearerAndSessionHeaders()
    {
        var handler = new QueueHandler(
            (request, _) =>
            {
                Assert.Equal("Bearer test-secret", request.Headers.Authorization?.ToString());
                Assert.Equal("initialize", ReadMethod(request));
                var response = JsonResponse("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-03-26","serverInfo":{"name":"ok-script","version":"3.0.28"}}}""");
                response.Headers.Add("MCP-Session-Id", "session-abc");
                return Task.FromResult(response);
            },
            (request, _) =>
            {
                Assert.Equal("notifications/initialized", ReadMethod(request));
                Assert.Equal("session-abc", request.Headers.GetValues("MCP-Session-Id").Single());
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
            },
            (request, _) =>
            {
                Assert.Equal("tools/list", ReadMethod(request));
                Assert.Equal("2025-03-26", request.Headers.GetValues("MCP-Protocol-Version").Single());
                Assert.Equal("session-abc", request.Headers.GetValues("MCP-Session-Id").Single());
                return Task.FromResult(JsonResponse("""{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"list_tasks","description":"List tasks"}]}}"""));
            });

        await using var client = new McpClient(Connection(), new HttpClient(handler));
        var server = await client.InitializeAsync();
        var tools = await client.ListToolsAsync();

        Assert.Equal("ok-script", server?.Name);
        Assert.True(client.IsInitialized);
        Assert.Single(tools);
        Assert.Equal("list_tasks", tools[0].Name);
    }

    [Fact]
    public async Task CallTool_SendsArgumentsAndReturnsContent()
    {
        var handler = new QueueHandler(
            (_, _) => Task.FromResult(JsonResponse("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-03-26"}}""")),
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted)),
            (request, _) =>
            {
                Assert.Equal("tools/call", ReadMethod(request));
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert.Contains("\"name\":\"list_tasks\"", body);
                Assert.Contains("\"filter\":\"daily\"", body);
                return Task.FromResult(JsonResponse("""{"jsonrpc":"2.0","id":2,"result":{"content":[{"type":"text","text":"ok"}]}}"""));
            });

        await using var client = new McpClient(Connection(), new HttpClient(handler));
        await client.InitializeAsync();
        var result = await client.CallToolAsync("list_tasks", System.Text.Json.Nodes.JsonNode.Parse("{\"filter\":\"daily\"}")!.AsObject());
        Assert.Single(result.Content);
        Assert.False(result.IsError);
    }

    [Fact]
    public async Task ListTools_AcceptsSingleEventSseResponse()
    {
        var handler = new QueueHandler(
            (_, _) => Task.FromResult(JsonResponse("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-03-26"}}""")),
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted)),
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":2,\"result\":{\"tools\":[]}}\n\n", Encoding.UTF8, "text/event-stream")
            }));
        await using var client = new McpClient(Connection(), new HttpClient(handler));
        await client.InitializeAsync();
        var tools = await client.ListToolsAsync();
        Assert.Empty(tools);
    }

    [Fact]
    public async Task JsonRpcError_IsRaisedAsProtocolException()
    {
        var handler = new QueueHandler(
            (_, _) => Task.FromResult(JsonResponse("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-03-26"}}""")),
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted)),
            (_, _) => Task.FromResult(JsonResponse("""{"jsonrpc":"2.0","id":2,"error":{"code":-32601,"message":"Method not found"}}""")));
        await using var client = new McpClient(Connection(), new HttpClient(handler));
        await client.InitializeAsync();
        var error = await Assert.ThrowsAsync<McpProtocolException>(() => client.ListToolsAsync());
        Assert.Equal(-32601, error.ErrorCode);
        Assert.Contains("Method not found", error.Message);
    }

    [Fact]
    public void NonLoopbackEndpoint_IsRejected()
    {
        var connection = Connection() with { Url = "http://example.com/mcp" };
        Assert.Throws<ArgumentException>(() => new McpClient(connection));
    }

    private static McpConnectionInfo Connection() => new()
    {
        Url = "http://127.0.0.1:8765/mcp", Token = "test-secret", ProcessId = 123,
        ProcessStartTime = 0, ProjectDirectory = Path.GetTempPath()
    };

    private static string ReadMethod(HttpRequestMessage request)
    {
        var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("method").GetString()!;
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class QueueHandler(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] responses) : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _responses = new(responses);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_responses.Count == 0) throw new InvalidOperationException("Unexpected HTTP request.");
            return _responses.Dequeue()(request, cancellationToken);
        }
    }
}
