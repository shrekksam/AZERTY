using OkScript.Application.Composition;
using OkScript.Application.Scheduling;
using OkScript.Application.Workflows;
using OkScript.Infrastructure.LdPlayer;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Repositories;

namespace OkScript.App.Scheduling;

/// <summary>Composes the SQLite scheduler stack (database, repositories, engine) for the WPF window.</summary>
public sealed class SchedulerService : IApplicationHostedService
{
    private readonly SqliteConnectionFactory _factory;
    private readonly ScheduleRepository _schedules;
    private readonly JobRepository _jobs;
    private readonly TaskSchedulerEngine _engine;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private bool _allowRealExecution;
    private bool _initialized;

    public SchedulerService(Func<WorkflowEngine?> workflowEngineProvider)
    {
        ArgumentNullException.ThrowIfNull(workflowEngineProvider);
        _factory = new SqliteConnectionFactory();
        DatabasePath = _factory.DatabasePath;
        _schedules = new ScheduleRepository(_factory);
        _jobs = new JobRepository(_factory);
        _engine = new TaskSchedulerEngine(
            _schedules,
            _jobs,
            new LdPlayerDeviceInventory(new LdPlayerManager()),
            new WorkflowJobExecutor(workflowEngineProvider, () => _allowRealExecution));
    }

    public string DatabasePath { get; }

    /// <summary>Preview mode by default: no real workflow runs until the operator allows it.</summary>
    public bool AllowRealExecution
    {
        get => _allowRealExecution;
        set => _allowRealExecution = value;
    }

    public TaskSchedulerEngine Engine => _engine;

    public bool IsInitialized => _initialized;

    /// <summary>Hosted lifecycle: initializes the database and the engine once.</summary>
    public Task StartAsync(CancellationToken cancellationToken) => InitializeAsync(cancellationToken);

    /// <summary>The window owns the timer; central stop only needs to wait for an in-flight pass.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try { await _engine.WhenIdleAsync().WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    /// <summary>Initializes the database and requeues interrupted jobs once; repeated calls are no-ops.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _initGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized) return;
            await new DatabaseInitializer(_factory).InitializeAsync(cancellationToken).ConfigureAwait(false);
            await _engine.InitializeAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally { _initGate.Release(); }
    }

    public Task TickAsync(CancellationToken cancellationToken = default) => _engine.TickAsync(cancellationToken: cancellationToken);

    public Task<IReadOnlyList<ScheduleDefinition>> GetSchedulesAsync(CancellationToken cancellationToken = default) =>
        _schedules.GetAllAsync(cancellationToken);

    public Task<IReadOnlyList<ScheduledJob>> GetJobsAsync(CancellationToken cancellationToken = default) =>
        _jobs.GetAllAsync(cancellationToken);

    public async Task SaveScheduleAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        schedule.Validate();
        if (await _schedules.GetByIdAsync(schedule.ScheduleId, cancellationToken).ConfigureAwait(false) is null)
            await _schedules.InsertAsync(schedule, cancellationToken).ConfigureAwait(false);
        else
            await _schedules.UpdateAsync(schedule, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> DeleteScheduleAsync(string scheduleId, CancellationToken cancellationToken = default) =>
        _schedules.DeleteAsync(scheduleId, cancellationToken);

    public Task<bool> CancelJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        _engine.CancelAsync(jobId, cancellationToken);

    public Task<bool> RunNowAsync(string jobId, CancellationToken cancellationToken = default) =>
        _engine.RunNowAsync(jobId, cancellationToken);

    public Task WhenIdleAsync() => _engine.WhenIdleAsync();
}
