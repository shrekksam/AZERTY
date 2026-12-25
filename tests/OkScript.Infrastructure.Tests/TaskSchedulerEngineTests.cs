using OkScript.Application.Scheduling;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class TaskSchedulerEngineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryScheduleStore _scheduleStore = new();
    private readonly InMemoryJobStore _jobStore = new();
    private readonly FakeInventory _devices = new(["dev-1"]);
    private readonly TestJobExecutor _executor = new();

    private TaskSchedulerEngine CreateEngine(ResourceLimits? limits = null) =>
        new(_scheduleStore, _jobStore, _devices, _executor, limits ?? new ResourceLimits(2, 1));

    private Task AddScheduleAsync(ScheduleDefinition schedule) => _scheduleStore.InsertAsync(schedule);

    private static ScheduleDefinition Schedule(
        string id,
        string workflow,
        DateTimeOffset? nextRunAt,
        string triggerType = ScheduleTriggerType.Interval,
        string config = "{\"interval_minutes\":15}",
        int priority = JobPriority.Normal,
        string[]? dependsOn = null,
        string? device = null,
        bool enabled = true) => new()
    {
        ScheduleId = id,
        Name = "Nom " + id,
        WorkflowPath = workflow,
        TriggerType = triggerType,
        TriggerConfigJson = config,
        Priority = priority,
        DependsOn = dependsOn ?? [],
        DeviceSerial = device,
        Enabled = enabled,
        NextRunAt = nextRunAt,
        CreatedAt = T0,
        UpdatedAt = T0
    };

    private static ScheduledJob Job(
        string id,
        string workflow,
        string status = JobStatus.Pending,
        DateTimeOffset? scheduledFor = null,
        int priority = JobPriority.Normal,
        string? scheduleId = null,
        string? device = null) => new()
    {
        JobId = id,
        ScheduleId = scheduleId,
        WorkflowPath = workflow,
        DeviceSerial = device,
        Priority = priority,
        Status = status,
        ScheduledFor = scheduledFor ?? T0,
        CreatedAt = T0
    };

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition non atteinte dans le delai.");
            await Task.Delay(10);
        }
    }

    // ---- firing ------------------------------------------------------------

    [Fact]
    public async Task Once_FiresOnce_ThenDisablesSchedule()
    {
        await AddScheduleAsync(Schedule("s1", "once.json", nextRunAt: T0,
            triggerType: ScheduleTriggerType.Once, config: "{\"at\":\"2026-12-25T12:00:00+00:00\"}"));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        var job = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Succeeded, job.Status);
        Assert.Equal("once.json", job.WorkflowPath);
        Assert.Equal("dev-1", job.DeviceSerial);
        var schedule = await _scheduleStore.GetByIdAsync("s1");
        Assert.False(schedule!.Enabled);
        Assert.Null(schedule.NextRunAt);
        Assert.Equal(JobStatus.Succeeded, schedule.LastStatus);

        await engine.TickAsync(T0.AddHours(1));
        await engine.WhenIdleAsync();
        Assert.Single(await _jobStore.GetAllAsync());
    }

    [Fact]
    public async Task Interval_SkipsMissedOccurrences_WithoutPileUp()
    {
        await AddScheduleAsync(Schedule("s1", "periodic.json", nextRunAt: T0));
        var engine = CreateEngine();

        await engine.TickAsync(T0.AddHours(2));
        await engine.WhenIdleAsync();

        var job = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(T0, job.ScheduledFor);
        var schedule = await _scheduleStore.GetByIdAsync("s1");
        Assert.Equal(T0.AddMinutes(135), schedule!.NextRunAt);

        await engine.TickAsync(T0.AddMinutes(121));
        await engine.WhenIdleAsync();
        Assert.Single(await _jobStore.GetAllAsync());
    }

    [Fact]
    public async Task DisabledSchedule_NeverFires()
    {
        await AddScheduleAsync(Schedule("s1", "disabled.json", nextRunAt: T0, enabled: false));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        Assert.Empty(await _jobStore.GetAllAsync());
        Assert.Empty(_executor.Started);
    }

    [Fact]
    public async Task SingleActiveJobPerSchedule_EvenWhenScheduleBecomesDueAgain()
    {
        var block = new TaskCompletionSource<JobExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (_, ct) => await block.Task.WaitAsync(ct);
        await AddScheduleAsync(Schedule("s1", "slow.json", nextRunAt: T0, config: "{\"interval_minutes\":1}"));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Count == 1);
        await engine.TickAsync(T0.AddMinutes(30));

        Assert.Single(await _jobStore.GetAllAsync());
        Assert.Single(_executor.Started);

        block.SetResult(new JobExecutionResult(true));
        await engine.WhenIdleAsync();
        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobStore.GetAllAsync()).Status);
    }

    [Fact]
    public async Task FutureSchedule_DoesNotFireBeforeNextRun()
    {
        await AddScheduleAsync(Schedule("s1", "future.json", nextRunAt: T0.AddHours(1)));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();
        Assert.Empty(await _jobStore.GetAllAsync());

        await engine.TickAsync(T0.AddHours(1));
        await engine.WhenIdleAsync();
        Assert.Single(await _jobStore.GetAllAsync());
    }

    // ---- limits, priority, assignment -------------------------------------

    [Fact]
    public async Task Queue_RespectsGlobalConcurrencyLimit()
    {
        _devices.Serials = ["dev-1", "dev-2"];
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (job, ct) =>
        {
            await gate.Task.WaitAsync(ct);
            return new JobExecutionResult(true, "exec-" + job.JobId);
        };
        for (var i = 1; i <= 3; i++)
            await AddScheduleAsync(Schedule($"s{i}", $"w{i}.json", nextRunAt: T0));
        var engine = CreateEngine(new ResourceLimits(2, 1));

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Count == 2);

        var running = await _jobStore.GetByStatusAsync(JobStatus.Running);
        Assert.Equal(2, running.Count);
        Assert.Equal(2, running.Select(j => j.DeviceSerial).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Single(await _jobStore.GetByStatusAsync(JobStatus.Pending));
        Assert.Equal(2, engine.RunningCount);

        gate.SetResult();
        await engine.WhenIdleAsync();
        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        Assert.All(await _jobStore.GetAllAsync(), job => Assert.Equal(JobStatus.Succeeded, job.Status));
        Assert.Equal(0, engine.RunningCount);
    }

    [Fact]
    public async Task AutoAssignment_PicksFreeDevice_AndReportsWhenNoneAvailable()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (_, ct) => { await gate.Task.WaitAsync(ct); return new JobExecutionResult(true); };
        await AddScheduleAsync(Schedule("s1", "w1.json", nextRunAt: T0));
        await AddScheduleAsync(Schedule("s2", "w2.json", nextRunAt: T0));
        var engine = CreateEngine(new ResourceLimits(2, 1));

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Count == 1);

        var pending = Assert.Single(await _jobStore.GetByStatusAsync(JobStatus.Pending));
        Assert.Contains("Aucun emulateur disponible", pending.Error);
        var running = Assert.Single(await _jobStore.GetByStatusAsync(JobStatus.Running));
        Assert.Equal("dev-1", running.DeviceSerial);

        gate.SetResult();
        await engine.WhenIdleAsync();
        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();
        Assert.All(await _jobStore.GetAllAsync(), job => Assert.Equal(JobStatus.Succeeded, job.Status));
    }

    [Fact]
    public async Task ExplicitDevice_UnavailableStaysPending_ThenStartsWhenAvailable()
    {
        await AddScheduleAsync(Schedule("s1", "explicit.json", nextRunAt: T0, device: "dev-x"));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        var pending = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Pending, pending.Status);
        Assert.Contains("indisponible", pending.Error);
        Assert.Empty(_executor.Started);

        _devices.Serials = ["dev-1", "dev-x"];
        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();
        var done = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Succeeded, done.Status);
        Assert.Equal("dev-x", done.DeviceSerial);
    }

    [Fact]
    public async Task ExplicitDevice_BusyAtPerDeviceLimit_ReportsOccupied()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (_, ct) => { await gate.Task.WaitAsync(ct); return new JobExecutionResult(true); };
        await AddScheduleAsync(Schedule("s1", "w1.json", nextRunAt: T0, device: "dev-1"));
        await AddScheduleAsync(Schedule("s2", "w2.json", nextRunAt: T0, device: "dev-1"));
        var engine = CreateEngine(new ResourceLimits(2, 1));

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Count == 1);

        var pending = Assert.Single(await _jobStore.GetByStatusAsync(JobStatus.Pending));
        Assert.Contains("occupe", pending.Error);
        Assert.Single(_executor.Started);

        gate.SetResult();
        await engine.WhenIdleAsync();
    }

    [Fact]
    public async Task Priority_DecidesWhichJobStartsWhenSlotIsScarce()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (_, ct) => { await gate.Task.WaitAsync(ct); return new JobExecutionResult(true); };
        await _jobStore.InsertAsync(Job("j-low", "low.json", priority: JobPriority.Low));
        await _jobStore.InsertAsync(Job("j-normal", "normal.json", priority: JobPriority.Normal));
        await _jobStore.InsertAsync(Job("j-high", "high.json", priority: JobPriority.High));
        var engine = CreateEngine(new ResourceLimits(1, 1));

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Count == 1);

        Assert.Equal("high.json", _executor.Started[0]);
        Assert.Equal(2, (await _jobStore.GetByStatusAsync(JobStatus.Pending)).Count);

        gate.SetResult();
        await engine.WhenIdleAsync();
    }

    [Fact]
    public async Task InventoryFailure_StartsNothing_AndKeepsJobPending()
    {
        _devices.Failure = new InvalidOperationException("inventaire indisponible");
        await AddScheduleAsync(Schedule("s1", "w1.json", nextRunAt: T0));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        var pending = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Pending, pending.Status);
        Assert.Contains("Aucun emulateur disponible", pending.Error);
    }

    // ---- dependencies ------------------------------------------------------

    [Fact]
    public async Task Dependency_JobRunsOnlyAfterDependencySucceeds()
    {
        var blockA = new TaskCompletionSource<JobExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (job, ct) =>
        {
            if (job.WorkflowPath == "a.json") return await blockA.Task.WaitAsync(ct);
            return new JobExecutionResult(true);
        };
        await AddScheduleAsync(Schedule("A", "a.json", nextRunAt: T0));
        await AddScheduleAsync(Schedule("B", "b.json", nextRunAt: T0, dependsOn: ["A"]));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Contains("a.json"));

        var blockedJob = Assert.Single(await _jobStore.GetByStatusAsync(JobStatus.Blocked));
        Assert.Contains("En attente de : Nom A", blockedJob.Error);
        Assert.DoesNotContain("b.json", _executor.Started);

        blockA.SetResult(new JobExecutionResult(true));
        await engine.WhenIdleAsync();
        Assert.Equal(JobStatus.Succeeded, (await _scheduleStore.GetByIdAsync("A"))!.LastStatus);

        await engine.TickAsync(T0.AddMinutes(1));
        await engine.WhenIdleAsync();

        Assert.Equal(["a.json", "b.json"], _executor.Started);
        Assert.All(await _jobStore.GetAllAsync(), job => Assert.Equal(JobStatus.Succeeded, job.Status));
        Assert.Equal(JobStatus.Succeeded, (await _scheduleStore.GetByIdAsync("B"))!.LastStatus);
    }

    [Fact]
    public async Task DependencyFailure_KeepsDependentJobBlocked()
    {
        _executor.Handler = (job, _) => Task.FromResult(job.WorkflowPath == "fail.json"
            ? new JobExecutionResult(false, Error: "echec A")
            : new JobExecutionResult(true));
        await AddScheduleAsync(Schedule("A", "fail.json", nextRunAt: T0));
        await AddScheduleAsync(Schedule("B", "b.json", nextRunAt: T0, dependsOn: ["A"]));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();
        Assert.Equal(JobStatus.Failed, (await _scheduleStore.GetByIdAsync("A"))!.LastStatus);

        await engine.TickAsync(T0.AddMinutes(1));
        await engine.WhenIdleAsync();

        var dependent = Assert.Single(await _jobStore.GetAllAsync(), j => j.ScheduleId == "B");
        Assert.Equal(JobStatus.Blocked, dependent.Status);
        Assert.Contains("En attente de : Nom A", dependent.Error);
        Assert.DoesNotContain("b.json", _executor.Started);
    }

    [Fact]
    public async Task MissingDependency_KeepsJobBlockedWithExplicitError()
    {
        await AddScheduleAsync(Schedule("B", "b.json", nextRunAt: T0, dependsOn: ["ghost"]));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        var blocked = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Blocked, blocked.Status);
        Assert.Contains("Dependance introuvable : ghost", blocked.Error);
        Assert.Empty(_executor.Started);
    }

    // ---- manual queue actions ---------------------------------------------

    [Fact]
    public async Task RunNow_BringsPendingJobForward_AndRefusesBlockedJob()
    {
        await _jobStore.InsertAsync(Job("j-future", "future.json", scheduledFor: T0.AddHours(1)));
        await AddScheduleAsync(Schedule("A", "a.json", nextRunAt: T0.AddYears(1)));
        await AddScheduleAsync(Schedule("B", "b.json", nextRunAt: T0, dependsOn: ["A"]));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();
        Assert.Empty(_executor.Started);
        var blocked = Assert.Single(await _jobStore.GetByStatusAsync(JobStatus.Blocked));
        Assert.Equal("B", blocked.ScheduleId);

        Assert.False(await engine.RunNowAsync(blocked.JobId));
        Assert.Equal(JobStatus.Blocked, (await _jobStore.GetByIdAsync(blocked.JobId))!.Status);
        Assert.False(await engine.RunNowAsync("missing"));

        Assert.True(await engine.RunNowAsync("j-future"));
        await engine.TickAsync();
        await engine.WhenIdleAsync();

        Assert.Equal(JobStatus.Succeeded, (await _jobStore.GetByIdAsync("j-future"))!.Status);
        Assert.Equal(["future.json"], _executor.Started);
    }

    [Fact]
    public async Task Cancel_QueuedJob_MarksCancelledAndNeverStarts()
    {
        await _jobStore.InsertAsync(Job("j-1", "queued.json", scheduledFor: T0.AddHours(1)));
        var engine = CreateEngine();

        Assert.True(await engine.CancelAsync("j-1"));
        var cancelled = await _jobStore.GetByIdAsync("j-1");
        Assert.Equal(JobStatus.Cancelled, cancelled!.Status);
        Assert.NotNull(cancelled.FinishedAt);
        Assert.Contains("Annule avant execution", cancelled.Error);
        Assert.False(await engine.CancelAsync("j-1"));
        Assert.False(await engine.CancelAsync("missing"));

        await engine.TickAsync();
        await engine.WhenIdleAsync();
        Assert.Empty(_executor.Started);
    }

    [Fact]
    public async Task Cancel_RunningJob_StopsThroughExecutorToken()
    {
        var never = new TaskCompletionSource<JobExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (_, ct) => await never.Task.WaitAsync(ct);
        await AddScheduleAsync(Schedule("s1", "slow.json", nextRunAt: T0));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Count == 1);
        var job = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Running, job.Status);

        Assert.True(await engine.CancelAsync(job.JobId));
        await engine.WhenIdleAsync();

        var cancelled = await _jobStore.GetByIdAsync(job.JobId);
        Assert.Equal(JobStatus.Cancelled, cancelled!.Status);
        Assert.NotNull(cancelled.FinishedAt);
        Assert.Contains("Annule pendant l'execution", cancelled.Error);
        Assert.Equal(JobStatus.Cancelled, (await _scheduleStore.GetByIdAsync("s1"))!.LastStatus);
        Assert.Equal(0, engine.RunningCount);
    }

    // ---- executor outcomes, restart, pause, concurrency --------------------

    [Fact]
    public async Task Executor_StayPending_ReturnsJobToPending_ThenRunsOnLaterPass()
    {
        _executor.Handler = (_, _) => Task.FromResult(new JobExecutionResult(false, Error: "appareil deconnecte", StayPending: true));
        await AddScheduleAsync(Schedule("s1", "stay.json", nextRunAt: T0));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        var pending = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Pending, pending.Status);
        Assert.Null(pending.StartedAt);
        Assert.Null(pending.FinishedAt);
        Assert.Equal("appareil deconnecte", pending.Error);
        Assert.Equal(0, engine.RunningCount);
        Assert.Equal(JobStatus.Pending, (await _scheduleStore.GetByIdAsync("s1"))!.LastStatus);

        _executor.Handler = (job, _) => Task.FromResult(new JobExecutionResult(true, "exec-1"));
        await engine.TickAsync(T0.AddMinutes(1));
        await engine.WhenIdleAsync();

        var done = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Succeeded, done.Status);
        Assert.Equal("exec-1", done.ExecutionId);
    }

    [Fact]
    public async Task ExecutorException_MarksJobFailed_AndScheduleFailed()
    {
        _executor.Handler = (_, _) => throw new InvalidOperationException("boom");
        await AddScheduleAsync(Schedule("s1", "boom.json", nextRunAt: T0));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        var job = Assert.Single(await _jobStore.GetAllAsync());
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Equal("boom", job.Error);
        Assert.NotNull(job.FinishedAt);
        Assert.Equal(JobStatus.Failed, (await _scheduleStore.GetByIdAsync("s1"))!.LastStatus);
        Assert.Equal(0, engine.RunningCount);
    }

    [Fact]
    public async Task Initialize_RequeuesRunningJobs_AndComputesMissingNextRun()
    {
        _devices.Serials = ["dev-1", "dev-2"];
        await _jobStore.InsertAsync(Job("j-crash", "restart.json", status: JobStatus.Running) with { StartedAt = T0.AddMinutes(-5) });
        await AddScheduleAsync(Schedule("s-once", "later.json", nextRunAt: null,
            triggerType: ScheduleTriggerType.Once, config: "{\"at\":\"2026-12-25T13:00:00+00:00\"}"));
        var engine = CreateEngine();

        await engine.InitializeAsync(T0);

        var requeued = await _jobStore.GetByIdAsync("j-crash");
        Assert.Equal(JobStatus.Pending, requeued!.Status);
        Assert.Null(requeued.StartedAt);
        Assert.Contains("redemarrage", requeued.Error);
        var schedule = await _scheduleStore.GetByIdAsync("s-once");
        Assert.Equal(T0.AddHours(1), schedule!.NextRunAt);

        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();
        Assert.Equal(JobStatus.Succeeded, (await _jobStore.GetByIdAsync("j-crash"))!.Status);
        Assert.Equal(["restart.json"], _executor.Started);
        Assert.Single(await _jobStore.GetAllAsync());

        await engine.TickAsync(T0.AddHours(1));
        await engine.WhenIdleAsync();
        Assert.Equal(2, (await _jobStore.GetAllAsync()).Count);
        Assert.Equal(JobStatus.Succeeded, (await _jobStore.GetByIdAsync(
            (await _jobStore.GetAllAsync()).Single(j => j.WorkflowPath == "later.json").JobId))!.Status);
    }

    [Fact]
    public async Task Pause_StopsFiringAndStarting_ResumeProcessesDueSchedule()
    {
        await AddScheduleAsync(Schedule("s1", "paused.json", nextRunAt: T0));
        var engine = CreateEngine();

        Assert.False(engine.IsPaused);
        engine.Pause();
        Assert.True(engine.IsPaused);
        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();

        Assert.Equal(T0, engine.LastTickAt);
        Assert.Empty(await _jobStore.GetAllAsync());
        Assert.Empty(_executor.Started);

        engine.Resume();
        await engine.TickAsync(T0);
        await engine.WhenIdleAsync();
        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobStore.GetAllAsync()).Status);
    }

    [Fact]
    public async Task PausedEngine_DoesNotDisturbJobAlreadyRunning()
    {
        var gate = new TaskCompletionSource<JobExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (_, ct) => await gate.Task.WaitAsync(ct);
        await AddScheduleAsync(Schedule("s1", "running.json", nextRunAt: T0));
        var engine = CreateEngine();

        await engine.TickAsync(T0);
        await WaitUntilAsync(() => _executor.Started.Count == 1);
        engine.Pause();
        gate.SetResult(new JobExecutionResult(true));
        await engine.WhenIdleAsync();

        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobStore.GetAllAsync()).Status);
    }

    [Fact]
    public async Task OverlappingTicks_StartPendingJobOnlyOnce()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _executor.Handler = async (_, ct) => { await gate.Task.WaitAsync(ct); return new JobExecutionResult(true); };
        await _jobStore.InsertAsync(Job("j-1", "overlap.json"));
        var engine = CreateEngine();

        var ticks = Enumerable.Range(0, 5).Select(_ => engine.TickAsync(T0)).ToArray();
        await Task.WhenAll(ticks);
        await WaitUntilAsync(() => _executor.Started.Count == 1);
        await Task.Delay(50);

        Assert.Single(_executor.Started);
        Assert.Single(await _jobStore.GetAllAsync());

        gate.SetResult();
        await engine.WhenIdleAsync();
        Assert.Equal(JobStatus.Succeeded, Assert.Single(await _jobStore.GetAllAsync()).Status);
    }

    // ---- test doubles ------------------------------------------------------

    private sealed class InMemoryScheduleStore : IScheduleRepository
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, ScheduleDefinition> _items = new(StringComparer.OrdinalIgnoreCase);

        public Task InsertAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                if (!_items.TryAdd(schedule.ScheduleId, schedule))
                    throw new InvalidOperationException("Horaire deja present.");
            }
            return Task.CompletedTask;
        }

        public Task UpdateAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                if (!_items.ContainsKey(schedule.ScheduleId)) throw new KeyNotFoundException("Horaire introuvable.");
                _items[schedule.ScheduleId] = schedule;
            }
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(string scheduleId, CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult(_items.Remove(scheduleId));
        }

        public Task<ScheduleDefinition?> GetByIdAsync(string scheduleId, CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult(_items.GetValueOrDefault(scheduleId));
        }

        public Task<ScheduleDefinition?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
        {
            lock (_sync)
                return Task.FromResult(_items.Values.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        }

        public Task<IReadOnlyList<ScheduleDefinition>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            lock (_sync)
                return Task.FromResult<IReadOnlyList<ScheduleDefinition>>(
                    _items.Values.OrderBy(s => s.ScheduleId, StringComparer.OrdinalIgnoreCase).ToArray());
        }
    }

    private sealed class InMemoryJobStore : IJobRepository
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, ScheduledJob> _items = new(StringComparer.OrdinalIgnoreCase);

        public Task InsertAsync(ScheduledJob job, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                if (!_items.TryAdd(job.JobId, job))
                    throw new InvalidOperationException("Job deja present.");
            }
            return Task.CompletedTask;
        }

        public Task UpdateAsync(ScheduledJob job, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                if (!_items.ContainsKey(job.JobId)) throw new KeyNotFoundException("Job introuvable.");
                _items[job.JobId] = job;
            }
            return Task.CompletedTask;
        }

        public Task<ScheduledJob?> GetByIdAsync(string jobId, CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult(_items.GetValueOrDefault(jobId));
        }

        public Task<IReadOnlyList<ScheduledJob>> GetByStatusAsync(string status, CancellationToken cancellationToken = default)
        {
            lock (_sync)
                return Task.FromResult<IReadOnlyList<ScheduledJob>>(
                    _items.Values.Where(j => j.Status.Equals(status, StringComparison.OrdinalIgnoreCase)).ToArray());
        }

        public Task<IReadOnlyList<ScheduledJob>> GetActiveForScheduleAsync(string scheduleId, CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                return Task.FromResult<IReadOnlyList<ScheduledJob>>(_items.Values
                    .Where(j => j.ScheduleId is not null &&
                                j.ScheduleId.Equals(scheduleId, StringComparison.OrdinalIgnoreCase) &&
                                (j.Status.Equals(JobStatus.Pending, StringComparison.OrdinalIgnoreCase) ||
                                 j.Status.Equals(JobStatus.Blocked, StringComparison.OrdinalIgnoreCase) ||
                                 j.Status.Equals(JobStatus.Running, StringComparison.OrdinalIgnoreCase)))
                    .ToArray());
            }
        }

        public Task<IReadOnlyList<ScheduledJob>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            lock (_sync) return Task.FromResult<IReadOnlyList<ScheduledJob>>(_items.Values.ToArray());
        }
    }

    private sealed class FakeInventory : ISchedulerDeviceInventory
    {
        private readonly object _sync = new();
        private List<string> _serials;

        public FakeInventory(IEnumerable<string> serials) => _serials = serials.ToList();

        public Exception? Failure { get; set; }

        public IReadOnlyList<string> Serials
        {
            get { lock (_sync) return _serials.ToArray(); }
            set { lock (_sync) _serials = value.ToList(); }
        }

        public Task<IReadOnlyList<string>> GetAvailableSerialsAsync(CancellationToken cancellationToken = default)
        {
            if (Failure is not null) return Task.FromException<IReadOnlyList<string>>(Failure);
            lock (_sync) return Task.FromResult<IReadOnlyList<string>>(_serials.ToArray());
        }
    }

    private sealed class TestJobExecutor : IJobExecutor
    {
        private readonly object _sync = new();
        private readonly List<string> _started = [];

        public Func<ScheduledJob, CancellationToken, Task<JobExecutionResult>> Handler { get; set; } =
            (job, _) => Task.FromResult(new JobExecutionResult(true, "exec-" + job.JobId));

        public IReadOnlyList<string> Started
        {
            get { lock (_sync) return _started.ToArray(); }
        }

        public async Task<JobExecutionResult> ExecuteAsync(ScheduledJob job, CancellationToken cancellationToken)
        {
            lock (_sync) _started.Add(job.WorkflowPath);
            return await Handler(job, cancellationToken).ConfigureAwait(false);
        }
    }
}
