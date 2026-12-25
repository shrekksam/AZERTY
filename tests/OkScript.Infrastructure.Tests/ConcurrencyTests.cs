using OkScript.Application.Scheduling;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Repositories;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class ConcurrencyTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 16, 0, 0, TimeSpan.Zero);
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "okscript-concurrency-tests", Guid.NewGuid().ToString("N"));

    public ConcurrencyTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }

    private string NewDatabasePath() => Path.Combine(_directory, $"{Guid.NewGuid():N}.db");

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition non atteinte dans le delai.");
            await Task.Delay(10);
        }
    }

    private static ScheduleDefinition Schedule(string id, string workflow, DateTimeOffset nextRunAt) => new()
    {
        ScheduleId = id,
        Name = "Nom " + id,
        WorkflowPath = workflow,
        TriggerType = ScheduleTriggerType.Interval,
        TriggerConfigJson = "{\"interval_minutes\":15}",
        Priority = JobPriority.Normal,
        Enabled = true,
        NextRunAt = nextRunAt,
        CreatedAt = T0,
        UpdatedAt = T0
    };

    // ---- database concurrency ----------------------------------------------

    [Fact]
    public async Task ConcurrentInitializers_ApplyEachMigrationExactlyOnce()
    {
        var path = NewDatabasePath();
        var initializers = Enumerable.Range(0, 4)
            .Select(_ => new DatabaseInitializer(new SqliteConnectionFactory(path)))
            .ToArray();

        var results = await Task.WhenAll(initializers.Select(initializer => initializer.InitializeAsync()));

        Assert.All(results, result =>
        {
            Assert.Equal(4, result.CurrentVersion);
            Assert.Equal(4, result.LatestSupportedVersion);
        });
        var applied = results.SelectMany(result => result.AppliedVersions).OrderBy(version => version).ToArray();
        Assert.Equal([1, 2, 3, 4], applied);

        var factory = new SqliteConnectionFactory(path);
        var runner = new DatabaseMigrationRunner(factory);
        Assert.Equal(4, await runner.GetCurrentVersionAsync());
        Assert.Empty(await runner.ApplyPendingAsync());

        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM SchemaMigrations;";
        Assert.Equal(4, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task ConcurrentRepositoryWritesAndReads_DoNotFailOrLoseRows()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        var schedules = new ScheduleRepository(factory);
        var jobs = new JobRepository(factory);
        await schedules.InsertAsync(Schedule("sched-1", "base.json", T0));

        var writers = Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            for (var i = 0; i < 10; i++)
            {
                await jobs.InsertAsync(new ScheduledJob
                {
                    JobId = $"job-{worker}-{i}",
                    ScheduleId = "sched-1",
                    WorkflowPath = $"wf-{worker}.json",
                    Status = JobStatus.Pending,
                    ScheduledFor = T0,
                    CreatedAt = T0.AddSeconds(worker * 10 + i)
                });
            }
        })).ToArray();
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 20; i++)
            {
                await jobs.GetAllAsync();
                await jobs.GetByStatusAsync(JobStatus.Pending);
                await schedules.GetAllAsync();
            }
        })).ToArray();

        await Task.WhenAll(writers.Concat(readers));

        var all = await jobs.GetAllAsync();
        Assert.Equal(80, all.Count);
        Assert.Equal(80, all.Select(job => job.JobId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(80, (await jobs.GetByStatusAsync(JobStatus.Pending)).Count);
    }

    // ---- engine concurrency --------------------------------------------------

    [Fact]
    public async Task ConcurrentCancel_OnQueuedJob_OnlyOneSucceeds()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        var schedules = new ScheduleRepository(factory);
        var jobs = new JobRepository(factory);
        await jobs.InsertAsync(new ScheduledJob
        {
            JobId = "job-1", WorkflowPath = "queued.json", Status = JobStatus.Pending,
            ScheduledFor = T0.AddHours(1), CreatedAt = T0
        });
        var engine = new TaskSchedulerEngine(schedules, jobs, new FakeInventory(["dev-1"]), new GateExecutor(), new ResourceLimits(2, 1));

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => engine.CancelAsync("job-1")));

        Assert.Equal(1, results.Count(result => result));
        var job = await jobs.GetByIdAsync("job-1");
        Assert.Equal(JobStatus.Cancelled, job!.Status);
        Assert.NotNull(job.FinishedAt);
        Assert.Empty(await jobs.GetByStatusAsync(JobStatus.Running));
    }

    [Fact]
    public async Task OverlappingTicks_OnSqliteRepositories_StartJobOnlyOnce_AndPersistSuccess()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        var schedules = new ScheduleRepository(factory);
        var jobs = new JobRepository(factory);
        await schedules.InsertAsync(Schedule("sched-1", "overlap.json", T0));
        var executor = new GateExecutor();
        var engine = new TaskSchedulerEngine(schedules, jobs, new FakeInventory(["dev-1"]), executor, new ResourceLimits(2, 1));

        var ticks = Enumerable.Range(0, 5).Select(_ => engine.TickAsync(T0)).ToArray();
        await Task.WhenAll(ticks);
        await WaitUntilAsync(() => executor.StartedCount == 1);
        await Task.Delay(50);

        Assert.Equal(1, executor.StartedCount);
        Assert.Single(await jobs.GetAllAsync());

        executor.Release();
        await engine.WhenIdleAsync();

        var job = Assert.Single(await jobs.GetAllAsync());
        Assert.Equal(JobStatus.Succeeded, job.Status);
        Assert.Equal("dev-1", job.DeviceSerial);
        var schedule = await schedules.GetByIdAsync("sched-1");
        Assert.Equal(T0.AddMinutes(15), schedule!.NextRunAt);
        Assert.Equal(JobStatus.Succeeded, schedule.LastStatus);
        Assert.Equal(0, engine.RunningCount);
    }

    [Fact]
    public async Task ReadersDuringTickAndJobCompletion_DoNotThrowOrBlock()
    {
        var factory = new SqliteConnectionFactory(NewDatabasePath());
        await new DatabaseInitializer(factory).InitializeAsync();
        var schedules = new ScheduleRepository(factory);
        var jobs = new JobRepository(factory);
        await schedules.InsertAsync(Schedule("sched-1", "slow.json", T0));
        var executor = new GateExecutor(delayMs: 40);
        var engine = new TaskSchedulerEngine(schedules, jobs, new FakeInventory(["dev-1"]), executor, new ResourceLimits(2, 1));

        var tick = engine.TickAsync(T0);
        var readers = Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 25; i++)
            {
                await jobs.GetAllAsync();
                await jobs.GetByStatusAsync(JobStatus.Running);
                await schedules.GetAllAsync();
            }
        })).ToArray();

        await Task.WhenAll(readers.Append(tick));
        executor.Release();
        await engine.WhenIdleAsync();

        var job = Assert.Single(await jobs.GetAllAsync());
        Assert.Equal(JobStatus.Succeeded, job.Status);
    }

    private sealed class FakeInventory(IEnumerable<string> serials) : ISchedulerDeviceInventory
    {
        private readonly IReadOnlyList<string> _serials = serials.ToArray();
        public Task<IReadOnlyList<string>> GetAvailableSerialsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_serials);
    }

    private sealed class GateExecutor(int delayMs = 0) : IJobExecutor
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _sync = new();
        private int _started;

        public int StartedCount { get { lock (_sync) return _started; } }

        public void Release() => _gate.TrySetResult();

        public async Task<JobExecutionResult> ExecuteAsync(ScheduledJob job, CancellationToken cancellationToken)
        {
            lock (_sync) _started++;
            if (delayMs > 0) await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new JobExecutionResult(true, "exec-" + job.JobId);
        }
    }
}
