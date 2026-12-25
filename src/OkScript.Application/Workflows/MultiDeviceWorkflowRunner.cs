using OkScript.Domain.Workflows;

namespace OkScript.Application.Workflows;

public sealed record DeviceWorkflowRunResult(
    string DeviceSerial, string State, IReadOnlyList<WorkflowStepResult> Steps, string? Error = null,
    WorkflowExecutionContext? Context = null);

public sealed record MultiDeviceWorkflowRunResult(
    string WorkflowName, string State, IReadOnlyList<DeviceWorkflowRunResult> Devices,
    DateTimeOffset StartedAt, DateTimeOffset FinishedAt);

/// <summary>
/// Runs independent LDPlayer device lanes concurrently. Steps targeting the same ADB serial
/// remain sequential. This runner intentionally accepts only ldplayer-adb steps.
/// </summary>
public sealed class MultiDeviceWorkflowRunner(WorkflowEngine engine)
{
    private readonly WorkflowEngine _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    private readonly WorkflowContextFactory _contexts = new();

    public async Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        IProgress<(string DeviceSerial, string StepId, string State)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var detailed = await ExecuteDetailedAsync(definition, progress, cancellationToken).ConfigureAwait(false);
        var flattened = detailed.Devices.SelectMany(d => d.Steps).ToArray();
        return new WorkflowRunResult(detailed.WorkflowName, detailed.State, flattened, detailed.StartedAt, detailed.FinishedAt);
    }

    public async Task<MultiDeviceWorkflowRunResult> ExecuteDetailedAsync(
        WorkflowDefinition definition,
        IProgress<(string DeviceSerial, string StepId, string State)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        WorkflowDefinitionLoader.Validate(definition);
        if (definition.Steps.Any(s => !s.Worker.Equals("ldplayer-adb", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Le mode multi-appareil accepte uniquement des étapes ldplayer-adb. Les tâches MCP Python doivent rester dans un workflow séquentiel.");

        var lanes = definition.Steps.GroupBy(s => s.DeviceSerial!, StringComparer.OrdinalIgnoreCase).ToArray();
        if (lanes.Length == 0) throw new InvalidDataException("Aucune instance ADB cible n'est définie.");
        var started = DateTimeOffset.UtcNow;
        var executionId = Guid.NewGuid().ToString("N");
        var deviceContexts = _contexts.CreateForDevices(executionId, lanes.Select(l => l.Key), cancellationToken);
        using var semaphore = new SemaphoreSlim(definition.MaxParallelism, definition.MaxParallelism);
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, DeviceWorkflowRunResult>(StringComparer.OrdinalIgnoreCase);

        var tasks = lanes.Select(async lane =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var laneDefinition = definition with
                {
                    Name = $"{definition.Name} [{lane.Key}]",
                    MaxParallelism = 1,
                    Steps = lane.ToArray()
                };
                var laneProgress = new InlineProgress<(string StepId, string State, int Attempt)>(p =>
                    progress?.Report((lane.Key, p.StepId, p.State)));
                var context = deviceContexts[lane.Key];
                try
                {
                    var run = await _engine.ExecuteAsync(laneDefinition, context, laneProgress, cancellationToken).ConfigureAwait(false);
                    results[lane.Key] = new DeviceWorkflowRunResult(lane.Key, run.State, run.Steps, Context: context);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    context.State = WorkflowExecutionState.Failed;
                    progress?.Report((lane.Key, "*", "failed"));
                    results[lane.Key] = new DeviceWorkflowRunResult(lane.Key, "failed", Array.Empty<WorkflowStepResult>(), ex.Message, context);
                }
            }
            finally { semaphore.Release(); }
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var ordered = lanes.Select(l => results.TryGetValue(l.Key, out var r) ? r :
            new DeviceWorkflowRunResult(l.Key, "failed", Array.Empty<WorkflowStepResult>(), "Aucun résultat retourné.")).ToArray();
        var failed = ordered.Any(x => !x.State.Equals("succeeded", StringComparison.OrdinalIgnoreCase));
        return new MultiDeviceWorkflowRunResult(definition.Name, failed ? "failed" : "succeeded", ordered, started, DateTimeOffset.UtcNow);
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
