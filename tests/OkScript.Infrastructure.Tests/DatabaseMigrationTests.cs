using Microsoft.Data.Sqlite;
using OkScript.Application.Persistence;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Migrations;
using OkScript.Infrastructure.Persistence.Repositories;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class DatabaseMigrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "okscript-db-tests", Guid.NewGuid().ToString("N"));

    private string NewDatabasePath()
    {
        Directory.CreateDirectory(_directory);
        return Path.Combine(_directory, $"{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }

    private static async Task<bool> TableExistsAsync(SqliteConnectionFactory factory, string table)
    {
        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
    }

    private static async Task<int> CountAsync(SqliteConnectionFactory factory, string table)
    {
        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Initialize_EmptyDatabase_AppliesMigrations001To003()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        var initializer = new DatabaseInitializer(factory);

        var result = await initializer.InitializeAsync();

        Assert.Equal(0, result.PreviousVersion);
        Assert.Equal(4, result.CurrentVersion);
        Assert.Equal([1, 2, 3, 4], result.AppliedVersions);
        Assert.Equal(4, result.LatestSupportedVersion);
        Assert.True(File.Exists(factory.DatabasePath));
        Assert.True(await TableExistsAsync(factory, "SchemaMigrations"));
        Assert.True(await TableExistsAsync(factory, "Executions"));
        Assert.True(await TableExistsAsync(factory, "ActionJournal"));
        Assert.True(await TableExistsAsync(factory, "Checkpoints"));
        Assert.True(await TableExistsAsync(factory, "ExecutionEvents"));
        Assert.True(await TableExistsAsync(factory, "Schedules"));
        Assert.True(await TableExistsAsync(factory, "Jobs"));
        Assert.Equal(4, await CountAsync(factory, "SchemaMigrations"));
    }

    [Fact]
    public async Task Initialize_Twice_IsIdempotentAndPreservesExistingData()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        var initializer = new DatabaseInitializer(factory);
        await initializer.InitializeAsync();
        var repository = new ExecutionRepository(factory);
        await repository.SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-1", WorkflowId = "wf-1", DeviceSerial = "emulator-5554", State = "running"
        });

        var second = await initializer.InitializeAsync();

        Assert.Equal(4, second.PreviousVersion);
        Assert.Equal(4, second.CurrentVersion);
        Assert.Empty(second.AppliedVersions);
        Assert.NotNull(await repository.GetAsync("exec-1"));
        Assert.Equal(4, await CountAsync(factory, "SchemaMigrations"));
    }

    [Fact]
    public async Task FailedMigration_RollsBackCompletely_AndKeepsPreviousVersion()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        var runner = new DatabaseMigrationRunner(factory,
        [
            new Migration_001_InitialSchema(),
            new FailingMigration(2, """
                CREATE TABLE PartialTable (Id TEXT PRIMARY KEY);
                INSERT INTO MissingTable (Id) VALUES ('x');
                """)
        ]);

        await Assert.ThrowsAsync<SqliteException>(() => runner.ApplyPendingAsync());

        Assert.Equal(1, await runner.GetCurrentVersionAsync());
        Assert.False(await TableExistsAsync(factory, "PartialTable"));
        Assert.Equal(1, await CountAsync(factory, "SchemaMigrations"));
        Assert.True(await TableExistsAsync(factory, "Executions"));
    }

    [Fact]
    public async Task NewerDatabaseVersion_IsRejectedWithoutTouchingData()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        await using (var connection = await factory.OpenAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO SchemaMigrations (Version, AppliedAt) VALUES (99, '2099-01-01T00:00:00.0000000+00:00');";
            await command.ExecuteNonQueryAsync();
        }

        var initializer = new DatabaseInitializer(factory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => initializer.InitializeAsync());
        Assert.Equal(99, await new DatabaseMigrationRunner(factory).GetCurrentVersionAsync());
        Assert.True(await TableExistsAsync(factory, "Checkpoints"));
    }

    [Fact]
    public async Task ForeignKeys_AreEnabled_AndRejectOrphanActionJournalRows()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        var journal = new ActionJournalRepository(factory);

        await Assert.ThrowsAsync<SqliteException>(() => journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-orphan", ExecutionId = "missing-exec", DeviceSerial = "emulator-5554",
            NodeId = "tap", ActionType = "tap"
        }));

        await new ExecutionRepository(factory).SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-1", WorkflowId = "wf-1", DeviceSerial = "emulator-5554", State = "running"
        });
        await journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "tap", ActionType = "tap"
        });
        var unresolved = await journal.GetUnresolvedAsync("exec-1");
        Assert.Single(unresolved);
    }

    [Fact]
    public void DefaultDatabasePath_IsInUserDataDirectory()
    {
        var path = SqliteConnectionFactory.GetDefaultDatabasePath();
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.StartsWith(Path.GetFullPath(localData), path, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OkScriptHybrid", path, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.GetFullPath(AppContext.BaseDirectory), path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConnectionFactory_RejectsEmptyPath_AndCreatesMissingDirectoryOnOpen()
    {
        Assert.Throws<ArgumentException>(() => new SqliteConnectionFactory(" "));
        var nested = Path.Combine(_directory, "nested", "deep", "db.sqlite");
        var factory = new SqliteConnectionFactory(nested);

        using var connection = factory.CreateConnection();
        connection.Open();

        Assert.True(Directory.Exists(Path.GetDirectoryName(nested)));
        Assert.True(File.Exists(nested));
    }

    [Fact]
    public async Task Repositories_RoundTripExecutionCheckpointJournalAndEvents()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        var executions = new ExecutionRepository(factory);
        var checkpoints = new CheckpointRepository(factory);
        var journal = new ActionJournalRepository(factory);
        var events = new ExecutionEventRepository(factory);
        var created = new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

        await executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-1", WorkflowId = "wf-1", WorkflowVersion = 2, DeviceSerial = "emulator-5554",
            State = "running", CurrentNodeId = "tap", StartedAt = created, CreatedAt = created, UpdatedAt = created
        });
        await executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-2", WorkflowId = "wf-1", DeviceSerial = "emulator-5556",
            State = "succeeded", CreatedAt = created, UpdatedAt = created
        });
        var interrupted = await executions.GetInterruptedAsync();
        Assert.Single(interrupted);
        Assert.Equal("tap", interrupted[0].CurrentNodeId);

        await checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "tap",
            VariablesJson = "{}", LoopCountersJson = "{}", CompletedNodesJson = "[]", ExecutionState = "running",
            StateHash = "hash-1", CreatedAt = created
        });
        await checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp-2", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "wait",
            VariablesJson = "{\"count\":2}", LoopCountersJson = "{\"loop\":1}", CompletedNodesJson = "[\"tap\"]",
            ExecutionState = "running", StateHash = "hash-2", CreatedAt = created.AddSeconds(5)
        });
        var latest = await checkpoints.GetLatestAsync("exec-1", "emulator-5554");
        Assert.NotNull(latest);
        Assert.Equal("cp-2", latest!.CheckpointId);
        Assert.Equal("hash-2", latest.StateHash);

        await journal.AppendAsync(new ActionJournalEntry
        {
            ActionId = "act-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "tap",
            ActionType = "tap", ActionState = ActionState.Submitted, PreparedAt = created, RequestJson = "{\"x\":1}"
        });
        await journal.UpdateStateAsync("act-1", ActionState.Unknown);
        var unresolved = await journal.GetUnresolvedAsync("exec-1");
        Assert.Single(unresolved);
        Assert.Equal(ActionState.Unknown, unresolved[0].ActionState);
        await journal.UpdateStateAsync("act-1", ActionState.Confirmed);
        Assert.Empty(await journal.GetUnresolvedAsync("exec-1"));

        await events.AppendAsync(new ExecutionEventRecord
        {
            EventId = "ev-1", ExecutionId = "exec-1", DeviceSerial = "emulator-5554", NodeId = "tap",
            EventType = "ExecutionProgressed", PayloadJson = "{\"state\":\"running\"}", CreatedAt = created
        });
        var storedEvents = await events.GetByExecutionAsync("exec-1");
        Assert.Single(storedEvents);
        Assert.Equal("ExecutionProgressed", storedEvents[0].EventType);
    }

    private sealed class FailingMigration(int version, string sql) : IDatabaseMigration
    {
        public int Version { get; } = version;
        public string Name => "Failing";
        public string Sql { get; } = sql;
    }
}
