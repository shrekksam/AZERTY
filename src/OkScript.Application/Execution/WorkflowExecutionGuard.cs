using System.Diagnostics;

namespace OkScript.Application.Execution;

public sealed class WorkflowExecutionLimitException : Exception
{
    public WorkflowExecutionLimitException(string code, string message) : base(message) => Code = code;
    public string Code { get; }
}

/// <summary>Enforces global step and duration limits for one graph execution.</summary>
public sealed class WorkflowExecutionGuard
{
    private readonly ExecutionLimits _limits;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public WorkflowExecutionGuard(ExecutionLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        limits.Validate();
        _limits = limits;
    }

    public ExecutionLimits Limits => _limits;
    public int ExecutedNodes { get; private set; }
    public TimeSpan Elapsed => _stopwatch.Elapsed;

    public void OnNodeExecuting(string nodeId)
    {
        if (string.IsNullOrWhiteSpace(nodeId))
            throw new ArgumentException("L'identifiant du noeud est obligatoire.", nameof(nodeId));
        ExecutedNodes++;
        if (ExecutedNodes > _limits.MaxNodeExecutions)
            throw new WorkflowExecutionLimitException("MAX_NODE_EXECUTIONS",
                $"Plafond d'executions de noeuds atteint : {_limits.MaxNodeExecutions}.");
        EnsureWithinDuration();
    }

    public void EnsureWithinDuration()
    {
        if (_stopwatch.Elapsed > _limits.MaxExecutionDuration)
            throw new WorkflowExecutionLimitException("EXECUTION_TIMEOUT",
                $"Duree maximale d'execution depassee : {_limits.MaxExecutionDuration}.");
    }
}
