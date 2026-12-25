using OkScript.Domain.Conditions;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Conditions;

/// <summary>Routes condition evaluations by evaluator type, with explicit timeout and cancellation.</summary>
public sealed class ConditionEvaluatorRegistry
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, IConditionEvaluator> _evaluators = new(StringComparer.OrdinalIgnoreCase);

    public ConditionEvaluatorRegistry()
    {
    }

    public ConditionEvaluatorRegistry(IEnumerable<IConditionEvaluator> evaluators)
    {
        ArgumentNullException.ThrowIfNull(evaluators);
        foreach (var evaluator in evaluators)
            Register(evaluator);
    }

    public IReadOnlyCollection<string> RegisteredTypes => _evaluators.Keys;

    public static ConditionEvaluatorRegistry CreateDefault() => new(
    [
        new VariableConditionEvaluator(),
        new ComparisonConditionEvaluator(),
        new YoloConditionEvaluator(),
        new OcrConditionEvaluator()
    ]);

    public void Register(IConditionEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        if (string.IsNullOrWhiteSpace(evaluator.EvaluatorType))
            throw new ArgumentException("EvaluatorType est obligatoire.", nameof(evaluator));
        if (!_evaluators.TryAdd(evaluator.EvaluatorType.Trim(), evaluator))
            throw new ArgumentException($"Evaluateur deja enregistre : '{evaluator.EvaluatorType}'.", nameof(evaluator));
    }

    public IConditionEvaluator Resolve(string evaluatorType)
    {
        if (string.IsNullOrWhiteSpace(evaluatorType))
            throw new ConditionEvaluationException("INVALID_CONDITION", "EvaluatorType est obligatoire.");
        return _evaluators.TryGetValue(evaluatorType.Trim(), out var evaluator)
            ? evaluator
            : throw new ConditionEvaluationException("UNKNOWN_EVALUATOR", $"Evaluateur de condition inconnu : '{evaluatorType}'.");
    }

    public async Task<ConditionResult> EvaluateAsync(
        ConditionDefinition condition,
        WorkflowExecutionContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(condition);
        ArgumentNullException.ThrowIfNull(context);
        var evaluator = Resolve(condition.EvaluatorType);

        var timeoutMs = condition.TimeoutMilliseconds ?? (int)DefaultTimeout.TotalMilliseconds;
        if (timeoutMs <= 0)
            throw new ConditionEvaluationException("INVALID_CONDITION", $"Timeout de condition invalide : {timeoutMs} ms.");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken, cancellationToken);
        linked.CancelAfter(timeoutMs);
        try
        {
            return await evaluator.EvaluateAsync(condition, context, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested || cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new ConditionEvaluationException("TIMEOUT",
                $"Condition '{condition.EvaluatorType}' expiree apres {timeoutMs} ms.", ex);
        }
    }
}
