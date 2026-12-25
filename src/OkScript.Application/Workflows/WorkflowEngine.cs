namespace OkScript.Application.Workflows;

public sealed class WorkflowEngine(WorkerManager workers)
{
    private readonly WorkerManager _workers = workers ?? throw new ArgumentNullException(nameof(workers));

    public async Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        IProgress<(string StepId, string State, int Attempt)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        WorkflowDefinitionLoader.Validate(definition);
        var started = DateTimeOffset.UtcNow;
        var results = new List<WorkflowStepResult>();
        var workflowFailed = false;

        foreach (var step in definition.Steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var worker = _workers.Get(step.Worker);
            WorkerExecutionResult? execution = null;
            Exception? lastException = null;
            var attempts = 0;

            for (var attempt = 1; attempt <= step.Retries + 1; attempt++)
            {
                attempts = attempt;
                progress?.Report((step.Id, "running", attempt));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(step.TimeoutSeconds));
                try
                {
                    execution = await worker.ExecuteAsync(step, timeout.Token).ConfigureAwait(false);
                    if (execution.Succeeded) break;
                    lastException = new InvalidOperationException(execution.Error ?? "Le worker a signalé un échec.");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) { lastException = ex; }

                if (attempt <= step.Retries)
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken).ConfigureAwait(false);
            }

            var succeeded = execution?.Succeeded == true;
            var error = succeeded ? null : lastException?.Message ?? execution?.Error ?? "Échec sans détail.";
            results.Add(new WorkflowStepResult(step.Id, succeeded ? "succeeded" : "failed", attempts, error, execution?.RunId));
            progress?.Report((step.Id, succeeded ? "succeeded" : "failed", attempts));

            if (!succeeded)
            {
                workflowFailed = true;
                if (!step.ContinueOnError) break;
            }
        }

        return new WorkflowRunResult(definition.Name, workflowFailed ? "failed" : "succeeded",
            results, started, DateTimeOffset.UtcNow);
    }
}
