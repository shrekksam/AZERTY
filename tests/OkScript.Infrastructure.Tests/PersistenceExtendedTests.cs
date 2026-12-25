using Microsoft.Data.Sqlite;
using OkScript.Application.Persistence;
using OkScript.Application.Recovery;
using OkScript.Domain.Workflows;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Migrations;
using OkScript.Infrastructure.Persistence.Repositories;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class PersistenceExtendedTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "okscript-extended-tests", Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 11, 0, 0, TimeSpan.Zero);

    public PersistenceExtendedTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }

    private string NewDatabasePath() => Path.Combine(_directory, $"{Guid.NewGuid():N}.db");

    private static async Task<long> ExecuteNonQueryAsync(SqliteConnectionFactory factory, string sql)
    {
        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<ExecutionRecord> SaveRunningExecutionAsync(SqliteConnectionFactory factory, string executionId, string serial = "emulator-5554")
    {
        var repository = new ExecutionRepository(factory);
        var record = new ExecutionRecord
        {
            ExecutionId = executionId, WorkflowId = "wf-1", WorkflowVersion = 2, DeviceSerial = serial,
            State = "running", CurrentNodeId = "n2", StartedAt = T0, CreatedAt = T0, UpdatedAt = T0
        };
        await repository.SaveAsync(record);
        return record;
    }

    private static Task SaveCheckpointAsync(
        SqliteConnectionFactory factory, string id, string executionId, string serial = "emulator-5554",
        string? nodeId = "n2", int offsetSeconds = 0, string stateHash = "hash-1",
        string variables = "{\"count\":3}", string loopCounters = "{\"loop-main\":2}", string completedNodes = "[\"start\",\"n1\"]") =>
        new CheckpointRepository(factory).SaveAsync(new CheckpointRecord
        {
            CheckpointId = id, ExecutionId = executionId, DeviceSerial = serial, NodeId = nodeId,
            VariablesJson = variables, LoopCountersJson = loopCounters, CompletedNodesJson = completedNodes,
            ExecutionState = "running", StateHash = stateHash, CreatedAt = T0.AddSeconds(offsetSeconds)
        });

    // ---- base corrompue ---------------------------------------------------

    [Fact]
    public async Task CorruptDatabase_InitializeThrows_AndLeavesFileUntouched()
    {
        var path = NewDatabasePath();
        var garbage = "ceci n'est pas une base SQLite du tout"u8.ToArray();
        await File.WriteAllBytesAsync(path, garbage);
        var factory = new SqliteConnectionFactory(path);
        var initializer = new DatabaseInitializer(factory);

        await Assert.ThrowsAsync<SqliteException>(() => initializer.InitializeAsync());

        Assert.Equal(garbage, await File.ReadAllBytesAsync(path));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task CorruptDatabase_RepositoryThrows_AndDoesNotCreateOrTruncateData()
    {
        var path = NewDatabasePath();
        var garbage = new byte[] { 0x00, 0xFF, 0x10, 0x42, 0x99, 0x01 };
        await File.WriteAllBytesAsync(path, garbage);
        var factory = new SqliteConnectionFactory(path);
        var executions = new ExecutionRepository(factory);

        await Assert.ThrowsAsync<SqliteException>(() => executions.GetInterruptedAsync());
        await Assert.ThrowsAsync<SqliteException>(() => executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = "e1", WorkflowId = "wf", DeviceSerial = "dev", State = "running"
        }));

        Assert.Equal(garbage, await File.ReadAllBytesAsync(path));
    }

    // ---- migration incrementale ---------------------------------------------

    [Fact]
    public async Task MigrationUpgrade_FromV1ToV3_PreservesExistingExecutions()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        var v1Runner = new DatabaseMigrationRunner(factory, [new Migration_001_InitialSchema()]);
        Assert.Equal([1], await v1Runner.ApplyPendingAsync());
        await SaveRunningExecutionAsync(factory, "exec-v1");

        var runner = new DatabaseMigrationRunner(factory);
        var applied = await runner.ApplyPendingAsync();

        Assert.Equal([2, 3, 4], applied);
        Assert.Equal(4, await runner.GetCurrentVersionAsync());
        var stored = await new ExecutionRepository(factory).GetAsync("exec-v1");
        Assert.NotNull(stored);
        Assert.Equal("running", stored!.State);
        await SaveCheckpointAsync(factory, "cp-after-upgrade", "exec-v1");
        Assert.NotNull(await new CheckpointRepository(factory).GetLatestAsync("exec-v1", "emulator-5554"));
    }

    // ---- reprise apres redemarrage ------------------------------------------

    [Fact]
    public async Task Restart_InterruptedExecutionResumesFromLastCheckpoint_OnReopenedDatabase()
    {
        var path = NewDatabasePath();
        var firstFactory = new SqliteConnectionFactory(path);
        await new DatabaseInitializer(firstFactory).InitializeAsync();
        await SaveRunningExecutionAsync(firstFactory, "exec-1");
        await SaveCheckpointAsync(firstFactory, "cp-1", "exec-1", nodeId: "n2", offsetSeconds: 5, stateHash: "hash-5",
            variables: "{\"count\":3,\"name\":\"ok\"}", completedNodes: "[\"start\",\"n1\"]");
        await SaveCheckpointAsync(firstFactory, "cp-2", "exec-1", nodeId: "n4", offsetSeconds: 15, stateHash: "hash-15",
            variables: "{\"count\":7,\"name\":\"ok\"}", loopCounters: "{\"loop-main\":4}", completedNodes: "[\"start\",\"n1\",\"n2\",\"n3\"]");
        await new ActionJournalRepository(firstFactory).AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            ActionType = "tap", ActionState = ActionState.Confirmed, PreparedAt = T0, ConfirmedAt = T0.AddSeconds(2)
        });

        // Simulated process restart: new factory, initializer, repositories and engine on the same file.
        var secondFactory = new SqliteConnectionFactory(path);
        var secondInitializer = new DatabaseInitializer(secondFactory);
        var initialization = await secondInitializer.InitializeAsync();
        Assert.Equal(4, initialization.PreviousVersion);
        Assert.Equal(4, initialization.CurrentVersion);
        Assert.Empty(initialization.AppliedVersions);

        var engine = new RecoveryEngine(
            new ExecutionRepository(secondFactory),
            new CheckpointRepository(secondFactory),
            new ActionJournalRepository(secondFactory));
        var plan = Assert.Single(await engine.ScanAsync());

        Assert.Equal(RecoveryProposal.Resume, plan.Proposal);
        Assert.Equal("cp-2", plan.CheckpointId);
        Assert.Equal("n4", plan.ResumeNodeId);
        Assert.Equal(7, plan.Variables["count"]);
        Assert.Equal(4, plan.LoopCounters["loop-main"]);
        Assert.Equal(["start", "n1", "n2", "n3"], plan.CompletedNodes);

        var context = await engine.CreateResumeContextAsync("exec-1");
        Assert.Equal("n4", context.CurrentNodeId);
        Assert.True(context.Variables.TryGetValue("name", out var name));
        Assert.Equal("ok", name);
        Assert.Equal(4, context.LoopCounters["loop-main"]);
        Assert.Equal(["start", "n1", "n2", "n3"], context.CompletedNodes);
    }

    [Fact]
    public async Task Restart_UnknownActionStillBlocksResume_ThenReleasesAfterExplicitVerification()
    {
        var path = NewDatabasePath();
        var firstFactory = new SqliteConnectionFactory(path);
        await new DatabaseInitializer(firstFactory).InitializeAsync();
        await SaveRunningExecutionAsync(firstFactory, "exec-1");
        await SaveCheckpointAsync(firstFactory, "cp-1", "exec-1");
        await new ActionJournalRepository(firstFactory).AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-unknown", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            ActionType = "tap", ActionState = ActionState.Unknown, PreparedAt = T0
        });

        var secondFactory = new SqliteConnectionFactory(path);
        await new DatabaseInitializer(secondFactory).InitializeAsync();
        var secondJournal = new ActionJournalRepository(secondFactory);
        var engine = new RecoveryEngine(new ExecutionRepository(secondFactory), new CheckpointRepository(secondFactory), secondJournal);

        var blocked = Assert.Single(await engine.ScanAsync());
        Assert.Equal(RecoveryProposal.Verify, blocked.Proposal);
        Assert.Equal(["act-unknown"], blocked.ActionsToVerify);
        Assert.False(blocked.CanResume);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.CreateResumeContextAsync("exec-1"));

        await secondJournal.UpdateStateAsync("act-unknown", ActionState.Failed);

        var released = await engine.InspectAsync("exec-1");
        Assert.Equal(RecoveryProposal.Resume, released.Proposal);
        Assert.Equal("cp-1", released.CheckpointId);
        Assert.Equal("n2", released.ResumeNodeId);
    }

    // ---- coherence checkpoints / journal ------------------------------------

    [Fact]
    public async Task Checkpoints_UpsertDoesNotDuplicate_AndLatestFollowsCreatedAt()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        await SaveRunningExecutionAsync(factory, "exec-1");
        var checkpoints = new CheckpointRepository(factory);

        await checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp-a", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n2",
            VariablesJson = "{\"a\":1}", LoopCountersJson = "{}", CompletedNodesJson = "[]", ExecutionState = "running",
            StateHash = "hash-a", CreatedAt = T0.AddSeconds(10)
        });
        await checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp-b", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            VariablesJson = "{\"b\":1}", LoopCountersJson = "{}", CompletedNodesJson = "[]", ExecutionState = "running",
            StateHash = "hash-b", CreatedAt = T0.AddSeconds(5)
        });
        Assert.Equal("cp-a", (await checkpoints.GetLatestAsync("exec-1", "emulator-5554"))!.CheckpointId);
        Assert.Equal(["cp-b", "cp-a"], (await checkpoints.ListByExecutionAsync("exec-1")).Select(c => c.CheckpointId));

        // Upsert an existing checkpoint with a newer timestamp and new content: no duplicate row.
        await checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp-b", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n3",
            VariablesJson = "{\"b\":2}", LoopCountersJson = "{\"loop\":1}", CompletedNodesJson = "[\"start\"]",
            ExecutionState = "running", StateHash = "hash-b-2", CreatedAt = T0.AddSeconds(20)
        });

        var all = await checkpoints.ListByExecutionAsync("exec-1");
        Assert.Equal(["cp-a", "cp-b"], all.Select(c => c.CheckpointId));
        var latest = await checkpoints.GetLatestAsync("exec-1", "emulator-5554");
        Assert.Equal("cp-b", latest!.CheckpointId);
        Assert.Equal("hash-b-2", latest.StateHash);
        Assert.Equal("n3", latest.NodeId);
        Assert.Equal("{\"b\":2}", latest.VariablesJson);
        Assert.Equal("{\"loop\":1}", latest.LoopCountersJson);
    }

    [Fact]
    public async Task CheckpointPayload_IsStoredVerbatim_IncludingEscapesAndUnicode()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        await SaveRunningExecutionAsync(factory, "exec-1");
        const string variables = "{\"texte\":\"ligne\\nquote\\\"éàü\",\"vide\":null,\"tab\":[1,2,3]}";
        const string counters = "{\"Boucle Principale\":12}";
        const string nodes = "[\"start\",\"nœud-1\"]";

        await SaveCheckpointAsync(factory, "cp-1", "exec-1", variables: variables, loopCounters: counters, completedNodes: nodes);

        var stored = await new CheckpointRepository(factory).GetLatestAsync("exec-1", "emulator-5554");
        Assert.NotNull(stored);
        Assert.Equal(variables, stored!.VariablesJson);
        Assert.Equal(counters, stored.LoopCountersJson);
        Assert.Equal(nodes, stored.CompletedNodesJson);

        var engine = new RecoveryEngine(new ExecutionRepository(factory), new CheckpointRepository(factory), new ActionJournalRepository(factory));
        var plan = await engine.InspectAsync("exec-1");
        Assert.Equal(RecoveryProposal.Resume, plan.Proposal);
        Assert.Equal("ligne\nquote\"éàü", plan.Variables["texte"]);
        Assert.Equal(12, plan.LoopCounters["boucle principale"]);
    }

    [Fact]
    public async Task Journal_ConfirmedTimestampIsConsistentAcrossStateTransitions()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        await SaveRunningExecutionAsync(factory, "exec-1");
        var journal = new ActionJournalRepository(factory);
        await journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            ActionType = "tap", ActionState = ActionState.Prepared, PreparedAt = T0, SubmittedAt = T0.AddSeconds(1)
        });

        await journal.UpdateStateAsync("act-1", ActionState.Unknown);
        var unknown = await journal.GetAsync("act-1");
        Assert.Equal(ActionState.Unknown, unknown!.ActionState);
        Assert.Null(unknown.ConfirmedAt);
        Assert.Equal(T0.AddSeconds(1), unknown.SubmittedAt);
        Assert.Single(await journal.GetUnresolvedAsync("exec-1"));

        await journal.UpdateStateAsync("act-1", ActionState.Confirmed);
        var confirmed = await journal.GetAsync("act-1");
        Assert.NotNull(confirmed!.ConfirmedAt);
        Assert.Empty(await journal.GetUnresolvedAsync("exec-1"));

        // Leaving Confirmed clears the timestamp, so the row never claims a confirmation for another state.
        await journal.UpdateStateAsync("act-1", ActionState.Failed);
        var failed = await journal.GetAsync("act-1");
        Assert.Equal(ActionState.Failed, failed!.ActionState);
        Assert.Null(failed.ConfirmedAt);
        Assert.Empty(await journal.GetUnresolvedAsync("exec-1"));

        await journal.UpdateStateAsync("act-1", ActionState.Confirmed);
        var reconfirmed = await journal.GetAsync("act-1");
        Assert.NotNull(reconfirmed!.ConfirmedAt);
    }

    [Fact]
    public async Task Journal_UnresolvedActionsAreScopedByExecution_AndConsistentWithEvents()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        await SaveRunningExecutionAsync(factory, "exec-1");
        await SaveRunningExecutionAsync(factory, "exec-2", serial: "dev-B");
        var journal = new ActionJournalRepository(factory);
        var events = new ExecutionEventRepository(factory);
        await journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-1-unknown", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            ActionType = "tap", ActionState = ActionState.Unknown, PreparedAt = T0
        });
        await journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-2-prepared", ExecutionId = "exec-2", DeviceSerial = "dev-B", NodeId = "n2",
            ActionType = "swipe", ActionState = ActionState.Prepared, PreparedAt = T0
        });
        await events.AppendAsync(new ExecutionEventRecord
        {
            EventId = "ev-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            EventType = "ActionUnknown", PayloadJson = "{\"actionId\":\"act-1-unknown\"}", CreatedAt = T0.AddSeconds(5)
        });

        Assert.Equal(["act-1-unknown"], (await journal.GetUnresolvedAsync("exec-1")).Select(a => a.ActionId));
        Assert.Equal(["act-2-prepared"], (await journal.GetUnresolvedAsync("exec-2")).Select(a => a.ActionId));
        Assert.Empty(await journal.GetUnresolvedAsync("exec-3"));

        var timeline = await events.GetByExecutionAsync("exec-1");
        Assert.Single(timeline);
        Assert.Contains("act-1-unknown", timeline[0].PayloadJson);
        Assert.Empty(await events.GetByExecutionAsync("exec-2"));
    }

    [Fact]
    public async Task ForeignKeys_PreventDeletingExecutionWithCheckpointsJournalOrEvents()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        await SaveRunningExecutionAsync(factory, "exec-1");
        await SaveCheckpointAsync(factory, "cp-1", "exec-1");
        await new ActionJournalRepository(factory).AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "n1",
            ActionType = "tap", ActionState = ActionState.Prepared, PreparedAt = T0
        });
        await new ExecutionEventRepository(factory).AppendAsync(new ExecutionEventRecord
        {
            EventId = "ev-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", EventType = "started", CreatedAt = T0
        });

        await Assert.ThrowsAsync<SqliteException>(() =>
            ExecuteNonQueryAsync(factory, "DELETE FROM Executions WHERE ExecutionId = 'exec-1';"));

        Assert.NotNull(await new ExecutionRepository(factory).GetAsync("exec-1"));
        Assert.NotNull(await new CheckpointRepository(factory).GetLatestAsync("exec-1", "emulator-5554"));
        Assert.Single(await new ActionJournalRepository(factory).GetByExecutionAsync("exec-1"));
        Assert.Single(await new ExecutionEventRepository(factory).GetByExecutionAsync("exec-1"));
    }
}
