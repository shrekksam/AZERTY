using OkScript.Application.Persistence;
using OkScript.Application.Recovery;
using OkScript.Domain.Workflows;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Repositories;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class RecoveryEngineTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "okscript-recovery-tests", Guid.NewGuid().ToString("N"));
    private readonly IPersistenceInitializer _initializer;
    private readonly IExecutionRepository _executions;
    private readonly ICheckpointRepository _checkpoints;
    private readonly IActionJournalRepository _journal;
    private readonly RecoveryEngine _engine;

    public RecoveryEngineTests()
    {
        Directory.CreateDirectory(_directory);
        var factory = new SqliteConnectionFactory(Path.Combine(_directory, "recovery.db"));
        _initializer = new DatabaseInitializer(factory);
        _executions = new ExecutionRepository(factory);
        _checkpoints = new CheckpointRepository(factory);
        _journal = new ActionJournalRepository(factory);
        _engine = new RecoveryEngine(_executions, _checkpoints, _journal);
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero);

    private async Task SaveExecutionAsync(string id, string serial = "emulator-5554", string state = "running", string? currentNodeId = "n2")
    {
        await _initializer.InitializeAsync();
        await _executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = id, WorkflowId = "wf-1", WorkflowVersion = 2, DeviceSerial = serial,
            State = state, CurrentNodeId = currentNodeId, StartedAt = T0, CreatedAt = T0, UpdatedAt = T0
        });
    }

    private Task SaveCheckpointAsync(
        string id, string executionId, string serial = "emulator-5554", string? nodeId = "n2",
        int offsetSeconds = 0, string stateHash = "hash-1",
        string variables = "{\"count\":3,\"name\":\"ok\",\"flag\":true}",
        string loopCounters = "{\"loop-main\":2}",
        string completedNodes = "[\"start\",\"n1\"]") =>
        _checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = id, ExecutionId = executionId, DeviceSerial = serial, NodeId = nodeId,
            VariablesJson = variables, LoopCountersJson = loopCounters, CompletedNodesJson = completedNodes,
            ExecutionState = "running", StateHash = stateHash, CreatedAt = T0.AddSeconds(offsetSeconds)
        });

    private Task AppendActionAsync(string id, string executionId, ActionState state, string serial = "emulator-5554", int offsetSeconds = 0) =>
        _journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = id, ExecutionId = executionId, DeviceSerial = serial, NodeId = "n1",
            ActionType = "tap", ActionState = state, PreparedAt = T0.AddSeconds(offsetSeconds)
        });

    [Fact]
    public async Task Scan_WithoutInterruptedExecutions_ReturnsEmpty()
    {
        await _initializer.InitializeAsync();
        await _executions.SaveAsync(new ExecutionRecord { ExecutionId = "e-ok", WorkflowId = "wf-1", DeviceSerial = "dev-A", State = "succeeded" });
        await _executions.SaveAsync(new ExecutionRecord { ExecutionId = "e-fail", WorkflowId = "wf-1", DeviceSerial = "dev-A", State = "failed" });

        Assert.Empty(await _engine.ScanAsync());
    }

    [Fact]
    public async Task Scan_InterruptedWithValidCheckpoint_ProposesResumeAndRestoresState()
    {
        await SaveExecutionAsync("exec-1");
        await SaveCheckpointAsync("cp-1", "exec-1", offsetSeconds: 10, stateHash: "hash-10");

        var plan = Assert.Single(await _engine.ScanAsync());

        Assert.Equal(RecoveryProposal.Resume, plan.Proposal);
        Assert.True(plan.CanResume);
        Assert.False(plan.RequiresActionVerification);
        Assert.Equal("exec-1", plan.ExecutionId);
        Assert.Equal("emulator-5554", plan.DeviceSerial);
        Assert.Equal("cp-1", plan.CheckpointId);
        Assert.Equal("hash-10", plan.CheckpointStateHash);
        Assert.Equal("n2", plan.ResumeNodeId);
        Assert.Equal(["start", "n1"], plan.CompletedNodes);
        Assert.Equal(3, plan.Variables["count"]);
        Assert.Equal("ok", plan.Variables["name"]);
        Assert.Equal(true, plan.Variables["flag"]);
        Assert.Equal(2, plan.LoopCounters["loop-main"]);
        Assert.Empty(plan.ActionsToVerify);

        var context = await _engine.CreateResumeContextAsync("exec-1");
        Assert.Equal("exec-1", context.ExecutionId);
        Assert.Equal("emulator-5554", context.DeviceSerial);
        Assert.Equal("n2", context.CurrentNodeId);
        Assert.Equal(WorkflowExecutionState.Interrupted, context.State);
        Assert.True(context.Variables.TryGetValue("count", out var count));
        Assert.Equal(3, count);
        Assert.Equal("ok", context.Variables.Snapshot()["name"]);
        Assert.Equal(2, context.LoopCounters["LOOP-MAIN"]);
        Assert.Equal(["start", "n1"], context.CompletedNodes);

        // The restored context has its own variable store.
        context.Variables.SetValue("count", 99);
        Assert.Equal(3, plan.Variables["count"]);
    }

    [Fact]
    public async Task Scan_MultipleCheckpoints_ResumesFromLatest()
    {
        await SaveExecutionAsync("exec-1");
        await SaveCheckpointAsync("cp-old", "exec-1", nodeId: "n2", offsetSeconds: 5, stateHash: "old",
            variables: "{\"step\":\"old\"}", completedNodes: "[\"start\"]");
        await SaveCheckpointAsync("cp-new", "exec-1", nodeId: "n5", offsetSeconds: 20, stateHash: "new",
            variables: "{\"step\":\"new\"}", completedNodes: "[\"start\",\"n2\"]");

        var plan = await _engine.InspectAsync("exec-1");

        Assert.Equal(RecoveryProposal.Resume, plan.Proposal);
        Assert.Equal("cp-new", plan.CheckpointId);
        Assert.Equal("n5", plan.ResumeNodeId);
        Assert.Equal("new", plan.Variables["step"]);
        Assert.Equal(["start", "n2"], plan.CompletedNodes);
    }

    [Fact]
    public async Task UnresolvedActions_BlockResume_AreNeverReplayed_AndReleaseAfterVerification()
    {
        await SaveExecutionAsync("exec-1");
        await SaveCheckpointAsync("cp-1", "exec-1");
        await AppendActionAsync("act-prepared", "exec-1", ActionState.Prepared, offsetSeconds: 1);
        await AppendActionAsync("act-submitted", "exec-1", ActionState.Submitted, offsetSeconds: 2);
        await AppendActionAsync("act-unknown", "exec-1", ActionState.Unknown, offsetSeconds: 3);
        await AppendActionAsync("act-confirmed", "exec-1", ActionState.Confirmed, offsetSeconds: 4);
        await AppendActionAsync("act-failed", "exec-1", ActionState.Failed, offsetSeconds: 5);

        var plan = await _engine.InspectAsync("exec-1");

        Assert.Equal(RecoveryProposal.Verify, plan.Proposal);
        Assert.False(plan.CanResume);
        Assert.True(plan.RequiresActionVerification);
        Assert.Equal(["act-prepared", "act-submitted", "act-unknown"], plan.ActionsToVerify);
        Assert.Null(plan.CheckpointId);
        Assert.Null(plan.ResumeNodeId);
        Assert.Empty(plan.Variables);
        Assert.Contains("rejouee", plan.Reason, StringComparison.OrdinalIgnoreCase);
        var ex = Assert.Throws<InvalidOperationException>(() => _engine.CreateResumeContext(plan));
        Assert.Contains("Verify", ex.Message);

        // After explicit verification of every unresolved action, the checkpoint becomes usable again.
        await _journal.UpdateStateAsync("act-prepared", ActionState.Failed);
        await _journal.UpdateStateAsync("act-submitted", ActionState.Confirmed);
        await _journal.UpdateStateAsync("act-unknown", ActionState.Confirmed);

        var released = await _engine.InspectAsync("exec-1");
        Assert.Equal(RecoveryProposal.Resume, released.Proposal);
        Assert.Equal("cp-1", released.CheckpointId);
        Assert.Equal("n2", released.ResumeNodeId);
        Assert.Empty(released.ActionsToVerify);
        var context = _engine.CreateResumeContext(released);
        Assert.Equal("n2", context.CurrentNodeId);
    }

    [Fact]
    public async Task UnresolvedActions_OfAnotherExecution_DoNotBlockResume()
    {
        await SaveExecutionAsync("exec-clean");
        await SaveExecutionAsync("exec-blocked", serial: "dev-B");
        await SaveCheckpointAsync("cp-clean", "exec-clean");
        await SaveCheckpointAsync("cp-blocked", "exec-blocked", serial: "dev-B");
        await AppendActionAsync("act-other", "exec-blocked", ActionState.Unknown, serial: "dev-B");

        var plan = await _engine.InspectAsync("exec-clean");

        Assert.Equal(RecoveryProposal.Resume, plan.Proposal);
        Assert.Equal("cp-clean", plan.CheckpointId);
    }

    [Fact]
    public async Task InterruptedWithoutCheckpoint_ProposesRestart_AndCannotResume()
    {
        await SaveExecutionAsync("exec-1", state: "interrupted", currentNodeId: null);

        var plan = await _engine.InspectAsync("exec-1");

        Assert.Equal(RecoveryProposal.Restart, plan.Proposal);
        Assert.False(plan.CanResume);
        Assert.Null(plan.CheckpointId);
        Assert.Empty(plan.Variables);
        Assert.Throws<InvalidOperationException>(() => _engine.CreateResumeContext(plan));
    }

    [Fact]
    public async Task CheckpointOfAnotherDeviceSerial_IsIgnored_ForResume()
    {
        await SaveExecutionAsync("exec-1", serial: "dev-A");
        await SaveCheckpointAsync("cp-dev-b", "exec-1", serial: "dev-B", offsetSeconds: 5);

        var plan = await _engine.InspectAsync("exec-1");

        Assert.Equal(RecoveryProposal.Restart, plan.Proposal);
        Assert.Null(plan.CheckpointId);
    }

    [Fact]
    public async Task Scan_TwoDevices_ResumesEachWithItsOwnCheckpoint()
    {
        await SaveExecutionAsync("exec-A", serial: "dev-A");
        await SaveExecutionAsync("exec-B", serial: "dev-B");
        await SaveCheckpointAsync("cp-A", "exec-A", serial: "dev-A", nodeId: "node-A", stateHash: "hash-A",
            variables: "{\"device\":\"A\"}", completedNodes: "[\"start\",\"node-A-prev\"]");
        await SaveCheckpointAsync("cp-B", "exec-B", serial: "dev-B", nodeId: "node-B", stateHash: "hash-B",
            variables: "{\"device\":\"B\"}", completedNodes: "[\"start\",\"node-B-prev\"]");

        var plans = await _engine.ScanAsync();

        Assert.Equal(2, plans.Count);
        var planA = Assert.Single(plans, p => p.ExecutionId == "exec-A");
        var planB = Assert.Single(plans, p => p.ExecutionId == "exec-B");
        Assert.Equal("cp-A", planA.CheckpointId);
        Assert.Equal("node-A", planA.ResumeNodeId);
        Assert.Equal("A", planA.Variables["device"]);
        Assert.Equal(["start", "node-A-prev"], planA.CompletedNodes);
        Assert.Equal("cp-B", planB.CheckpointId);
        Assert.Equal("node-B", planB.ResumeNodeId);
        Assert.Equal("B", planB.Variables["device"]);
        Assert.Equal(["start", "node-B-prev"], planB.CompletedNodes);
    }

    [Theory]
    [InlineData("succeeded")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    public async Task TerminalExecution_IsExamined_AndNeverResumed(string state)
    {
        await SaveExecutionAsync("exec-done", state: state);
        await SaveCheckpointAsync("cp-1", "exec-done");

        var plan = await _engine.InspectAsync("exec-done");

        Assert.Equal(RecoveryProposal.Examine, plan.Proposal);
        Assert.False(plan.CanResume);
        Assert.Contains("terminee", plan.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<InvalidOperationException>(() => _engine.CreateResumeContext(plan));
    }

    [Theory]
    [InlineData("{not json", "{}", "[]")]
    [InlineData("[1,2]", "{}", "[]")]
    [InlineData("{}", "{\"loop\":\"two\"}", "[]")]
    [InlineData("{}", "{\"loop\":-1}", "[]")]
    [InlineData("{}", "{}", "[1]")]
    [InlineData("{}", "{}", "not-an-array")]
    public async Task CorruptCheckpoint_IsExamined_AndNeverResumed(string variables, string loopCounters, string completedNodes)
    {
        await SaveExecutionAsync("exec-1");
        await SaveCheckpointAsync("cp-bad", "exec-1", variables: variables, loopCounters: loopCounters, completedNodes: completedNodes);

        var plan = await _engine.InspectAsync("exec-1");

        Assert.Equal(RecoveryProposal.Examine, plan.Proposal);
        Assert.False(plan.CanResume);
        Assert.Contains("invalide", plan.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<InvalidOperationException>(() => _engine.CreateResumeContext(plan));
    }

    [Fact]
    public async Task Inspect_UnknownExecution_ThrowsKeyNotFound()
    {
        await _initializer.InitializeAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => _engine.InspectAsync("missing"));
    }

    [Fact]
    public async Task Scan_WaitingExecutionWithValidCheckpoint_IsResumed()
    {
        await SaveExecutionAsync("exec-wait", state: "Waiting");
        await SaveCheckpointAsync("cp-wait", "exec-wait", nodeId: "n3", stateHash: "hash-wait");

        var plan = Assert.Single(await _engine.ScanAsync());

        Assert.Equal(RecoveryProposal.Resume, plan.Proposal);
        Assert.Equal("n3", plan.ResumeNodeId);
        Assert.Equal("Waiting", plan.ExecutionState);
    }
}
