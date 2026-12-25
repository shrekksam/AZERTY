using OkScript.Application.Scheduling;
using OkScript.Application.Workflows;

namespace OkScript.App.Scheduling;

/// <summary>
/// Runs a scheduled job through the live workflow engine. Real execution is disabled by default
/// (preview mode): without explicit authorization the job stays pending and no action is replayed.
/// </summary>
internal sealed class WorkflowJobExecutor(Func<WorkflowEngine?> engineProvider, Func<bool> allowRealExecution) : IJobExecutor
{
    public async Task<JobExecutionResult> ExecuteAsync(ScheduledJob job, CancellationToken cancellationToken)
    {
        if (!allowRealExecution())
            return new JobExecutionResult(false, null,
                "Mode apercu : execution reelle non autorisee. Cochez l'autorisation dans la fenetre Planificateur.", StayPending: true);

        var engine = engineProvider();
        if (engine is null)
            return new JobExecutionResult(false, null,
                "Runtime MCP non connecte : job remis en attente.", StayPending: true);

        WorkflowDefinition definition;
        try
        {
            definition = await WorkflowDefinitionLoader.LoadAsync(job.WorkflowPath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new JobExecutionResult(false, null, "Workflow illisible : " + ex.Message);
        }

        try
        {
            var result = await engine.ExecuteAsync(definition, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.State.Equals("succeeded", StringComparison.OrdinalIgnoreCase))
                return new JobExecutionResult(true);

            var error = result.Steps.FirstOrDefault(step => step.State.Equals("failed", StringComparison.OrdinalIgnoreCase))?.Error;
            return new JobExecutionResult(false, null, error ?? $"Le workflow s'est termine en etat '{result.State}'.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new JobExecutionResult(false, null, ex.Message);
        }
    }
}
