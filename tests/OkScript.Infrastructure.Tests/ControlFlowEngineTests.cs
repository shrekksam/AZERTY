using System.Text.Json;
using OkScript.Application.Conditions;
using OkScript.Application.Execution;
using OkScript.Application.Workflows;
using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class ControlFlowEngineTests
{
    private static WorkflowExecutionContext Context(Action<WorkflowVariableStore>? seed = null, CancellationToken ct = default)
    {
        var store = new WorkflowVariableStore();
        seed?.Invoke(store);
        return new WorkflowContextFactory().Create("exec-1", "emulator-5554", store, ct);
    }

    private static WorkflowNode Node(string id, string type, object? config = null) =>
        WorkflowNode.Create(id, type, id, config);

    private static WorkflowConnection Edge(string from, string fromPort, string to, string toPort = WorkflowPort.In) =>
        new(from, fromPort, to, toPort);

    private static WorkflowGraph Graph(params WorkflowNode[] nodes) => Graph(nodes, []);

    private static WorkflowGraph Graph(WorkflowNode[] nodes, WorkflowConnection[] connections) =>
        new(2, "wf", "Test", nodes, connections);

    private static object VariableCondition(string variable) => new
    {
        evaluator_type = "variable",
        left = new { kind = "variable", name = variable }
    };

    [Fact]
    public async Task IfTrue_TakesTrueBranch()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("if", WorkflowNodeType.If, VariableCondition("flag")),
                Node("yes", WorkflowNodeType.AdbAction, new { id = "yes" }),
                Node("no", WorkflowNodeType.AdbAction, new { id = "no" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "if"),
                Edge("if", WorkflowPort.True, "yes"),
                Edge("if", WorkflowPort.False, "no"),
                Edge("yes", WorkflowPort.Out, "end"),
                Edge("no", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(s => s.SetValue("flag", true)), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["yes"], worker.Executed);
    }

    [Fact]
    public async Task IfFalse_TakesElseBranch()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("if", WorkflowNodeType.If, VariableCondition("flag")),
                Node("yes", WorkflowNodeType.AdbAction, new { id = "yes" }),
                Node("no", WorkflowNodeType.AdbAction, new { id = "no" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "if"),
                Edge("if", WorkflowPort.True, "yes"),
                Edge("if", WorkflowPort.False, "no"),
                Edge("yes", WorkflowPort.Out, "end"),
                Edge("no", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(s => s.SetValue("flag", false)), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["no"], worker.Executed);
    }

    [Fact]
    public async Task If_MissingSelectedPortConnection_FailsExplicitly()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("if", WorkflowNodeType.If, VariableCondition("flag")),
                Node("yes", WorkflowNodeType.AdbAction, new { id = "yes" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "if"),
                Edge("if", WorkflowPort.True, "yes"),
                Edge("yes", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(s => s.SetValue("flag", false)), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("PORT_NOT_CONNECTED", result.ErrorCode);
    }

    [Fact]
    public async Task Loop_BoundedByMaxIterations_WritesIndexVariable()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("loop", WorkflowNodeType.Loop, new { max_iterations = 3, index_variable = "i" }),
                Node("body", WorkflowNodeType.AdbAction, new { id = "body" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Body, "body"),
                Edge("body", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Done, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["body", "body", "body"], worker.Executed);
        Assert.Equal(["0", "1", "2"], worker.ObservedIndexes);
    }

    [Fact]
    public async Task Loop_StopsWhenConditionBecomesFalse()
    {
        var worker = new RecordingWorker("ldplayer-adb", maxRuns: 2);
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("loop", WorkflowNodeType.Loop, new
                {
                    max_iterations = 5,
                    condition = VariableCondition("keep")
                }),
                Node("body", WorkflowNodeType.AdbAction, new { id = "body" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Body, "body"),
                Edge("body", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Done, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(s => s.SetValue("keep", true)), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(2, worker.Executed.Count);
    }

    [Fact]
    public async Task Loop_AboveGlobalCeiling_IsRejected()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("loop", WorkflowNodeType.Loop, new { max_iterations = 500 }),
                Node("body", WorkflowNodeType.AdbAction, new { id = "body" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Body, "body"),
                Edge("body", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Done, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("LOOP_LIMIT_EXCEEDED", result.ErrorCode);
        Assert.Empty(worker.Executed);
    }

    [Fact]
    public async Task Wait_CompletesAndFollowsOutPort()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("wait", WorkflowNodeType.Wait, new { duration_ms = 20 }),
                Node("after", WorkflowNodeType.AdbAction, new { id = "after" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "wait"),
                Edge("wait", WorkflowPort.Out, "after"),
                Edge("after", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["after"], worker.Executed);
    }

    [Fact]
    public async Task Wait_IsCancelledByExternalToken()
    {
        var engine = new ControlFlowEngine(new StepExecutorRegistry([]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("wait", WorkflowNodeType.Wait, new { duration_ms = 5000 }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "wait"),
                Edge("wait", WorkflowPort.Out, "end")
            ]);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var context = Context(ct: cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.ExecuteAsync(graph, context, cts.Token));
    }

    [Fact]
    public async Task Wait_AboveMaxWaitDuration_IsRejected()
    {
        var limits = new ExecutionLimits(100, 10, TimeSpan.FromMinutes(1), TimeSpan.FromMilliseconds(100));
        var engine = new ControlFlowEngine(new StepExecutorRegistry([]), limits);
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("wait", WorkflowNodeType.Wait, new { duration_ms = 500 }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "wait"),
                Edge("wait", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("WAIT_TOO_LONG", result.ErrorCode);
    }

    [Fact]
    public async Task VerifyPositive_FollowsOutPort()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = VerifyGraph();

        var result = await engine.ExecuteAsync(graph, Context(s => s.SetValue("flag", true)), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["ok"], worker.Executed);
    }

    [Fact]
    public async Task VerifyNegative_FollowsErrorBranch()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = VerifyGraph();

        var result = await engine.ExecuteAsync(graph, Context(s => s.SetValue("flag", false)), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["error"], worker.Executed);
    }

    [Fact]
    public async Task Verify_ExecutionStateCondition_CanRouteToError()
    {
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("verify", WorkflowNodeType.Verify, new { evaluator_type = "execution", expected_text = "Waiting" }),
                Node("ok", WorkflowNodeType.AdbAction, new { id = "ok" }),
                Node("error", WorkflowNodeType.AdbAction, new { id = "error" }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "verify"),
                Edge("verify", WorkflowPort.Out, "ok"),
                Edge("verify", WorkflowPort.Error, "error"),
                Edge("ok", WorkflowPort.Out, "end"),
                Edge("error", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.True(result.Success, $"{result.ErrorCode}: {result.Message}");
        Assert.Equal(["error"], worker.Executed);
    }

    [Fact]
    public async Task GlobalTimeout_ReturnsExecutionTimeout()
    {
        var limits = new ExecutionLimits(100, 10, TimeSpan.FromMilliseconds(60), TimeSpan.FromMilliseconds(50));
        var engine = new ControlFlowEngine(new StepExecutorRegistry([]), limits);
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("wait1", WorkflowNodeType.Wait, new { duration_ms = 50 }),
                Node("wait2", WorkflowNodeType.Wait, new { duration_ms = 50 }),
                Node("wait3", WorkflowNodeType.Wait, new { duration_ms = 50 }),
                Node("wait4", WorkflowNodeType.Wait, new { duration_ms = 50 }),
                Node("wait5", WorkflowNodeType.Wait, new { duration_ms = 50 }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "wait1"),
                Edge("wait1", WorkflowPort.Out, "wait2"),
                Edge("wait2", WorkflowPort.Out, "wait3"),
                Edge("wait3", WorkflowPort.Out, "wait4"),
                Edge("wait4", WorkflowPort.Out, "wait5"),
                Edge("wait5", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("EXECUTION_TIMEOUT", result.ErrorCode);
    }

    [Fact]
    public async Task MaxNodeExecutions_ReturnsLimitError()
    {
        var limits = new ExecutionLimits(3, 10, TimeSpan.FromHours(1), TimeSpan.FromMinutes(1));
        var worker = new RecordingWorker("ldplayer-adb");
        var engine = new ControlFlowEngine(new StepExecutorRegistry([worker]), limits);
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("a", WorkflowNodeType.AdbAction, new { id = "a" }),
                Node("loop", WorkflowNodeType.Loop, new { max_iterations = 10 }),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "a"),
                Edge("a", WorkflowPort.Out, "loop"),
                Edge("loop", WorkflowPort.Body, "a"),
                Edge("loop", WorkflowPort.Done, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("MAX_NODE_EXECUTIONS", result.ErrorCode);
    }

    [Fact]
    public async Task UnknownNodeExecutor_ReturnsExplicitError()
    {
        var engine = new ControlFlowEngine(new StepExecutorRegistry([]));
        var graph = Graph(
            [
                Node("start", WorkflowNodeType.Start),
                Node("task", WorkflowNodeType.OkScriptTask),
                Node("end", WorkflowNodeType.End)
            ],
            [
                Edge("start", WorkflowPort.Out, "task"),
                Edge("task", WorkflowPort.Out, "end")
            ]);

        var result = await engine.ExecuteAsync(graph, Context(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("UNKNOWN_NODE_EXECUTOR", result.ErrorCode);
    }

    [Fact]
    public async Task LegacyEngine_DoesNotRetryTactileActionAfterTimeout()
    {
        var worker = new TimeoutWorker();
        var engine = new WorkflowEngine(new WorkerManager([worker]));
        var definition = new WorkflowDefinition
        {
            Name = "tactile",
            Steps = [new WorkflowStep
            {
                Id = "tap", Worker = "ldplayer-adb", DeviceSerial = "emulator-5554",
                Action = "tap", X = 10, Y = 20, TimeoutSeconds = 1, Retries = 3
            }]
        };

        var result = await engine.ExecuteAsync(definition);

        Assert.Equal("failed", result.State);
        Assert.Equal(1, result.Steps[0].Attempts);
        Assert.Equal(1, worker.Calls);
    }

    private static WorkflowGraph VerifyGraph() => Graph(
        [
            Node("start", WorkflowNodeType.Start),
            Node("verify", WorkflowNodeType.Verify, VariableCondition("flag")),
            Node("ok", WorkflowNodeType.AdbAction, new { id = "ok" }),
            Node("error", WorkflowNodeType.AdbAction, new { id = "error" }),
            Node("end", WorkflowNodeType.End)
        ],
        [
            Edge("start", WorkflowPort.Out, "verify"),
            Edge("verify", WorkflowPort.Out, "ok"),
            Edge("verify", WorkflowPort.Error, "error"),
            Edge("ok", WorkflowPort.Out, "end"),
            Edge("error", WorkflowPort.Out, "end")
        ]);

    private sealed class RecordingWorker : IWorkflowNodeExecutor
    {
        private readonly int _maxRuns;

        public RecordingWorker(string nodeType, int maxRuns = int.MaxValue)
        {
            NodeType = nodeType;
            _maxRuns = maxRuns;
        }

        public string NodeType { get; }
        public List<string> Executed { get; } = [];
        public List<string> ObservedIndexes { get; } = [];

        public Task<NodeExecutionResult> ExecuteAsync(WorkflowNode node, WorkflowExecutionContext context, CancellationToken cancellationToken)
        {
            if (Executed.Count >= _maxRuns)
            {
                context.Variables.SetValue("keep", false);
                return Task.FromResult(new NodeExecutionResult(true, WorkflowPort.Out, null, "limit"));
            }
            Executed.Add(ConditionDefinitionReader.GetString(node.Configuration, "id") ?? node.Id);
            if (context.Variables.TryGetValue("i", out var index))
                ObservedIndexes.Add(Convert.ToString(index, System.Globalization.CultureInfo.InvariantCulture) ?? "");
            if (context.Variables.TryGetValue("keep", out var keep) && keep is false)
                return Task.FromResult(new NodeExecutionResult(true, WorkflowPort.Out, null, "keep=false"));
            if (Executed.Count >= _maxRuns)
                context.Variables.SetValue("keep", false);
            return Task.FromResult(new NodeExecutionResult(true, WorkflowPort.Out, null, "ok"));
        }
    }

    private sealed class TimeoutWorker : IWorkflowWorker
    {
        public int Calls { get; private set; }
        public string Name => "ldplayer-adb";

        public async Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken)
        {
            Calls++;
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            return new WorkerExecutionResult(true, null);
        }
    }
}
