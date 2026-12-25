using Microsoft.Data.Sqlite;
using OkScript.Application.Persistence;
using OkScript.Application.Scheduling;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Migrations;
using OkScript.Infrastructure.Persistence.Repositories;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class SchedulingPersistenceTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 14, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "okscript-scheduling-tests", Guid.NewGuid().ToString("N"));

    public SchedulingPersistenceTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }

    private string NewDatabasePath() => Path.Combine(_directory, $"{Guid.NewGuid():N}.db");

    private static async Task<bool> TableExistsAsync(SqliteConnectionFactory factory, string table)
    {
        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
    }

    private static ScheduleDefinition Schedule(
        string id = "sched-1",
        string name = "Horaire principal",
        string workflow = "workflows/daily.json",
        string triggerType = ScheduleTriggerType.Daily,
        string config = "{\"time\":\"08:30\"}",
        int priority = JobPriority.High,
        string[]? dependsOn = null,
        string? device = null,
        bool enabled = true,
        DateTimeOffset? nextRunAt = null,
        DateTimeOffset? lastRunAt = null,
        string? lastStatus = null) => new()
    {
        ScheduleId = id,
        Name = name,
        WorkflowPath = workflow,
        TriggerType = triggerType,
        TriggerConfigJson = config,
        Priority = priority,
        DependsOn = dependsOn ?? [],
        DeviceSerial = device,
        Enabled = enabled,
        NextRunAt = nextRunAt,
        LastRunAt = lastRunAt,
        LastStatus = lastStatus,
        CreatedAt = T0,
        UpdatedAt = T0.AddMinutes(1)
    };

    private static ScheduledJob Job(
        string id,
        string workflow = "workflows/daily.json",
        string? scheduleId = "sched-1",
        string status = JobStatus.Pending,
        int priority = JobPriority.Normal,
        DateTimeOffset? scheduledFor = null,
        DateTimeOffset? createdAt = null,
        string? device = null,
        string? workflowName = null,
        DateTimeOffset? startedAt = null,
        DateTimeOffset? finishedAt = null,
        string? error = null,
        string? executionId = null) => new()
    {
        JobId = id,
        ScheduleId = scheduleId,
        WorkflowPath = workflow,
        WorkflowName = workflowName,
        DeviceSerial = device,
        Priority = priority,
        Status = status,
        ScheduledFor = scheduledFor ?? T0,
        CreatedAt = createdAt ?? T0,
        StartedAt = startedAt,
        FinishedAt = finishedAt,
        Error = error,
        ExecutionId = executionId
    };

    // ---- migration 004 -----------------------------------------------------

    [Fact]
    public async Task Migration004_IsAppliedOnFreshDatabase_WithSchedulesAndJobsTables()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());

        var result = await new DatabaseInitializer(factory).InitializeAsync();

        Assert.Equal(4, result.CurrentVersion);
        Assert.Equal([1, 2, 3, 4], result.AppliedVersions);
        Assert.Equal(4, result.LatestSupportedVersion);
        Assert.True(await TableExistsAsync(factory, "Schedules"));
        Assert.True(await TableExistsAsync(factory, "Jobs"));
        Assert.True(await TableExistsAsync(factory, "Executions"));
    }

    [Fact]
    public async Task Migration004_UpgradesVersion3Database_AndPreservesExistingData()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        var v3Runner = new DatabaseMigrationRunner(factory,
            [new Migration_001_InitialSchema(), new Migration_002_ActionJournal(), new Migration_003_Checkpoints()]);
        Assert.Equal([1, 2, 3], await v3Runner.ApplyPendingAsync());
        await new ExecutionRepository(factory).SaveAsync(new ExecutionRecord
        {
            ExecutionId = "exec-v3", WorkflowId = "wf", DeviceSerial = "emulator-5554", State = "running"
        });

        var runner = new DatabaseMigrationRunner(factory);

        Assert.Equal([4], await runner.ApplyPendingAsync());
        Assert.Equal(4, await runner.GetCurrentVersionAsync());
        Assert.NotNull(await new ExecutionRepository(factory).GetAsync("exec-v3"));
        await new ScheduleRepository(factory).InsertAsync(Schedule());
        Assert.NotNull(await new ScheduleRepository(factory).GetByIdAsync("sched-1"));
    }

    // ---- schedules ---------------------------------------------------------

    [Fact]
    public async Task ScheduleRepository_RoundTripsAllFields_AndSupportsUpdateDelete()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        IScheduleRepository repository = new ScheduleRepository(factory);
        var next = new DateTimeOffset(2026, 12, 26, 8, 30, 0, TimeSpan.FromHours(2));
        var last = new DateTimeOffset(2026, 12, 25, 8, 30, 0, TimeSpan.FromHours(1));
        var schedule = Schedule(
            id: "sched-1", name: "Horaire principal", workflow: "workflows/daily.json",
            triggerType: ScheduleTriggerType.Interval, config: "{\"interval_minutes\":30}",
            priority: JobPriority.High, dependsOn: ["dep-a", "dep-b"], device: "emulator-5554",
            enabled: true, nextRunAt: next, lastRunAt: last, lastStatus: "succeeded");

        await repository.InsertAsync(schedule);

        var stored = await repository.GetByIdAsync("sched-1");
        Assert.NotNull(stored);
        Assert.Equal("sched-1", stored!.ScheduleId);
        Assert.Equal("Horaire principal", stored.Name);
        Assert.Equal("workflows/daily.json", stored.WorkflowPath);
        Assert.Equal(ScheduleTriggerType.Interval, stored.TriggerType);
        Assert.Equal("{\"interval_minutes\":30}", stored.TriggerConfigJson);
        Assert.Equal(JobPriority.High, stored.Priority);
        Assert.Equal(["dep-a", "dep-b"], stored.DependsOn);
        Assert.Equal("emulator-5554", stored.DeviceSerial);
        Assert.True(stored.Enabled);
        Assert.Equal(next, stored.NextRunAt);
        Assert.Equal(last, stored.LastRunAt);
        Assert.Equal("succeeded", stored.LastStatus);
        Assert.Equal(T0, stored.CreatedAt);
        Assert.Equal(T0.AddMinutes(1), stored.UpdatedAt);

        var byName = await repository.GetByNameAsync("HORAIRE PRINCIPAL");
        Assert.Equal("sched-1", byName!.ScheduleId);

        await repository.InsertAsync(Schedule(id: "sched-0", name: "Alpha"));
        Assert.Equal(["sched-0", "sched-1"], (await repository.GetAllAsync()).Select(s => s.ScheduleId));

        var updated = schedule with
        {
            Name = "Horaire renomme", Enabled = false, NextRunAt = null, LastStatus = "failed",
            DependsOn = [], DeviceSerial = null, Priority = JobPriority.Low, UpdatedAt = T0.AddHours(1)
        };
        await repository.UpdateAsync(updated);
        var reloaded = await repository.GetByIdAsync("sched-1");
        Assert.Equal("Horaire renomme", reloaded!.Name);
        Assert.False(reloaded.Enabled);
        Assert.Null(reloaded.NextRunAt);
        Assert.Equal("failed", reloaded.LastStatus);
        Assert.Empty(reloaded.DependsOn);
        Assert.Null(reloaded.DeviceSerial);
        Assert.Equal(JobPriority.Low, reloaded.Priority);
        Assert.Equal(T0.AddHours(1), reloaded.UpdatedAt);

        Assert.True(await repository.DeleteAsync("sched-1"));
        Assert.Null(await repository.GetByIdAsync("sched-1"));
        Assert.False(await repository.DeleteAsync("sched-1"));
        Assert.Null(await repository.GetByNameAsync("absent"));
    }

    [Fact]
    public async Task ScheduleRepository_RejectsDuplicateIdOrName_AndMissingUpdate()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        IScheduleRepository repository = new ScheduleRepository(factory);
        await repository.InsertAsync(Schedule(id: "sched-1", name: "Horaire principal"));

        await Assert.ThrowsAsync<SqliteException>(() => repository.InsertAsync(Schedule(id: "sched-1", name: "Autre nom")));
        await Assert.ThrowsAsync<SqliteException>(() => repository.InsertAsync(Schedule(id: "sched-2", name: "HORAIRE PRINCIPAL")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            repository.UpdateAsync(Schedule(id: "missing", name: "Absent")));

        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.InsertAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.InsertAsync(Schedule(id: " ")));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.InsertAsync(Schedule(id: "s2", name: " ")));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByIdAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByNameAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.DeleteAsync(" "));
    }

    // ---- jobs --------------------------------------------------------------

    [Fact]
    public async Task JobRepository_RoundTripsAllFields_AndUpdatesExistingJob()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        IJobRepository repository = new JobRepository(factory);
        var scheduled = new DateTimeOffset(2026, 12, 25, 15, 0, 0, TimeSpan.FromHours(1));
        var started = scheduled.AddSeconds(5);
        var finished = scheduled.AddSeconds(30);

        await repository.InsertAsync(Job(
            "job-1", workflow: "workflows/a.json", scheduleId: "sched-1", status: JobStatus.Running,
            priority: JobPriority.High, scheduledFor: scheduled, createdAt: T0, device: "dev-1",
            workflowName: "Mon workflow", startedAt: started, error: "en cours", executionId: "exec-1"));

        var stored = await repository.GetByIdAsync("job-1");
        Assert.NotNull(stored);
        Assert.Equal("job-1", stored!.JobId);
        Assert.Equal("sched-1", stored.ScheduleId);
        Assert.Equal("workflows/a.json", stored.WorkflowPath);
        Assert.Equal("Mon workflow", stored.WorkflowName);
        Assert.Equal("dev-1", stored.DeviceSerial);
        Assert.Equal(JobPriority.High, stored.Priority);
        Assert.Equal(JobStatus.Running, stored.Status);
        Assert.Equal(scheduled, stored.ScheduledFor);
        Assert.Equal(T0, stored.CreatedAt);
        Assert.Equal(started, stored.StartedAt);
        Assert.Null(stored.FinishedAt);
        Assert.Equal("en cours", stored.Error);
        Assert.Equal("exec-1", stored.ExecutionId);

        await repository.UpdateAsync(stored with
        {
            Status = JobStatus.Succeeded, FinishedAt = finished, Error = null, ScheduleId = null, DeviceSerial = null
        });

        var updated = await repository.GetByIdAsync("job-1");
        Assert.Equal(JobStatus.Succeeded, updated!.Status);
        Assert.Equal(finished, updated.FinishedAt);
        Assert.Null(updated.Error);
        Assert.Null(updated.ScheduleId);
        Assert.Null(updated.DeviceSerial);
        Assert.Equal("Mon workflow", updated.WorkflowName);
        Assert.Equal("exec-1", updated.ExecutionId);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => repository.UpdateAsync(Job("missing")));
        Assert.Null(await repository.GetByIdAsync("missing"));
    }

    [Fact]
    public async Task JobRepository_QueriesByStatusAndActiveSchedule_WithPriorityOrdering()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        IJobRepository repository = new JobRepository(factory);
        await repository.InsertAsync(Job("j-pending-low", status: JobStatus.Pending, priority: JobPriority.Low, scheduleId: "sched-1"));
        await repository.InsertAsync(Job("j-pending-high", status: JobStatus.Pending, priority: JobPriority.High, scheduleId: "sched-2"));
        await repository.InsertAsync(Job("j-pending-normal", status: JobStatus.Pending, priority: JobPriority.Normal, scheduleId: "sched-1"));
        await repository.InsertAsync(Job("j-running", status: JobStatus.Running, priority: JobPriority.High, scheduleId: "sched-1"));
        await repository.InsertAsync(Job("j-blocked", status: JobStatus.Blocked, priority: JobPriority.Low, scheduleId: "sched-1"));
        await repository.InsertAsync(Job("j-succeeded", status: JobStatus.Succeeded, priority: JobPriority.High, scheduleId: "sched-1"));
        await repository.InsertAsync(Job("j-failed", status: JobStatus.Failed, priority: JobPriority.Normal, scheduleId: "sched-1"));

        Assert.Equal(["j-pending-high", "j-pending-normal", "j-pending-low"],
            (await repository.GetByStatusAsync(JobStatus.Pending)).Select(j => j.JobId));
        Assert.Equal(["j-running"], (await repository.GetByStatusAsync("RUNNING")).Select(j => j.JobId));
        Assert.Equal(["j-failed"], (await repository.GetByStatusAsync(JobStatus.Failed)).Select(j => j.JobId));
        Assert.Empty(await repository.GetByStatusAsync(JobStatus.Cancelled));

        // Active = pending, blocked and running for the schedule only; terminal rows are excluded.
        Assert.Equal(["j-running", "j-pending-normal", "j-blocked", "j-pending-low"],
            (await repository.GetActiveForScheduleAsync("sched-1")).Select(j => j.JobId));
        Assert.Equal(["j-pending-high"], (await repository.GetActiveForScheduleAsync("sched-2")).Select(j => j.JobId));
        Assert.Empty(await repository.GetActiveForScheduleAsync("sched-missing"));
        Assert.Equal(7, (await repository.GetAllAsync()).Count);
    }

    [Fact]
    public async Task JobRepository_ValidatesInput()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        IJobRepository repository = new JobRepository(factory);

        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.InsertAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.InsertAsync(Job(" ")));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.InsertAsync(Job("j1", workflow: " ")));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.InsertAsync(Job("j1", status: " ")));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByIdAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetByStatusAsync(" "));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GetActiveForScheduleAsync(" "));
    }

    // ---- engine over SQLite repositories -------------------------------------

    [Fact]
    public async Task SchedulerEngine_OnSqliteRepositories_RunsDueSchedule_AndPersistsState()
    {
        var path = NewDatabasePath();
        var factory = new SqliteConnectionFactory(path);
        await new DatabaseInitializer(factory).InitializeAsync();
        var schedules = new ScheduleRepository(factory);
        var jobs = new JobRepository(factory);
        await schedules.InsertAsync(Schedule(
            id: "sched-1", name: "Toutes les 15 min", triggerType: ScheduleTriggerType.Interval,
            config: "{\"interval_minutes\":15}", nextRunAt: T0));
        var executor = new SqliteTestExecutor();
        var engine = new TaskSchedulerEngine(schedules, jobs, new SqliteTestInventory(["dev-1"]), executor, new ResourceLimits(2, 1));

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        var job = Assert.Single(await jobs.GetAllAsync());
        Assert.Equal(JobStatus.Succeeded, job.Status);
        Assert.Equal("sched-1", job.ScheduleId);
        Assert.Equal("dev-1", job.DeviceSerial);
        Assert.Equal("exec-" + job.JobId, job.ExecutionId);
        Assert.Equal(T0, job.ScheduledFor);
        Assert.NotNull(job.StartedAt);
        Assert.NotNull(job.FinishedAt);
        var schedule = await schedules.GetByIdAsync("sched-1");
        Assert.Equal(T0.AddMinutes(15), schedule!.NextRunAt);
        Assert.Equal(JobStatus.Succeeded, schedule.LastStatus);
        Assert.True(schedule.LastRunAt is not null);

        // Simulated restart: a new initializer/repositories/engine sees the persisted state.
        var reopenedFactory = new SqliteConnectionFactory(path);
        var initialization = await new DatabaseInitializer(reopenedFactory).InitializeAsync();
        Assert.Equal(4, initialization.CurrentVersion);
        Assert.Empty(initialization.AppliedVersions);
        var reopenedJobs = new JobRepository(reopenedFactory);
        var reopenedSchedules = new ScheduleRepository(reopenedFactory);
        Assert.Equal(JobStatus.Succeeded, (await reopenedJobs.GetByIdAsync(job.JobId))!.Status);
        Assert.Equal("Toutes les 15 min", (await reopenedSchedules.GetByNameAsync("toutes les 15 min"))!.Name);
        var reopenedEngine = new TaskSchedulerEngine(reopenedSchedules, reopenedJobs, new SqliteTestInventory(["dev-1"]), executor, new ResourceLimits(2, 1));
        await reopenedEngine.TickAsync(T0.AddMinutes(1));
        await reopenedEngine.WhenIdleAsync();
        Assert.Single(await reopenedJobs.GetAllAsync()); // NextRunAt is still in the future
    }

    private sealed class SqliteTestInventory(IEnumerable<string> serials) : ISchedulerDeviceInventory
    {
        private readonly IReadOnlyList<string> _serials = serials.ToArray();
        public Task<IReadOnlyList<string>> GetAvailableSerialsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_serials);
    }

    private sealed class SqliteTestExecutor : IJobExecutor
    {
        public Task<JobExecutionResult> ExecuteAsync(ScheduledJob job, CancellationToken cancellationToken) =>
            Task.FromResult(new JobExecutionResult(true, "exec-" + job.JobId));
    }
}
