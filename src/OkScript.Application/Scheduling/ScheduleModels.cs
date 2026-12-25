namespace OkScript.Application.Scheduling;

/// <summary>Trigger kinds: one-shot at a timestamp, fixed interval, daily at a local time.</summary>
public static class ScheduleTriggerType
{
    public const string Once = "once";
    public const string Interval = "interval";
    public const string Daily = "daily";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { Once, Interval, Daily };
}

/// <summary>Lifecycle of a scheduled job in the queue.</summary>
public static class JobStatus
{
    /// <summary>Waiting for a dependency schedule to succeed.</summary>
    public const string Blocked = "blocked";
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";

    public static readonly IReadOnlySet<string> Terminal = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { Succeeded, Failed, Cancelled };

    public static bool IsTerminal(string? status) =>
        !string.IsNullOrWhiteSpace(status) && Terminal.Contains(status.Trim());
}

/// <summary>Priority levels (higher starts first). Stored as integers for ordering.</summary>
public static class JobPriority
{
    public const int Low = 0;
    public const int Normal = 50;
    public const int High = 100;

    public static int Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "low" or "basse" => Low,
        "high" or "haute" => High,
        _ => Normal
    };

    public static string Label(int priority) =>
        priority >= High ? "Haute" : priority <= Low ? "Basse" : "Normale";
}

/// <summary>Global execution caps for the scheduler.</summary>
public sealed record ResourceLimits(int MaxConcurrentJobs = 2, int MaxJobsPerDevice = 1)
{
    public static readonly ResourceLimits Default = new();

    public ResourceLimits Validate() => this with
    {
        MaxConcurrentJobs = MaxConcurrentJobs is >= 1 and <= 64
            ? MaxConcurrentJobs
            : throw new ArgumentOutOfRangeException(nameof(MaxConcurrentJobs), "MaxConcurrentJobs doit etre compris entre 1 et 64."),
        MaxJobsPerDevice = MaxJobsPerDevice is >= 1 and <= 8
            ? MaxJobsPerDevice
            : throw new ArgumentOutOfRangeException(nameof(MaxJobsPerDevice), "MaxJobsPerDevice doit etre compris entre 1 et 8.")
    };
}

/// <summary>Persisted schedule definition (table Schedules, migration 004).</summary>
public sealed record ScheduleDefinition
{
    public required string ScheduleId { get; init; }
    public required string Name { get; init; }
    public required string WorkflowPath { get; init; }
    public required string TriggerType { get; init; }
    public required string TriggerConfigJson { get; init; }
    public int Priority { get; init; } = JobPriority.Normal;
    /// <summary>Schedule ids that must succeed before this schedule can run.</summary>
    public IReadOnlyList<string> DependsOn { get; init; } = [];
    public string? DeviceSerial { get; init; }
    public bool Enabled { get; init; } = true;
    public DateTimeOffset? NextRunAt { get; init; }
    public DateTimeOffset? LastRunAt { get; init; }
    public string? LastStatus { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    /// <summary>True while a job of this schedule is pending or running (no pile-up).</summary>
    public bool HasActiveJob { get; init; }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ScheduleId))
            throw new ArgumentException("ScheduleId est obligatoire.", nameof(ScheduleId));
        if (string.IsNullOrWhiteSpace(Name))
            throw new ArgumentException("Name est obligatoire.", nameof(Name));
        if (string.IsNullOrWhiteSpace(WorkflowPath))
            throw new ArgumentException("WorkflowPath est obligatoire.", nameof(WorkflowPath));
        ScheduleTrigger.ValidateConfig(TriggerType, TriggerConfigJson);
        if (DependsOn is null)
            throw new ArgumentException("DependsOn ne peut pas etre nul.", nameof(DependsOn));
        foreach (var dependency in DependsOn)
        {
            if (string.IsNullOrWhiteSpace(dependency))
                throw new ArgumentException("DependsOn contient une dependance vide.", nameof(DependsOn));
            if (dependency.Trim().Equals(ScheduleId.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"L'horaire '{ScheduleId}' ne peut pas dependre de lui-meme.", nameof(DependsOn));
        }
    }
}

/// <summary>Persisted queue row (table Jobs, migration 004).</summary>
public sealed record ScheduledJob
{
    public required string JobId { get; init; }
    public string? ScheduleId { get; init; }
    public required string WorkflowPath { get; init; }
    public string? DeviceSerial { get; init; }
    public int Priority { get; init; } = JobPriority.Normal;
    public string Status { get; init; } = JobStatus.Pending;
    public DateTimeOffset ScheduledFor { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public string? Error { get; init; }
    public string? ExecutionId { get; init; }
    public string? WorkflowName { get; init; }

    public bool IsTerminal => JobStatus.IsTerminal(Status);
}

/// <summary>Outcome reported by the pluggable job executor.</summary>
public sealed record JobExecutionResult(
    bool Success,
    string? ExecutionId = null,
    string? Error = null,
    bool StayPending = false);
