namespace OkScript.Application.Execution;

public sealed record ExecutionLimits(
    int MaxNodeExecutions,
    int MaxLoopIterations,
    TimeSpan MaxExecutionDuration,
    TimeSpan MaxWaitDuration)
{
    public static ExecutionLimits Default { get; } = new(10_000, 100, TimeSpan.FromHours(1), TimeSpan.FromMinutes(5));

    public ExecutionLimits() : this(10_000, 100, TimeSpan.FromHours(1), TimeSpan.FromMinutes(5))
    {
    }

    public void Validate()
    {
        if (MaxNodeExecutions is < 1 or > 1_000_000)
            throw new ArgumentOutOfRangeException(nameof(MaxNodeExecutions));
        if (MaxLoopIterations is < 1 or > 10_000)
            throw new ArgumentOutOfRangeException(nameof(MaxLoopIterations));
        if (MaxExecutionDuration <= TimeSpan.Zero || MaxExecutionDuration > TimeSpan.FromDays(7))
            throw new ArgumentOutOfRangeException(nameof(MaxExecutionDuration));
        if (MaxWaitDuration <= TimeSpan.Zero || MaxWaitDuration > MaxExecutionDuration)
            throw new ArgumentOutOfRangeException(nameof(MaxWaitDuration));
    }
}
