namespace OkScript.Application.Scheduling;

/// <summary>
/// Tick-driven scheduler: fires due schedules into the queue, unblocks dependency-waiting jobs,
/// assigns devices, enforces resource limits and runs jobs through the pluggable <see cref="IJobExecutor"/>.
/// </summary>
/// <remarks>
/// Passes are serialized by <c>_tickGate</c>. Every job state change is re-read and written under
/// <c>_stateGate</c> (via <see cref="MutateJobAsync"/>), so a cancellation or terminal state is never
/// overwritten by a stale snapshot. Running job tasks are tracked in <c>_running</c> for <see cref="WhenIdleAsync"/>.
/// </remarks>
public sealed class TaskSchedulerEngine
{
    private readonly IScheduleRepository _schedules;
    private readonly IJobRepository _jobs;
    private readonly ISchedulerDeviceInventory _devices;
    private readonly IJobExecutor _executor;
    private readonly TimeProvider _timeProvider;

    private readonly SemaphoreSlim _tickGate = new(1, 1);
    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private readonly object _sync = new();
    private readonly Dictionary<string, Task> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _runningByDevice = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CancellationTokenSource> _cancellationSources = new(StringComparer.OrdinalIgnoreCase);

    private volatile bool _paused;

    public TaskSchedulerEngine(
        IScheduleRepository schedules,
        IJobRepository jobs,
        ISchedulerDeviceInventory devices,
        IJobExecutor executor,
        ResourceLimits? limits = null,
        TimeProvider? timeProvider = null)
    {
        _schedules = schedules ?? throw new ArgumentNullException(nameof(schedules));
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _timeProvider = timeProvider ?? TimeProvider.System;
        Limits = (limits ?? ResourceLimits.Default).Validate();
    }

    public ResourceLimits Limits { get; private set; }

    public DateTimeOffset? LastTickAt { get; private set; }

    public bool IsPaused => _paused;

    public int RunningCount
    {
        get { lock (_sync) { PurgeCompletedLocked(); return _running.Count; } }
    }

    /// <summary>Global pause: passes do not fire, unblock or start anything. Running jobs finish normally.</summary>
    public void Pause() => _paused = true;

    public void Resume() => _paused = false;

    public void ApplyLimits(ResourceLimits limits)
    {
        Limits = (limits ?? throw new ArgumentNullException(nameof(limits))).Validate();
    }

    /// <summary>
    /// Startup recovery: jobs left Running by a crash go back to Pending, and enabled schedules
    /// without a next run date get one computed from their trigger.
    /// </summary>
    public async Task InitializeAsync(DateTimeOffset? now = null, CancellationToken cancellationToken = default)
    {
        await _tickGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var moment = now ?? Now();
            foreach (var job in await _jobs.GetByStatusAsync(JobStatus.Running, cancellationToken).ConfigureAwait(false))
            {
                await _jobs.UpdateAsync(job with
                {
                    Status = JobStatus.Pending,
                    StartedAt = null,
                    Error = "Relance apres redemarrage du planificateur."
                }, cancellationToken).ConfigureAwait(false);
            }

            foreach (var schedule in await _schedules.GetAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!schedule.Enabled || schedule.NextRunAt is not null) continue;
                var next = ScheduleTrigger.ComputeNext(schedule.TriggerType, schedule.TriggerConfigJson, moment);
                await MutateScheduleAsync(schedule.ScheduleId,
                    current => current with { NextRunAt = next, UpdatedAt = moment }, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _tickGate.Release();
        }
    }

    /// <summary>One scheduler pass. Passes never overlap; eligible jobs start in the background.</summary>
    public async Task TickAsync(DateTimeOffset? now = null, CancellationToken cancellationToken = default)
    {
        await _tickGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var moment = now ?? Now();
            LastTickAt = moment;
            if (_paused) return;
            await FireDueSchedulesAsync(moment, cancellationToken).ConfigureAwait(false);
            await UnblockJobsAsync(cancellationToken).ConfigureAwait(false);
            await StartEligibleJobsAsync(moment, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _tickGate.Release();
        }
    }

