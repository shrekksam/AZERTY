using OkScript.Application.Persistence;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Repositories;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class PersistenceContractTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "okscript-contract-tests", Guid.NewGuid().ToString("N"));
    private readonly SqliteConnectionFactory _factory;
    private readonly IPersistenceInitializer _initializer;
    private readonly IExecutionRepository _executions;
    private readonly ICheckpointRepository _checkpoints;
    private readonly IActionJournalRepository _journal;
    private readonly IExecutionEventRepository _events;

    public PersistenceContractTests()
    {
        Directory.CreateDirectory(_directory);
        _factory = new SqliteConnectionFactory(Path.Combine(_directory, "contract.db"));
        _initializer = new DatabaseInitializer(_factory);
        _executions = new ExecutionRepository(_factory);
        _checkpoints = new CheckpointRepository(_factory);
        _journal = new ActionJournalRepository(_factory);
        _events = new ExecutionEventRepository(_factory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }

    private async Task<ExecutionRecord> SaveExecutionAsync(string id, string serial = "emulator-5554", string state = "running")
    {
        var execution = new ExecutionRecord
        {
            ExecutionId = id, WorkflowId = "wf-1", DeviceSerial = serial, State = state
        };
        await _executions.SaveAsync(execution);
        return execution;
    }

    [Fact]
    public async Task Initializer_ThroughContract_ReportsVersionAndIsIdempotent()
    {
        var first = await _initializer.InitializeAsync();
        var second = await _initializer.InitializeAsync();

        Assert.Equal(4, first.CurrentVersion);
        Assert.Equal([1, 2, 3, 4], first.AppliedVersions);
        Assert.Equal(4, second.PreviousVersion);
        Assert.Equal(4, second.CurrentVersion);
        Assert.Empty(second.AppliedVersions);
        Assert.Equal(_factory.DatabasePath, first.DatabasePath);
    }

    [Fact]
    public async Task Repositories_ThroughContracts_RoundTripAllModels()
    {
        await _initializer.InitializeAsync();
        var created = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        await _executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-1", WorkflowId = "wf-1", WorkflowVersion = 2, DeviceSerial = "emulator-5554",
            State = "running", CurrentNodeId = "n1", StartedAt = created, CreatedAt = created, UpdatedAt = created
        });
        await _checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            VariablesJson = "{\"a\":1}", LoopCountersJson = "{}", CompletedNodesJson = "[\"n1\"]",
            ExecutionState = "running", StateHash = "h1", CreatedAt = created
        });
        await _journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            ActionType = "tap", ActionState = ActionState.Prepared, PreparedAt = created, RequestJson = "{\"x\":5}"
        });
        await _events.AppendAsync(new ExecutionEventRecord
        {
            EventId = "ev-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            EventType = "started", PayloadJson = "{}", CreatedAt = created
        });

        var execution = await _executions.GetAsync("exec-1");
        Assert.NotNull(execution);
        Assert.Equal(2, execution!.WorkflowVersion);
        Assert.Equal(created, execution.StartedAt);
        Assert.Equal("h1", (await _checkpoints.GetLatestAsync("exec-1", "emulator-5554"))!.StateHash);
        Assert.Equal("{\"x\":5}", (await _journal.GetAsync("act-1"))!.RequestJson);
        Assert.Equal("started", (await _events.GetByExecutionAsync("exec-1"))[0].EventType);
    }

    [Fact]
    public async Task SaveExecution_IsUpsert_AndPreservesCreationTimestamp()
    {
        await _initializer.InitializeAsync();
        var created = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        await _executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-1", WorkflowId = "wf-1", DeviceSerial = "emulator-5554", State = "running",
            CreatedAt = created, UpdatedAt = created
        });

        await _executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-1", WorkflowId = "wf-1", DeviceSerial = "emulator-5554", State = "succeeded",
            CreatedAt = created.AddHours(1), UpdatedAt = created.AddHours(1), FinishedAt = created.AddHours(1)
        });

        var stored = await _executions.GetAsync("exec-1");
        Assert.NotNull(stored);
        Assert.Equal("succeeded", stored!.State);
        Assert.Equal(created, stored.CreatedAt);
        Assert.Equal(created.AddHours(1), stored.UpdatedAt);
        Assert.Equal(created.AddHours(1), stored.FinishedAt);
    }

    [Fact]
    public async Task GetInterruptedAndByDevice_FollowContract()
    {
        await _initializer.InitializeAsync();
        var t0 = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        await _executions.SaveAsync(new ExecutionRecord { ExecutionId = "e-running", WorkflowId = "w", DeviceSerial = "dev-A", State = "running", CreatedAt = t0 });
        await _executions.SaveAsync(new ExecutionRecord { ExecutionId = "e-waiting", WorkflowId = "w", DeviceSerial = "dev-B", State = "Waiting", CreatedAt = t0.AddMinutes(1) });
        await _executions.SaveAsync(new ExecutionRecord { ExecutionId = "e-interrupted", WorkflowId = "w", DeviceSerial = "dev-A", State = "interrupted", CreatedAt = t0.AddMinutes(2) });
        await _executions.SaveAsync(new ExecutionRecord { ExecutionId = "e-done", WorkflowId = "w", DeviceSerial = "dev-A", State = "succeeded", CreatedAt = t0 });
        await _executions.SaveAsync(new ExecutionRecord { ExecutionId = "e-failed", WorkflowId = "w", DeviceSerial = "dev-A", State = "failed", CreatedAt = t0 });

        var interrupted = await _executions.GetInterruptedAsync();
        Assert.Equal(["e-running", "e-waiting", "e-interrupted"], interrupted.Select(e => e.ExecutionId));

        var byDevice = await _executions.GetByDeviceAsync("dev-A");
        Assert.Equal(["e-interrupted", "e-done", "e-failed", "e-running"], byDevice.Select(e => e.ExecutionId));
        Assert.Empty(await _executions.GetByDeviceAsync("dev-unknown"));
    }

    [Fact]
    public async Task Checkpoints_LatestIsIsolatedByDeviceAndExecution_AndListIsOrdered()
    {
        await _initializer.InitializeAsync();
        await SaveExecutionAsync("exec-1", "dev-A");
        await SaveExecutionAsync("exec-2", "dev-A");
        var t0 = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        CheckpointRecord Checkpoint(string id, string exec, string serial, int seconds, string hash) => new()
        {
            CheckpointId = id, ExecutionId = exec, DeviceSerial = serial, VariablesJson = "{}",
            LoopCountersJson = "{}", CompletedNodesJson = "[]", ExecutionState = "running",
            StateHash = hash, CreatedAt = t0.AddSeconds(seconds)
        };

        await _checkpoints.SaveAsync(Checkpoint("cp-1", "exec-1", "dev-A", 10, "h10"));
        await _checkpoints.SaveAsync(Checkpoint("cp-2", "exec-1", "dev-A", 20, "h20"));
        await _checkpoints.SaveAsync(Checkpoint("cp-3", "exec-1", "dev-B", 15, "h-b"));
        await _checkpoints.SaveAsync(Checkpoint("cp-4", "exec-2", "dev-A", 30, "h-exec2"));

        Assert.Equal("h20", (await _checkpoints.GetLatestAsync("exec-1", "dev-A"))!.StateHash);
        Assert.Equal("h-b", (await _checkpoints.GetLatestAsync("exec-1", "dev-B"))!.StateHash);
        Assert.Equal("h-exec2", (await _checkpoints.GetLatestAsync("exec-2", "dev-A"))!.StateHash);
        Assert.Null(await _checkpoints.GetLatestAsync("exec-2", "dev-B"));
        Assert.Equal(["cp-1", "cp-3", "cp-2"], (await _checkpoints.ListByExecutionAsync("exec-1")).Select(c => c.CheckpointId));
    }

    [Fact]
    public async Task ActionJournal_UnresolvedIncludesPreparedSubmittedUnknown_AndExcludesResolved()
    {
        await _initializer.InitializeAsync();
        await SaveExecutionAsync("exec-1");
        var t0 = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        ActionJournalEntry Entry(string id, ActionState state, int seconds) => new()
        {
            ActionId = id, ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            ActionType = "tap", ActionState = state, PreparedAt = t0.AddSeconds(seconds)
        };

        await _journal.AppendAsync(Entry("act-prepared", ActionState.Prepared, 1));
        await _journal.AppendAsync(Entry("act-submitted", ActionState.Submitted, 2));
        await _journal.AppendAsync(Entry("act-unknown", ActionState.Unknown, 3));
        await _journal.AppendAsync(Entry("act-confirmed", ActionState.Confirmed, 4));
        await _journal.AppendAsync(Entry("act-failed", ActionState.Failed, 5));

        Assert.Equal(["act-prepared", "act-submitted", "act-unknown"],
            (await _journal.GetUnresolvedAsync("exec-1")).Select(a => a.ActionId));

        await _journal.UpdateStateAsync("act-prepared", ActionState.Confirmed);
        var confirmed = await _journal.GetAsync("act-prepared");
        Assert.Equal(ActionState.Confirmed, confirmed!.ActionState);
        Assert.NotNull(confirmed.ConfirmedAt);
        Assert.Equal(["act-submitted", "act-unknown"],
            (await _journal.GetUnresolvedAsync("exec-1")).Select(a => a.ActionId));

        await _journal.UpdateStateAsync("act-unknown", ActionState.Failed);
        Assert.Equal(["act-submitted"],
            (await _journal.GetUnresolvedAsync("exec-1")).Select(a => a.ActionId));
        Assert.Equal(5, (await _journal.GetByExecutionAsync("exec-1")).Count);
    }

    [Fact]
    public async Task ActionJournal_UpdateMissingAction_ThrowsKeyNotFound()
    {
        await _initializer.InitializeAsync();

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _journal.UpdateStateAsync("missing", ActionState.Confirmed));
        Assert.Null(await _journal.GetAsync("missing"));
    }

    [Fact]
    public async Task Events_AreOrderedByTimestampThenInsertion()
    {
        await _initializer.InitializeAsync();
        await SaveExecutionAsync("exec-1");
        var t0 = new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);
        ExecutionEventRecord Event(string id, int seconds) => new()
        {
            EventId = id, ExecutionId = "exec-1", DeviceSerial = "emulator-5554", EventType = "progress",
            CreatedAt = t0.AddSeconds(seconds)
        };

        await _events.AppendAsync(Event("ev-late", 5));
        await _events.AppendAsync(Event("ev-first", 0));
        await _events.AppendAsync(Event("ev-tie-1", 0));
        await _events.AppendAsync(Event("ev-tie-2", 0));

        Assert.Equal(["ev-first", "ev-tie-1", "ev-tie-2", "ev-late"],
            (await _events.GetByExecutionAsync("exec-1")).Select(e => e.EventId));
        Assert.Empty(await _events.GetByExecutionAsync("exec-other"));
    }

    [Fact]
    public async Task Contracts_RejectNullAndMissingRequiredValues()
    {
        await _initializer.InitializeAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(() => _executions.SaveAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => _executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = " ", WorkflowId = "wf", DeviceSerial = "dev", State = "running"
        }));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _checkpoints.SaveAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => _checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp", ExecutionId = "exec", DeviceSerial = " ", VariablesJson = "{}",
            LoopCountersJson = "{}", CompletedNodesJson = "[]", ExecutionState = "running", StateHash = "h"
        }));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _journal.AppendAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => _journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "a", ExecutionId = "exec", DeviceSerial = "dev", NodeId = "", ActionType = "tap"
        }));
        await Assert.ThrowsAsync<ArgumentNullException>(() => _events.AppendAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => _events.AppendAsync(new ExecutionEventRecord
        {
            EventId = "ev", ExecutionId = "exec", DeviceSerial = "dev", EventType = " "
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => _executions.GetAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => _checkpoints.GetLatestAsync("exec", " "));
        await Assert.ThrowsAsync<ArgumentException>(() => _journal.GetUnresolvedAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => _events.GetByExecutionAsync(" "));
    }

    [Fact]
    public async Task OrphanRows_AreRejectedThroughContracts_ByForeignKeys()
    {
        await _initializer.InitializeAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => _checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp", ExecutionId = "missing", DeviceSerial = "dev", VariablesJson = "{}",
            LoopCountersJson = "{}", CompletedNodesJson = "[]", ExecutionState = "running", StateHash = "h"
        }));
        await Assert.ThrowsAnyAsync<Exception>(() => _events.AppendAsync(new ExecutionEventRecord
        {
            EventId = "ev", ExecutionId = "missing", DeviceSerial = "dev", EventType = "started"
        }));
        Assert.Empty(await _journal.GetByExecutionAsync("missing"));
    }
}
