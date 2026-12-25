using OkScript.Application.Conditions;

namespace OkScript.Application.Execution;

public sealed class StepExecutorRegistry
{
    private readonly Dictionary<string, IWorkflowNodeExecutor> _executors = new(StringComparer.OrdinalIgnoreCase);

    public StepExecutorRegistry()
    {
    }

    public StepExecutorRegistry(IEnumerable<IWorkflowNodeExecutor> executors)
    {
        ArgumentNullException.ThrowIfNull(executors);
        foreach (var executor in executors)
            Register(executor);
    }

    public IReadOnlyCollection<string> NodeTypes => _executors.Keys;
    public IReadOnlyList<IWorkflowNodeExecutor> Executors => _executors.Values.ToArray();

    public static StepExecutorRegistry CreateDefault(
        ConditionEvaluatorRegistry? conditions = null,
        ExecutionLimits? limits = null)
    {
        var registry = new StepExecutorRegistry();
        var conditionRegistry = conditions ?? ConditionEvaluatorRegistry.CreateDefault();
        var executionLimits = limits ?? ExecutionLimits.Default;
        registry.Register(new IfElseExecutor(conditionRegistry));
        registry.Register(new LoopExecutor(conditionRegistry, executionLimits));
        registry.Register(new WaitExecutor(executionLimits));
        registry.Register(new VerifyExecutor(conditionRegistry));
        return registry;
    }

    public void Register(IWorkflowNodeExecutor executor)
    {
        ArgumentNullException.ThrowIfNull(executor);
        if (string.IsNullOrWhiteSpace(executor.NodeType))
            throw new ArgumentException("NodeType est obligatoire.", nameof(executor));
        if (!_executors.TryAdd(executor.NodeType.Trim(), executor))
            throw new ArgumentException($"Executeur de noeud deja enregistre : '{executor.NodeType}'.", nameof(executor));
    }

    public bool Contains(string nodeType) =>
        !string.IsNullOrWhiteSpace(nodeType) && _executors.ContainsKey(nodeType.Trim());

    public bool TryResolve(string nodeType, out IWorkflowNodeExecutor executor)
    {
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            executor = null!;
            return false;
        }
        return _executors.TryGetValue(nodeType.Trim(), out executor!);
    }

    public IWorkflowNodeExecutor Resolve(string nodeType) =>
        TryResolve(nodeType, out var executor)
            ? executor
            : throw new InvalidOperationException($"Executeur de noeud non enregistre : '{nodeType}'.");
}
