namespace OkScript.Application.Scheduling;

/// <summary>Persistence contract for schedules.</summary>
public interface IScheduleRepository
{
    Task InsertAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default);
    Task UpdateAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(string scheduleId, CancellationToken cancellationToken = default);
    Task<ScheduleDefinition?> GetByIdAsync(string scheduleId, CancellationToken cancellationToken = default);
    Task<ScheduleDefinition?> GetByNameAsync(string name, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduleDefinition>> GetAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>Persistence contract for the job queue.</summary>
public interface IJobRepository
{
    Task InsertAsync(ScheduledJob job, CancellationToken cancellationToken = default);
    Task UpdateAsync(ScheduledJob job, CancellationToken cancellationToken = default);
    Task<ScheduledJob?> GetByIdAsync(string jobId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduledJob>> GetByStatusAsync(string status, CancellationToken cancellationToken = default);
    /// <summary>Returns pending, blocked and running jobs of one schedule (active jobs).</summary>
    Task<IReadOnlyList<ScheduledJob>> GetActiveForScheduleAsync(string scheduleId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduledJob>> GetAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>Live device inventory used for automatic device assignment.</summary>
public interface ISchedulerDeviceInventory
{
    Task<IReadOnlyList<string>> GetAvailableSerialsAsync(CancellationToken cancellationToken = default);
}

/// <summary>Executes one assigned job. Implemented over the workflow engine; faked in tests.</summary>
public interface IJobExecutor
{
    Task<JobExecutionResult> ExecuteAsync(ScheduledJob job, CancellationToken cancellationToken);
}
