using OkScript.Application.Workflows;

namespace OkScript.Infrastructure;

/// <summary>
/// Adapte une étape workflow au runner ok-script existant.
/// Le run MCP est suivi jusqu'à son état terminal avant de démarrer l'étape suivante.
/// </summary>
public sealed class OkScriptTaskWorkflowWorker(OkScriptRunService runs, OkScriptTaskService tasks) : IWorkflowWorker
{
    private readonly OkScriptRunService _runs = runs ?? throw new ArgumentNullException(nameof(runs));
    private readonly OkScriptTaskService _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));

    public string Name => "okscript-task";

    public async Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken)
    {
        var file = Path.GetFullPath(step.File);
        if (!File.Exists(file) || !file.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException("Fichier de tâche Python introuvable.", file);

        var started = await _runs.StartTaskAsync(file, cancellationToken).ConfigureAwait(false);
        try
        {
            while (!started.IsTerminal)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                started = await _runs.GetStatusAsync(started.RunId, cancellationToken).ConfigureAwait(false);
            }
            return new WorkerExecutionResult(started.State == "succeeded", started.RunId, started.Error);
        }
        catch (OperationCanceledException)
        {
            try { await _tasks.StopTaskAsync(started.RunId, CancellationToken.None).ConfigureAwait(false); }
            catch { /* Preserve the original cancellation/timeout. */ }
            throw;
        }
    }
}
