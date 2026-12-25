using System.Text.Json;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class WorkflowGraphTests
{
    private static JsonElement EmptyConfig => JsonSerializer.SerializeToElement(new Dictionary<string, object?>());

    private static WorkflowNode Node(string id, string type = WorkflowNodeType.AdbAction, object? config = null) =>
        WorkflowNode.Create(id, type, id, config);

    [Fact]
    public void ValidGraph_HasNoIssues()
    {
        var graph = new WorkflowGraph(2, "wf-1", "Demo",
            [Node("start", WorkflowNodeType.Start), Node("tap")],
            [new WorkflowConnection("start", WorkflowPort.Out, "tap", WorkflowPort.In)]);

        var issues = new WorkflowGraphValidator().Validate(graph);

        Assert.Empty(issues);
    }

    [Fact]
    public void EmptyNodeIdentifier_IsRejected()
    {
        var graph = new WorkflowGraph(2, "wf-1", "Demo", [Node(" ")], []);

        var issues = new WorkflowGraphValidator().Validate(graph);

        Assert.Contains(issues, i => i.Code == "NODE_ID_EMPTY");
        Assert.Throws<InvalidDataException>(() => new WorkflowGraphValidator().EnsureValid(graph));
    }

    [Fact]
    public void OrphanConnection_IsRejected()
    {
        var graph = new WorkflowGraph(2, "wf-1", "Demo", [Node("tap")],
            [new WorkflowConnection("tap", WorkflowPort.Out, "missing", WorkflowPort.In)]);

        var issues = new WorkflowGraphValidator().Validate(graph);

        Assert.Contains(issues, i => i.Code == "CONNECTION_ORPHAN_TARGET");
    }

    [Fact]
    public void UnknownNodeType_IsRejected()
    {
        var graph = new WorkflowGraph(2, "wf-1", "Demo", [Node("n1", "not-a-type")], []);

        var issues = new WorkflowGraphValidator().Validate(graph);

        Assert.Contains(issues, i => i.Code == "NODE_TYPE_UNKNOWN");
    }

    [Fact]
    public void DuplicateNodeIdentifier_IsRejected()
    {
        var graph = new WorkflowGraph(2, "wf-1", "Demo", [Node("tap"), Node("TAP")], []);

        var issues = new WorkflowGraphValidator().Validate(graph);

        Assert.Contains(issues, i => i.Code == "NODE_ID_DUPLICATE");
    }

    [Fact]
    public void DeviceContexts_IsolateVariablesBetweenAAndB()
    {
        var factory = new WorkflowContextFactory();
        var contexts = factory.CreateForDevices("exec-1", ["emulator-5554", "emulator-5556"]);

        var a = contexts["emulator-5554"];
        var b = contexts["emulator-5556"];
        a.Variables.SetValue("count", 1);
        b.Variables.SetValue("count", 2);

        Assert.True(a.Variables.TryGetValue("count", out var valueA));
        Assert.Equal(1, valueA);
        Assert.True(b.Variables.TryGetValue("count", out var valueB));
        Assert.Equal(2, valueB);
        Assert.NotSame(a.Variables, b.Variables);
        Assert.Equal("emulator-5554", a.DeviceSerial);
        Assert.Equal("emulator-5556", b.DeviceSerial);
    }

    [Fact]
    public void VariableStore_SnapshotAndRestore_RoundTrips()
    {
        var store = new WorkflowVariableStore();
        store.SetValue("name", "demo");
        store.SetValue("count", 3);
        store.SetValue("flag", true);

        var snapshot = store.Snapshot();
        store.SetValue("count", 99);
        store.Remove("flag");
        store.SetValue("extra", "x");

        store.Restore(snapshot);

        Assert.Equal("demo", store.Snapshot()["name"]);
        Assert.Equal(3, store.Snapshot()["count"]);
        Assert.Equal(true, store.Snapshot()["flag"]);
        Assert.False(store.Snapshot().ContainsKey("extra"));
    }

    [Fact]
    public void ContextFactory_CreateFromSnapshot_UsesIndependentStore()
    {
        var factory = new WorkflowContextFactory();
        var source = new Dictionary<string, object?> { ["count"] = 5 };
        var restored = factory.CreateFromSnapshot("exec-2", "emulator-5554", source);
        var other = factory.CreateFromSnapshot("exec-2", "emulator-5556", source);

        restored.Variables.SetValue("count", 6);

        Assert.True(other.Variables.TryGetValue("count", out var otherValue));
        Assert.Equal(5, otherValue);
        Assert.Equal(5, source["count"]);
    }

    [Fact]
    public void ToGraph_V16Step_ProducesLinearGraph()
    {
        var definition = new WorkflowDefinition
        {
            Name = "legacy",
            Steps =
            [
                new WorkflowStep { Id = "one", Worker = "ldplayer-adb", DeviceSerial = "emulator-5554", Action = "tap", X = 1, Y = 2 },
                new WorkflowStep { Id = "two", Worker = "ldplayer-adb", DeviceSerial = "emulator-5554", Action = "capture" }
            ]
        };

        var graph = WorkflowDefinitionLoader.ToGraph(definition);

        Assert.Equal(1, graph.SchemaVersion);
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Connections);
        Assert.Equal("one", graph.Connections[0].SourceNodeId);
        Assert.Equal("two", graph.Connections[0].TargetNodeId);
        Assert.Empty(new WorkflowGraphValidator().Validate(graph));
    }

    [Fact]
    public async Task MultiDeviceRunner_GivesEachDeviceItsOwnContext()
    {
        var worker = new CaptureWorker();
        var runner = new MultiDeviceWorkflowRunner(new WorkflowEngine(new WorkerManager([worker])));
        var definition = new WorkflowDefinition
        {
            Name = "multi",
            MaxParallelism = 2,
            Steps =
            [
                new WorkflowStep { Id = "a1", Worker = "ldplayer-adb", DeviceSerial = "emulator-5554", Action = "capture" },
                new WorkflowStep { Id = "b1", Worker = "ldplayer-adb", DeviceSerial = "emulator-5556", Action = "capture" }
            ]
        };

        var result = await runner.ExecuteDetailedAsync(definition);

        var a = result.Devices.Single(d => d.DeviceSerial == "emulator-5554");
        var b = result.Devices.Single(d => d.DeviceSerial == "emulator-5556");
        Assert.NotNull(a.Context);
        Assert.NotNull(b.Context);
        Assert.NotSame(a.Context!.Variables, b.Context!.Variables);
        Assert.Single(a.Context.CompletedNodes);
        Assert.Single(b.Context.CompletedNodes);
    }

    private sealed class CaptureWorker : IWorkflowWorker
    {
        public string Name => "ldplayer-adb";
        public Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken) =>
            Task.FromResult(new WorkerExecutionResult(true, null));
    }
}
