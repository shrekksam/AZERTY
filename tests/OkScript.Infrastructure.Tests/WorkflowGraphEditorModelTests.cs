using OkScript.Application.Compilation;
using OkScript.Application.Editing;
using OkScript.Application.Execution;
using OkScript.Domain.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class WorkflowGraphEditorModelTests
{
    private static WorkflowGraphEditorModel ValidModel()
    {
        var model = new WorkflowGraphEditorModel { WorkflowName = "edition", MaxParallelism = 1 };
        model.AddNode(WorkflowNodeType.Start, 10, 10, id: "start");
        model.AddNode(WorkflowNodeType.AdbAction, 200, 10, id: "tap");
        model.AddNode(WorkflowNodeType.End, 400, 10, id: "end");
        model.Connect("start", WorkflowPort.Out, "tap", WorkflowPort.In);
        model.Connect("tap", WorkflowPort.Out, "end", WorkflowPort.In);
        return model;
    }

    [Fact]
    public void AddAndRemoveNode_UpdatesNodesAndConnections()
    {
        var model = ValidModel();
        var added = model.AddNode(WorkflowNodeType.Wait, 200, 200);

        Assert.StartsWith("wait_", added.Id);
        Assert.Equal(4, model.Nodes.Count);

        Assert.True(model.RemoveNode("tap"));
        Assert.Equal(3, model.Nodes.Count);
        Assert.Empty(model.Connections);
    }

    [Fact]
    public void ConnectAndDisconnect_ManageConnections()
    {
        var model = new WorkflowGraphEditorModel();
        model.AddNode(WorkflowNodeType.Start, id: "start");
        model.AddNode(WorkflowNodeType.End, id: "end");

        var connection = model.Connect("start", WorkflowPort.Out, "end", WorkflowPort.In);
        Assert.Single(model.Connections);

        Assert.Throws<InvalidDataException>(() => model.Connect("start", WorkflowPort.Out, "end", WorkflowPort.In));
        Assert.True(model.Disconnect(connection));
        Assert.Empty(model.Connections);
    }

    [Fact]
    public void Connect_UnknownNode_IsRejected()
    {
        var model = new WorkflowGraphEditorModel();
        model.AddNode(WorkflowNodeType.Start, id: "start");

        Assert.Throws<KeyNotFoundException>(() => model.Connect("start", WorkflowPort.Out, "missing", WorkflowPort.In));
    }

    [Fact]
    public void ToJsonAndLoadFromJson_RoundTripNodesPositionsAndConnections()
    {
        var model = ValidModel();
        model.MoveNode("tap", 321, 123);
        model.UpdateNode("tap", name: "Tap principal");
        model.Description = "description";

        var json = model.ToJson();
        var restored = new WorkflowGraphEditorModel();
        restored.LoadFromJson(json);

        Assert.Equal("edition", restored.WorkflowName);
        Assert.Equal(3, restored.Nodes.Count);
        Assert.Equal(2, restored.Connections.Count);
        var tap = restored.Nodes.Single(n => n.Id == "tap");
        Assert.Equal(321, tap.X);
        Assert.Equal(123, tap.Y);
        Assert.Equal("Tap principal", tap.Name);
    }

    [Fact]
    public void LoadFromJson_AcceptsLegacyV16Workflow()
    {
        var json = """
        {
          "name": "v1.6",
          "steps": [
            { "id": "capture", "worker": "ldplayer-adb", "device_serial": "*", "action": "capture", "timeout_seconds": 30, "retries": 0 }
          ]
        }
        """;
        var model = new WorkflowGraphEditorModel();

        model.LoadFromJson(json);

        Assert.Equal("v1.6", model.WorkflowName);
        Assert.Equal(3, model.Nodes.Count);
        Assert.Contains(model.Nodes, n => n.Id == "capture" && n.Type == WorkflowNodeType.AdbAction);
    }

    [Fact]
    public async Task Validate_ValidGraph_HasNoIssue()
    {
        var issues = await ValidModel().ValidateAsync();

        Assert.Empty(issues);
    }

    [Fact]
    public async Task Validate_UnboundedLoop_ReportsIssue()
    {
        var model = new WorkflowGraphEditorModel { WorkflowName = "loop" };
        model.AddNode(WorkflowNodeType.Start, id: "start");
        model.AddNode(WorkflowNodeType.Loop, id: "loop", configurationJson: """{"index_variable":"i"}""");
        model.AddNode(WorkflowNodeType.AdbAction, id: "body");
        model.AddNode(WorkflowNodeType.End, id: "end");
        model.Connect("start", WorkflowPort.Out, "loop", WorkflowPort.In);
        model.Connect("loop", WorkflowPort.Body, "body", WorkflowPort.In);
        model.Connect("body", WorkflowPort.Out, "loop", WorkflowPort.In);
        model.Connect("loop", WorkflowPort.Done, "end", WorkflowPort.In);

        var issues = await model.ValidateAsync();

        Assert.Contains(issues, i => i.Code == "LOOP_UNBOUNDED");
    }

    [Fact]
    public void UpdateNode_InvalidConfigurationJson_IsRejected()
    {
        var model = new WorkflowGraphEditorModel();
        model.AddNode(WorkflowNodeType.Wait, id: "wait");

        Assert.Throws<InvalidDataException>(() => model.UpdateNode("wait", configurationJson: "{ not json"));
    }

    [Fact]
    public void ApplyExecutionResult_ColorsLastNode()
    {
        var model = ValidModel();

        model.ApplyExecutionResult(new WorkflowExecutionResult(true, "succeeded", LastNodeId: "end"));
        Assert.Equal("succeeded", model.Nodes.Single(n => n.Id == "end").State);

        model.ApplyExecutionResult(new WorkflowExecutionResult(false, "failed", "PORT_NOT_CONNECTED", LastNodeId: "tap"));
        Assert.Equal("error", model.Nodes.Single(n => n.Id == "tap").State);
        Assert.Equal("idle", model.Nodes.Single(n => n.Id == "end").State);

        model.ApplyExecutionResult(new WorkflowExecutionResult(false, "failed", "NODE_FAILED", LastNodeId: "tap"));
        Assert.Equal("failed", model.Nodes.Single(n => n.Id == "tap").State);
    }

    [Fact]
    public async Task BuildGraph_CanBeCompiled()
    {
        var result = await new GraphCompiler().CompileAsync(ValidModel().BuildGraph(), CancellationToken.None);

        Assert.True(result.IsExecutable, string.Join(" | ", result.Issues.Select(i => $"{i.Code}: {i.Message}")));
    }
}
