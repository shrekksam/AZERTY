using OkScript.Application.Conditions;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Execution;

/// <summary>Executes a validated workflow graph with bounded steps, loops and duration.</summary>
public sealed class ControlFlowEngine : IControlFlowEngine
{
    private readonly StepExecutorRegistry _executors;
    private readonly ExecutionLimits _limits;

    public ControlFlowEngine(
        StepExecutorRegistry executors,
        ExecutionLimits? limits = null,
        ConditionEvaluatorRegistry? conditions = null)
    {
        ArgumentNullException.ThrowIfNull(executors);
        _limits = limits ?? ExecutionLimits.Default;
        _limits.Validate();
        var conditionRegistry = conditions ?? ConditionEvaluatorRegistry.CreateDefault();

        _executors = new StepExecutorRegistry();
        foreach (var executor in executors.Executors)
            _executors.Register(executor);
        foreach (var control in StepExecutorRegistry.CreateDefault(conditionRegistry, _limits).Executors)
        {
            if (!_executors.Contains(control.NodeType))
                _executors.Register(control);
        }
    }

    public async Task<WorkflowExecutionResult> ExecuteAsync(
        WorkflowGraph graph,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(context);

        var issues = new WorkflowGraphValidator().Validate(graph);
        if (issues.Count > 0)
            return Failure("GRAPH_INVALID", string.Join(" | ", issues.Select(i => $"{i.Code}: {i.Message}")), null, 0);

        var nodes = graph.Nodes.ToDictionary(n => n.Id.Trim(), StringComparer.OrdinalIgnoreCase);
        var outgoing = graph.Connections
            .GroupBy(c => c.SourceNodeId.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var entry = graph.Nodes.FirstOrDefault(n => n.Type.Trim().Equals(WorkflowNodeType.Start, StringComparison.OrdinalIgnoreCase))
            ?? graph.Nodes.FirstOrDefault(n => !graph.Connections.Any(c => c.TargetNodeId.Trim().Equals(n.Id.Trim(), StringComparison.OrdinalIgnoreCase)));
        if (entry is null)
            return Failure("NO_ENTRY_NODE", "Aucun noeud d'entree n'a ete trouve.", null, 0);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, cancellationToken);
        timeoutCts.CancelAfter(_limits.MaxExecutionDuration);
        var guard = new WorkflowExecutionGuard(_limits);
        var history = new List<NodeExecutionResult>();
        context.State = WorkflowExecutionState.Running;
        WorkflowNode? current = entry;
        string? lastNodeId = null;

        try
        {
            while (current is not null)
            {
                timeoutCts.Token.ThrowIfCancellationRequested();
                guard.OnNodeExecuting(current.Id);
                lastNodeId = current.Id;
                context.CurrentNodeId = current.Id;
                context.ExecutedNodeCount++;

                NodeExecutionResult result;
                if (current.Type.Trim().Equals(WorkflowNodeType.Start, StringComparison.OrdinalIgnoreCase))
                {
                    result = new NodeExecutionResult(true, WorkflowPort.Out, null, "START");
                }
                else if (current.Type.Trim().Equals(WorkflowNodeType.End, StringComparison.OrdinalIgnoreCase))
                {
                    result = new NodeExecutionResult(true, null, null, "END");
                }
                else
                {
                    if (!_executors.TryResolve(current.Type, out var executor))
                        return Failure("UNKNOWN_NODE_EXECUTOR", $"Aucun executeur pour le type de noeud '{current.Type}'.", lastNodeId, guard.ExecutedNodes, history);
                    result = await executor.ExecuteAsync(current, context, timeoutCts.Token).ConfigureAwait(false);
                }
                history.Add(result);

                if (!result.Success)
                {
                    if (result.NextPort is not null &&
                        TryResolveNext(nodes, outgoing, current, result.NextPort, out var errorNext))
                    {
                        current = errorNext;
                        continue;
                    }
                    return Failure(result.ErrorCode ?? "NODE_FAILED", result.Message ?? $"Echec du noeud '{current.Id}'.", lastNodeId, guard.ExecutedNodes, history);
                }

                if (string.IsNullOrWhiteSpace(result.NextPort))
                {
                    context.CompletedNodes.Add(current.Id);
                    context.State = WorkflowExecutionState.Succeeded;
                    return new WorkflowExecutionResult(true, "succeeded", null, "Execution terminee.", history, lastNodeId, guard.ExecutedNodes);
                }

                if (!TryResolveNext(nodes, outgoing, current, result.NextPort, out var next))
                {
                    return Failure("PORT_NOT_CONNECTED",
                        $"Noeud '{current.Id}' : le port '{result.NextPort}' n'a aucune connexion.", lastNodeId, guard.ExecutedNodes, history);
                }
                current = next;
                guard.EnsureWithinDuration();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || context.CancellationToken.IsCancellationRequested)
        {
            context.State = WorkflowExecutionState.Cancelled;
            throw;
        }
        catch (OperationCanceledException)
        {
            context.State = WorkflowExecutionState.Failed;
            return Failure("EXECUTION_TIMEOUT", $"Duree maximale d'execution depassee : {_limits.MaxExecutionDuration}.", lastNodeId, guard.ExecutedNodes, history);
        }
        catch (WorkflowExecutionLimitException ex)
        {
            context.State = WorkflowExecutionState.Failed;
            return Failure(ex.Code, ex.Message, lastNodeId, guard.ExecutedNodes, history);
        }

        context.State = WorkflowExecutionState.Succeeded;
        return new WorkflowExecutionResult(true, "succeeded", null, "Execution terminee.", history, lastNodeId, guard.ExecutedNodes);
    }

    private static bool TryResolveNext(
        IReadOnlyDictionary<string, WorkflowNode> nodes,
        IReadOnlyDictionary<string, List<WorkflowConnection>> outgoing,
        WorkflowNode current,
        string port,
        out WorkflowNode? next)
    {
        next = null;
        if (!outgoing.TryGetValue(current.Id.Trim(), out var connections)) return false;
        var connection = connections.FirstOrDefault(c => c.SourcePort.Trim().Equals(port.Trim(), StringComparison.OrdinalIgnoreCase));
        if (connection is null) return false;
        if (!nodes.TryGetValue(connection.TargetNodeId.Trim(), out next)) return false;
        return true;
    }

    private static WorkflowExecutionResult Failure(
        string code, string message, string? lastNodeId, int executedNodes, IReadOnlyList<NodeExecutionResult>? history = null) =>
        new(false, "failed", code, message, history, lastNodeId, executedNodes);
}
