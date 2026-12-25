using Xunit;
using System.Net;
using System.Text;
using OkScript.Infrastructure;

namespace OkScript.Infrastructure.Tests;

public sealed class OkScriptTaskServiceTests
{
    [Fact]
    public async Task RunCode_IsDisabledUnlessDeveloperModeIsExplicitlyEnabled()
    {
        await using var client = new McpClient(Connection(), new HttpClient(new NoRequestHandler()));
        var tasks = new OkScriptTaskService(client);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tasks.RunCodeAsync("print('unsafe')"));
    }

    [Fact]
    public async Task RunTask_RequiresAbsolutePath()
    {
        await using var client = new McpClient(Connection(), new HttpClient(new NoRequestHandler()));
        var tasks = new OkScriptTaskService(client);
        await Assert.ThrowsAsync<ArgumentException>(() => tasks.RunTaskAsync("tasks\\daily.py"));
    }

    [Fact]
    public async Task RunTask_UsesSourceToolNameAndFilePathArgument()
    {
        var handler = new ScriptedHandler(
            (_, _) => Json("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-03-26"}}"""),
            (_, _) => new HttpResponseMessage(HttpStatusCode.Accepted),
            (request, _) =>
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                Assert.Contains("\"method\":\"tools/call\"", body);
                Assert.Contains("\"name\":\"run_task\"", body);
                Assert.Contains("\"file_path\":\"C:\\\\ok\\\\tasks\\\\daily.py\"", body);
                return Json("""{"jsonrpc":"2.0","id":2,"result":{"content":[{"type":"text","text":"started"}]}}""");
            });
        await using var client = new McpClient(Connection(), new HttpClient(handler));
        await client.InitializeAsync();
        var service = new OkScriptTaskService(client);
        var result = await service.RunTaskAsync("C:\\ok\\tasks\\daily.py");
        Assert.Single(result.Content);
    }

    private static McpConnectionInfo Connection() => new()
    {
        Url = "http://127.0.0.1:8765/mcp", Token = "test-secret", ProcessId = 1,
        ProcessStartTime = 0, ProjectDirectory = Path.GetTempPath()
    };
    private static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK) { Content = new StringContent(value, Encoding.UTF8, "application/json") };

    private sealed class NoRequestHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No HTTP request should be sent.");
    }

    private sealed class ScriptedHandler(params Func<HttpRequestMessage, CancellationToken, HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, CancellationToken, HttpResponseMessage>> _replies = new(replies);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_replies.Dequeue()(request, cancellationToken));
    }
}
