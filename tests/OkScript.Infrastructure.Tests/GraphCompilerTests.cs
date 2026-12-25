using System.Text.Json;
using OkScript.Application.Compilation;
using OkScript.Application.Execution;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;
using OkScript.Infrastructure.Serialization;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class GraphCompilerTests
{
    private static string RepoRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "samples")))
                directory = directory.Parent;
            return directory?.FullName ?? throw new InvalidOperationException("Racine du depot introuvable.");
        }
    }

    private static WorkflowNode Node(string id, string type, object? config = null) =>
        WorkflowNode.Create(id, type, id, config);

    private static WorkflowConnection Edge(string from, string fromPort, string to, string toPort = WorkflowPort.In) =>
        new(from, fromPort, to, toPort);

    private static WorkflowGraph Graph(params WorkflowNode[] nodes) => Graph(nodes, []);

    private static WorkflowGraph Graph(WorkflowNode[] nodes, WorkflowConnection[] connections) =>
        new(2, "wf", "Test", nodes, connections);

    private static WorkflowGraph LinearGraph() => Graph(
        [
            Node("start", WorkflowNodeType.Start),
            Node("tap", WorkflowNodeType.AdbAction, new
            {
                worker = "ldplayer-adb", device_serial = "emulator-5554", action = "tap", x = 10, y = 20, timeout_seconds = 15, retries = 0
            }),
            Node("end", WorkflowNodeType.End)
        ],
        [
            Edge("start", WorkflowPort.Out, "tap"),
            Edge("tap", WorkflowPort.Out, "end")
        ]);

    [Fact]
    public async Task Compile_ValidGraph_ProducesExecutableGraph()
    {
        var compiler = new GraphCompiler();

        var result = await compiler.CompileAsync(LinearGraph(), CancellationToken.None);

        Assert.True(result.Success, string.Join(" | ", result.Issues.Select(i => $"{i.Code}: {i.Message}")));
        Assert.True(result.IsExecutable);
        Assert.Equal(2, result.ExecutableGraph!.SchemaVersion);
    }

    [Fact]
    public async Task Compile_InvalidGraph_WithOrphanConnection_IsRejected()
    {
        var graph = Graph(
            [Node("start", WorkflowNodeType.Start), Node("end", WorkflowNodeType.End)],
            [Edge("start", WorkflowPort.Out, "missing")]);
        var compiler = new GraphCompiler();

        var result = await compiler.CompileAsync(graph, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Code == "CONNECTION_ORPHAN_TARGET");
    }

    [Fact]
    public async Task Compile_UnknownNodeType_IsRejected()
    {
        var graph = Graph(
            [Node("start", WorkflowNodeType.Start), Node("mystery", "mystery"), Node("end", WorkflowNodeType.End)],
            [Edge("start", WorkflowPort.Out, "mystery"), Edge("mystery", WorkflowPort.Out, "end")]);
        var compiler = new GraphCompiler();

        var result = await compiler.CompileAsync(graph, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Code == "NODE_TYPE_UNKNOWN");
    }

    [Fact]
    public async Task Compile_CycleWithoutLoop_IsRejected()
    {
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("a", WorkflowNodeType.AdbAction, new { device_serial = "emulator-5554", action = "capture" }),
                Node("b", WorkflowNodeType.AdbAction, new { device_serial = "emulator-5554", action = "capture" })
            ],
            [
                Edge("start", WorkflowPort.Out, "a"),
                Edge("a", WorkflowPort.Out, "b"),
                Edge("b", WorkflowPort.Out, "a")
            ]);
        var compiler = new GraphCompiler();

        var result = await compiler.CompileAsync(graph, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Code == "UNCONTROLLED_CYCLE");
    }

    [Fact]
    public async Task Compile_BoundedLoop_IsAccepted()
    {
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("loop", WorkflowNodeType.Loop, new { max_iterations = 3, index_variable = "i" }),
                Node("body", WorkflowNodeType.AdbAction, new { device_serial = "emulator-5554", action = "capture" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Body, "body"),
                Edge("body", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Done, "end")
            ]);
        var compiler = new GraphCompiler();

        var result = await compiler.CompileAsync(graph, CancellationToken.None);

        Assert.True(result.Success, string.Join(" | ", result.Issues.Select(i => $"{i.Code}: {i.Message}")));
    }

    [Fact]
    public async Task Compile_LoopWithoutBound_IsRejected()
    {
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("loop", WorkflowNodeType.Loop, new { index_variable = "i" }),
                Node("body", WorkflowNodeType.AdbAction, new { device_serial = "emulator-5554", action = "capture" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Body, "body"),
                Edge("body", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Done, "end")
            ]);
        var compiler = new GraphCompiler();

        var result = await compiler.CompileAsync(graph, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Code == "LOOP_UNBOUNDED");
    }

    [Fact]
    public async Task Compile_DuplicateSourcePort_IsRejected()
    {
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("a", WorkflowNodeType.AdbAction, new { device_serial = "emulator-5554", action = "capture" }),
                Node("b", WorkflowNodeType.AdbAction, new { device_serial = "emulator-5554", action = "capture" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "a"),
                Edge("start", WorkflowPort.Out, "b"),
                Edge("a", WorkflowPort.Out, "end"),
                Edge("b", WorkflowPort.Out, "end")
            ]);
        var compiler = new GraphCompiler();

        var result = await compiler.CompileAsync(graph, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Issues, i => i.Code == "CONNECTION_DUPLICATE");
    }

    [Fact]
    public async Task Compile_CompiledGraph_ExecutesOnControlFlowEngine()
    {
        var worker = new CaptureWorker();
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var compiler = new GraphCompiler();
        var compiled = await compiler.CompileAsync(LinearGraph(), CancellationToken.None);
        var context = new WorkflowContextFactory().Create("exec-1", "emulator-5554");

        var result = await engine.ExecuteAsync(compiled.ExecutableGraph!, context, CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["tap"], worker.Executed);
    }

    [Fact]
    public void Converter_RoundTripsSchema2Graph()
    {
        var graph = LinearGraph() with
        {
            Metadata = new WorkflowGraphMetadata("desc", "author", MaxParallelism: 2)
        };
        var options = WorkflowGraphJsonConverter.CreateOptions();

        var json = JsonSerializer.Serialize(graph, options);
        var restored = JsonSerializer.Deserialize<WorkflowGraph>(json, options)!;

        Assert.Equal(2, restored.SchemaVersion);
        Assert.Equal("wf", restored.Id);
        Assert.Equal("Test", restored.Name);
        Assert.Equal(3, restored.Nodes.Count);
        Assert.Equal(2, restored.Connections.Count);
        Assert.Equal(2, restored.Metadata!.MaxParallelism);
        Assert.Equal("emulator-5554", restored.Nodes[1].Configuration.GetProperty("device_serial").GetString());
        Assert.Equal(2, WorkflowSchemaVersionReader.ReadVersion(json));
    }

    [Fact]
    public void Converter_ReadsLegacyV16Workflow_AsSchema2()
    {
        var json = """
        {
          "name": "Legacy WF",
          "description": "v1.6",
          "max_parallelism": 2,
          "steps": [
            { "id": "capture", "worker": "ldplayer-adb", "device_serial": "*", "action": "capture", "timeout_seconds": 30, "retries": 0 },
            { "id": "tap", "worker": "ldplayer-adb", "device_serial": "*", "action": "tap", "x": 100, "y": 100, "timeout_seconds": 30, "retries": 0 }
          ]
        }
        """;
        Assert.Equal(1, WorkflowSchemaVersionReader.ReadVersion(json));
        var options = WorkflowGraphJsonConverter.CreateOptions();

        var graph = JsonSerializer.Deserialize<WorkflowGraph>(json, options)!;

        Assert.Equal(2, graph.SchemaVersion);
        Assert.Equal(4, graph.Nodes.Count);
        Assert.Equal(3, graph.Connections.Count);
        Assert.Contains(graph.Nodes, n => n.Id == "tap" && n.Type == "ldplayer-adb");
    }

    [Fact]
    public async Task Compile_AllWorkflowSamples_AreImportableAndCompilable()
    {
        var samples = Directory.GetFiles(Path.Combine(RepoRoot, "samples"), "workflow-*.json");
        Assert.NotEmpty(samples);
        var options = WorkflowGraphJsonConverter.CreateOptions();
        var compiler = new GraphCompiler();

        foreach (var path in samples)
        {
            var json = await File.ReadAllTextAsync(path);
            Assert.Equal(1, WorkflowSchemaVersionReader.ReadVersion(json));
            var graph = JsonSerializer.Deserialize<WorkflowGraph>(json, options)!;
            var result = await compiler.CompileAsync(graph, CancellationToken.None);
            Assert.True(result.Success, $"{Path.GetFileName(path)} : {string.Join(" | ", result.Issues.Select(i => $"{i.Code}: {i.Message}"))}");
        }
    }

    [Fact]
    public void PolicySample_IsNotAWorkflow()
    {
        var json = File.ReadAllText(Path.Combine(RepoRoot, "samples", "visual-automation-policy.json"));

        Assert.Throws<InvalidDataException>(() => WorkflowSchemaVersionReader.ReadVersion(json));
    }

    private sealed class CaptureWorker : IWorkflowNodeExecutor
    {
        public string NodeType => WorkflowNodeType.AdbAction;
        public List<string> Executed { get; } = [];
        public Task<NodeExecutionResult> ExecuteAsync(WorkflowNode node, WorkflowExecutionContext context, CancellationToken cancellationToken)
        {
            Executed.Add(node.Id);
            return Task.FromResult(new NodeExecutionResult(true, WorkflowPort.Out, null, "ok"));
        }
    }
}
