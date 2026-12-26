using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OkScript.Application.Scheduling;
using OkScript.Application.Workflows;
using OkScript.ControlApi;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Configuration;
using OkScript.Domain.Workflows;
using Xunit;

namespace OkScript.ControlApi.Tests;

public sealed class FakeWorkflowEngine : IWorkflowExecutionEngine
{
    private readonly object _sync = new();
    public Func<WorkflowDefinition, WorkflowExecutionContext, CancellationToken, Task<WorkflowRunResult>> Handler { get; set; } =
        (definition, _, _) => Task.FromResult(Success(definition));

    public int Calls;
    public WorkflowDefinition? LastDefinition { get; private set; }
    public WorkflowExecutionContext? LastContext { get; private set; }
    public List<string[]> StepIdsPerCall { get; } = [];

    public Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        WorkflowExecutionContext context,
        IProgress<(string StepId, string State, int Attempt)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            Calls++;
            LastDefinition = definition;
            LastContext = context;
            StepIdsPerCall.Add(definition.Steps.Select(step => step.Id).ToArray());
        }
        return Handler(definition, context, cancellationToken);
    }

    public static WorkflowRunResult Success(WorkflowDefinition definition) => new(
        definition.Name,
        "succeeded",
        definition.Steps.Select(step => new WorkflowStepResult(step.Id, "succeeded", 1)).ToArray(),
        DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow);
}

public sealed class FakeDeviceInventory : ISchedulerDeviceInventory
{
    public IReadOnlyList<string> Serials { get; set; } = ["emulator-5554"];

    public Task<IReadOnlyList<string>> GetAvailableSerialsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Serials);
}

/// <summary>Starts the real control API on a free loopback port with a temporary database and workflow directory.</summary>
public sealed class ControlApiFixture : IAsyncDisposable
{
    public const string OperatorKey = "operator-key-0123456789";
    public const string DevicesKey = "devices-key-0123456789";

    private readonly string _root;
    private readonly WebApplication _app;

    private ControlApiFixture(string root, WebApplication app, HttpClient client, FakeWorkflowEngine engine, FakeDeviceInventory inventory)
    {
        _root = root;
        _app = app;
        Client = client;
        Engine = engine;
        Inventory = inventory;
    }

    public HttpClient Client { get; }
    public FakeWorkflowEngine Engine { get; }
    public FakeDeviceInventory Inventory { get; }
    public string WorkflowsDirectory => Path.Combine(_root, "workflows");
    public string DemoWorkflowPath => Path.Combine(WorkflowsDirectory, "demo.json");
    public IServiceProvider Services => _app.Services;

    public static async Task<ControlApiFixture> StartAsync(ApiSecurityOptions? security = null, Action<IServiceCollection>? configure = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "okscript-controlapi-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workflows = Path.Combine(root, "workflows");
        Directory.CreateDirectory(workflows);
        File.WriteAllText(Path.Combine(workflows, "task.py"), "class Task: pass\n");
        File.WriteAllText(Path.Combine(workflows, "demo.json"), """
            {
              "name": "Demo Flow",
              "steps": [
                { "id": "step1", "worker": "okscript-task", "file": "task.py" },
                { "id": "step2", "worker": "okscript-task", "file": "task.py" }
              ]
            }
            """);

        var port = FreePort();
        var options = new ControlApiOptions
        {
            Host = "127.0.0.1",
            Port = port,
            DatabasePath = Path.Combine(root, "okscript.db"),
            ProjectDirectory = root,
            WorkflowsDirectory = workflows
        };
        security ??= new ApiSecurityOptions
        {
            ApiKeys =
            [
                new ApiKeyDefinition("operator", OperatorKey, ApiAuthorizationPolicy.AllScopes),
                new ApiKeyDefinition("devices-reader", DevicesKey, [ApiAuthorizationPolicy.DevicesRead])
            ]
        };

        var engine = new FakeWorkflowEngine();
        var inventory = new FakeDeviceInventory();
        var app = ControlApiHost.Create(options, security, services =>
        {
            services.AddSingleton<IWorkflowExecutionEngine>(engine);
            services.AddSingleton<ISchedulerDeviceInventory>(inventory);
            configure?.Invoke(services);
        });
        await app.StartAsync();
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
        return new ControlApiFixture(root, app, client, engine, inventory);
    }

    public HttpRequestMessage CreateRequest(HttpMethod method, string path, string? apiKey = OperatorKey, string? jsonBody = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (apiKey is not null) request.Headers.Add("X-API-Key", apiKey);
        if (jsonBody is not null) request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        return request;
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? apiKey = OperatorKey, string? jsonBody = null)
    {
        using var request = CreateRequest(method, path, apiKey, jsonBody);
        return await Client.SendAsync(request);
    }

    public static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text);
    }

    public static async Task<JsonElement> WaitForStateAsync(
        ControlApiFixture fixture, string executionId, string expectedState, int timeoutSeconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        JsonElement last = default;
        while (DateTime.UtcNow < deadline)
        {
            using var response = await fixture.SendAsync(HttpMethod.Get, "/api/v1/executions/" + executionId);
            using var document = await ReadJsonAsync(response);
            last = document.RootElement.Clone();
            if (last.TryGetProperty("state", out var state) &&
                string.Equals(state.GetString(), expectedState, StringComparison.OrdinalIgnoreCase))
                return last;
            await Task.Delay(50);
        }
        throw new TimeoutException($"L'execution {executionId} n'a pas atteint l'etat '{expectedState}' : {last}");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _app.StopAsync(timeout.Token);
        }
        catch { }
        try { await _app.DisposeAsync(); } catch { }
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }
}
