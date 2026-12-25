using OkScript.Domain.Workflows;

namespace OkScript.Application.Workflows;

public sealed class WorkflowEngine(WorkerManager workers) : IAsyncDisposable, IWorkflowExecutionEngine
{
    private readonly WorkerManager _workers = workers ?? throw new ArgumentNullException(nameof(workers));
    private readonly WorkflowContextFactory _contexts = new();

    /// <summary>Releases the workers owned by this engine once.</summary>
    public ValueTask DisposeAsync() => _workers.DisposeAsync();

    public Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        IProgress<(string StepId, string State, int Attempt)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var deviceSerial = definition.Steps.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.DeviceSerial))?.DeviceSerial ?? "local";
        var context = _contexts.Create(Guid.NewGuid().ToString("N"), deviceSerial, cancellationToken);
        return ExecuteAsync(definition, context, progress, cancellationToken);
    }

    /// <summary>Executes a sequential workflow with an explicit per-device execution context.</summary>
    public async Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        WorkflowExecutionContext context,
        IProgress<(string StepId, string State, int Attempt)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(context);
        WorkflowDefinitionLoader.Validate(definition);
        var ct = context.CancellationToken.CanBeCanceled ? context.CancellationToken : cancellationToken;
        var started = DateTimeOffset.UtcNow;
        var results = new List<WorkflowStepResult>();
        var workflowFailed = false;
        context.State = WorkflowExecutionState.Running;

        try
        {
            foreach (var step in definition.Steps)
            {
                ct.ThrowIfCancellationRequested();
                context.CurrentNodeId = step.Id;
                context.ExecutedNodeCount++;
                var worker = _workers.Get(step.Worker);
                WorkerExecutionResult? execution = null;
                Exception? lastException = null;
                var attempts = 0;

                for (var attempt = 1; attempt <= step.Retries + 1; attempt++)
                {
                    attempts = attempt;
                    progress?.Report((step.Id, "running", attempt));
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(step.TimeoutSeconds));
                    var timedOut = false;
                    try
                    {
                        execution = await worker.ExecuteAsync(step, timeout.Token).ConfigureAwait(false);
                        if (execution.Succeeded) break;
                        lastException = new InvalidOperationException(execution.Error ?? "Le worker a signalé un échec.");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (OperationCanceledException)
                    {
                        timedOut = true;
                        lastException = new TimeoutException($"Étape '{step.Id}' : délai dépassé (résultat inconnu).");
                    }
                    catch (Exception ex) { lastException = ex; }

                    // An action whose result is unknown (timeout) must never be replayed blindly.
                    if (timedOut && IsTactileAction(step)) break;
                    if (attempt <= step.Retries)
                        await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), ct).ConfigureAwait(false);
                }

                var succeeded = execution?.Succeeded == true;
                var error = succeeded ? null : lastException?.Message ?? execution?.Error ?? "Échec sans détail.";
                results.Add(new WorkflowStepResult(step.Id, succeeded ? "succeeded" : "failed", attempts, error, execution?.RunId));
                progress?.Report((step.Id, succeeded ? "succeeded" : "failed", attempts));

                if (succeeded) context.CompletedNodes.Add(step.Id);
                if (!succeeded)
                {
                    workflowFailed = true;
                    if (!step.ContinueOnError) break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            context.State = WorkflowExecutionState.Cancelled;
            throw;
        }

        context.State = workflowFailed ? WorkflowExecutionState.Failed : WorkflowExecutionState.Succeeded;
        return new WorkflowRunResult(definition.Name, workflowFailed ? "failed" : "succeeded",
            results, started, DateTimeOffset.UtcNow);
    }

    private static bool IsTactileAction(WorkflowStep step) =>
        step.Worker.Equals("ldplayer-adb", StringComparison.OrdinalIgnoreCase) &&
        (string.Equals(step.Action, "tap", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(step.Action, "swipe", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(step.Action, "keyevent", StringComparison.OrdinalIgnoreCase));
}