    /// <summary>Awaits every job started by this engine instance (test determinism and graceful stop).</summary>
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] snapshot;
            lock (_sync)
            {
                PurgeCompletedLocked();
                snapshot = _running.Values.ToArray();
            }
            if (snapshot.Length == 0) return;
            await Task.WhenAll(snapshot).ConfigureAwait(false);
        }
    }

    /// <summary>Cancels a queued or running job. Running jobs stop through their executor token.</summary>
    public async Task<bool> CancelAsync(string jobId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jobId)) throw new ArgumentException("jobId est obligatoire.", nameof(jobId));
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var job = await _jobs.GetByIdAsync(jobId, cancellationToken).ConfigureAwait(false);
            if (job is null || JobStatus.IsTerminal(job.Status)) return false;
            CancellationTokenSource? cts;
            lock (_sync)
            {
                _cancellationSources.TryGetValue(jobId, out cts);
            }
            if (cts is not null)
            {
                // The job state becomes Cancelled when the executor acknowledges the cancellation.
                cts.Cancel();
                return true;
            }
            await _jobs.UpdateAsync(job with
            {
                Status = JobStatus.Cancelled,
                FinishedAt = Now(),
                Error = "Annule avant execution."
            }, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>
    /// Brings a pending job forward to now. A blocked or running job is refused:
    /// dependencies are only released by the scheduler pass.
    /// </summary>
    public async Task<bool> RunNowAsync(string jobId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(jobId)) throw new ArgumentException("jobId est obligatoire.", nameof(jobId));
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var job = await _jobs.GetByIdAsync(jobId, cancellationToken).ConfigureAwait(false);
            if (job is null || !job.Status.Equals(JobStatus.Pending, StringComparison.OrdinalIgnoreCase)) return false;
            await _jobs.UpdateAsync(job with { ScheduledFor = Now() }, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    // ---- schedule firing ---------------------------------------------------

    private async Task FireDueSchedulesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var schedule in await _schedules.GetAllAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!schedule.Enabled) continue;
            if ((await _jobs.GetActiveForScheduleAsync(schedule.ScheduleId, cancellationToken).ConfigureAwait(false)).Count > 0)
                continue; // one active job at a time: the queue never piles up

            if (schedule.NextRunAt is null)
            {
                var initial = ScheduleTrigger.ComputeNext(schedule.TriggerType, schedule.TriggerConfigJson, now);
                await MutateScheduleAsync(schedule.ScheduleId,
                    current => current with { NextRunAt = initial, UpdatedAt = now }, cancellationToken).ConfigureAwait(false);
                continue;
            }
            if (schedule.NextRunAt > now) continue;

            var job = new ScheduledJob
            {
                JobId = $"job-{Guid.NewGuid():N}",
                ScheduleId = schedule.ScheduleId,
                WorkflowPath = schedule.WorkflowPath,
                DeviceSerial = schedule.DeviceSerial,
                Priority = schedule.Priority,
                Status = schedule.DependsOn is { Count: > 0 } ? JobStatus.Blocked : JobStatus.Pending,
                ScheduledFor = schedule.NextRunAt.Value,
                CreatedAt = now,
                WorkflowName = schedule.Name
            };
            await _jobs.InsertAsync(job, cancellationToken).ConfigureAwait(false);

            var previous = schedule.NextRunAt.Value;
            var next = ScheduleTrigger.AdvancePast(schedule.TriggerType, schedule.TriggerConfigJson, previous, now);
            var isOnce = schedule.TriggerType.Trim().Equals(ScheduleTriggerType.Once, StringComparison.OrdinalIgnoreCase);
            await MutateScheduleAsync(schedule.ScheduleId, current => current with
            {
                NextRunAt = next,
                LastRunAt = now,
                LastStatus = JobStatus.Pending,
                Enabled = isOnce ? false : current.Enabled,
                UpdatedAt = now
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    // ---- dependencies ------------------------------------------------------

    private async Task UnblockJobsAsync(CancellationToken cancellationToken)
    {
        foreach (var job in await _jobs.GetByStatusAsync(JobStatus.Blocked, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (job.ScheduleId is null)
            {
                await MutateJobAsync(job.JobId,
                    current => current.Status.Equals(JobStatus.Blocked, StringComparison.OrdinalIgnoreCase)
                        ? current with { Status = JobStatus.Pending, Error = null }
                        : null, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var schedule = await _schedules.GetByIdAsync(job.ScheduleId, cancellationToken).ConfigureAwait(false);
            if (schedule is null)
            {
                await MutateJobAsync(job.JobId,
                    current => current.Status.Equals(JobStatus.Blocked, StringComparison.OrdinalIgnoreCase)
                        ? current with { Error = "Dependance invalide : planificateur supprime." }
                        : null, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var statusBySchedule = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            var namesBySchedule = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var missing = new List<string>();
            foreach (var dependencyId in schedule.DependsOn ?? [])
            {
                if (string.IsNullOrWhiteSpace(dependencyId)) continue;
                var trimmed = dependencyId.Trim();
                var dependency = await _schedules.GetByIdAsync(trimmed, cancellationToken).ConfigureAwait(false);
                if (dependency is null)
                {
                    missing.Add(trimmed);
                    continue;
                }
                statusBySchedule[trimmed] = dependency.LastStatus;
                namesBySchedule[trimmed] = dependency.Name;
            }

            if (missing.Count > 0)
            {
                var error = $"Dependance introuvable : {string.Join(", ", missing)}.";
                await MutateJobAsync(job.JobId,
                    current => current.Status.Equals(JobStatus.Blocked, StringComparison.OrdinalIgnoreCase)
                        ? current with { Error = error }
                        : null, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var unmet = TaskDependencyGraph.GetUnmetDependencies(schedule, statusBySchedule);
            if (unmet.Count == 0)
            {
                await MutateJobAsync(job.JobId,
                    current => current.Status.Equals(JobStatus.Blocked, StringComparison.OrdinalIgnoreCase)
                        ? current with { Status = JobStatus.Pending, Error = null }
                        : null, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var waiting = unmet.Select(id => namesBySchedule.TryGetValue(id, out var name) ? name : id);
                var error = $"En attente de : {string.Join(", ", waiting)}.";
                await MutateJobAsync(job.JobId,
                    current => current.Status.Equals(JobStatus.Blocked, StringComparison.OrdinalIgnoreCase)
                        ? current with { Error = error }
                        : null, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // ---- assignment + limits -----------------------------------------------

    private enum StartOutcome { Started, Skipped, LimitReached }

    private async Task StartEligibleJobsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pending = await _jobs.GetByStatusAsync(JobStatus.Pending, cancellationToken).ConfigureAwait(false);
        var candidates = pending
            .Where(job => job.ScheduledFor <= now)
            .OrderByDescending(job => job.Priority)
            .ThenBy(job => job.ScheduledFor)
            .ThenBy(job => job.JobId, StringComparer.Ordinal)
            .ToList();
        if (candidates.Count == 0) return;

        IReadOnlyList<string> available;
        try
        {
            available = await _devices.GetAvailableSerialsAsync(cancellationToken).ConfigureAwait(false) ?? [];
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            available = []; // inventory failure = nothing assignable in this pass
        }

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await TryStartAsync(candidate, now, available, cancellationToken).ConfigureAwait(false) == StartOutcome.LimitReached)
                return;
        }
    }

    private async Task<StartOutcome> TryStartAsync(
        ScheduledJob candidate, DateTimeOffset now, IReadOnlyList<string> available, CancellationToken cancellationToken)
    {
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync) PurgeCompletedLocked();
            var current = await _jobs.GetByIdAsync(candidate.JobId, cancellationToken).ConfigureAwait(false);
            if (current is null || !current.Status.Equals(JobStatus.Pending, StringComparison.OrdinalIgnoreCase))
                return StartOutcome.Skipped;
            if (RunningCount >= Limits.MaxConcurrentJobs)
                return StartOutcome.LimitReached;

            var serial = current.DeviceSerial;
            if (serial is null)
            {
                serial = available
                    .Where(s => _runningByDevice.GetValueOrDefault(s) < Limits.MaxJobsPerDevice)
                    .OrderBy(s => _runningByDevice.GetValueOrDefault(s))
                    .ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (serial is null)
                {
                    await _jobs.UpdateAsync(current with { Error = "Aucun emulateur disponible (affectation automatique)." }, cancellationToken).ConfigureAwait(false);
                    return StartOutcome.Skipped;
                }
            }
            else
            {
                var isAvailable = available.Contains(serial, StringComparer.OrdinalIgnoreCase);
                var loaded = _runningByDevice.GetValueOrDefault(serial);
                if (!isAvailable || loaded >= Limits.MaxJobsPerDevice)
                {
                    var error = isAvailable
                        ? $"Appareil {serial} occupe (limite {Limits.MaxJobsPerDevice} job(s) par appareil)."
                        : $"Appareil {serial} indisponible.";
                    await _jobs.UpdateAsync(current with { Error = error }, cancellationToken).ConfigureAwait(false);
                    return StartOutcome.Skipped;
                }
            }

            var assigned = current with
            {
                DeviceSerial = serial,
                Status = JobStatus.Running,
                StartedAt = now,
                Error = null
            };
            await _jobs.UpdateAsync(assigned, cancellationToken).ConfigureAwait(false);

            var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var registered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = Task.Run(async () =>
            {
                await registered.Task.ConfigureAwait(false);
                await RunJobAsync(assigned, cts).ConfigureAwait(false);
            });
            lock (_sync)
            {
                _running[assigned.JobId] = task;
                _runningByDevice[serial] = _runningByDevice.GetValueOrDefault(serial) + 1;
                _cancellationSources[assigned.JobId] = cts;
            }
            registered.SetResult();
            return StartOutcome.Started;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private async Task RunJobAsync(ScheduledJob job, CancellationTokenSource cts)
    {
        try
        {
            var result = await _executor.ExecuteAsync(job, cts.Token).ConfigureAwait(false);
            if (result.StayPending)
            {
                await MutateJobAsync(job.JobId, current => JobStatus.IsTerminal(current.Status)
                    ? null
                    : current with { Status = JobStatus.Pending, StartedAt = null, Error = result.Error ?? "En attente des prerequis." }).ConfigureAwait(false);
            }
            else if (result.Success)
            {
                await MutateJobAsync(job.JobId, current => JobStatus.IsTerminal(current.Status)
                    ? null
                    : current with { Status = JobStatus.Succeeded, FinishedAt = Now(), ExecutionId = result.ExecutionId, Error = null }).ConfigureAwait(false);
                await MarkScheduleAsync(job, JobStatus.Succeeded).ConfigureAwait(false);
            }
            else
            {
                await MutateJobAsync(job.JobId, current => JobStatus.IsTerminal(current.Status)
                    ? null
                    : current with { Status = JobStatus.Failed, FinishedAt = Now(), ExecutionId = result.ExecutionId, Error = result.Error ?? "Echec inconnu." }).ConfigureAwait(false);
                await MarkScheduleAsync(job, JobStatus.Failed).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            await MutateJobAsync(job.JobId, current => JobStatus.IsTerminal(current.Status)
                ? null
                : current with { Status = JobStatus.Cancelled, FinishedAt = Now(), Error = "Annule pendant l'execution." }).ConfigureAwait(false);
            await MarkScheduleAsync(job, JobStatus.Cancelled).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await MutateJobAsync(job.JobId, current => JobStatus.IsTerminal(current.Status)
                ? null
                : current with { Status = JobStatus.Failed, FinishedAt = Now(), Error = ex.Message }).ConfigureAwait(false);
            await MarkScheduleAsync(job, JobStatus.Failed).ConfigureAwait(false);
        }
        finally
        {
            lock (_sync)
            {
                _running.Remove(job.JobId);
                _cancellationSources.Remove(job.JobId);
                var serial = job.DeviceSerial;
                if (serial is not null && _runningByDevice.GetValueOrDefault(serial) > 0)
                    _runningByDevice[serial] = _runningByDevice.GetValueOrDefault(serial) - 1;
            }
            cts.Dispose();
        }
    }

    private async Task MarkScheduleAsync(ScheduledJob job, string status)
    {
        if (job.ScheduleId is null) return;
        var now = Now();
        await MutateScheduleAsync(job.ScheduleId,
            schedule => schedule with { LastStatus = status, UpdatedAt = now }, CancellationToken.None).ConfigureAwait(false);
    }

    // ---- state helpers -----------------------------------------------------

    /// <summary>Only way the engine writes job state: re-reads the job under the state gate before applying the change.</summary>
    private async Task MutateJobAsync(
        string jobId,
        Func<ScheduledJob, ScheduledJob?> change,
        CancellationToken cancellationToken = default)
    {
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await _jobs.GetByIdAsync(jobId, cancellationToken).ConfigureAwait(false);
            if (current is null) return;
            var next = change(current);
            if (next is not null)
                await _jobs.UpdateAsync(next, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private async Task MutateScheduleAsync(
        string scheduleId,
        Func<ScheduleDefinition, ScheduleDefinition?> change,
        CancellationToken cancellationToken = default)
    {
        await _stateGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = await _schedules.GetByIdAsync(scheduleId, cancellationToken).ConfigureAwait(false);
            if (current is null) return;
            var next = change(current);
            if (next is not null)
                await _schedules.UpdateAsync(next, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private void PurgeCompletedLocked()
    {
        foreach (var key in _running.Where(pair => pair.Value.IsCompleted).Select(pair => pair.Key).ToList())
            _running.Remove(key);
    }

    private DateTimeOffset Now() => _timeProvider.GetUtcNow();
}
