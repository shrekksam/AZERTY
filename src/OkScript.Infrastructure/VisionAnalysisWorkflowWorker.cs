using OkScript.Application.Vision;
using OkScript.Application.Workflows;

namespace OkScript.Infrastructure;

/// <summary>Analyse une image locale via les outils vision optionnels exposés par le runtime Python.</summary>
public sealed class VisionAnalysisWorkflowWorker(VisionService vision, bool enableOcr = true,
    bool enableYolo = false, string? modelPath = null) : IWorkflowWorker
{
    private readonly VisionService _vision = vision ?? throw new ArgumentNullException(nameof(vision));
    public string Name => "vision-analyze";

    public async Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(step.File);
        var result = await _vision.AnalyzeImageAsync(path, enableOcr, enableYolo, modelPath,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var hasOutput = !string.IsNullOrWhiteSpace(result.OcrText) || result.Detections.Count > 0;
        var warning = string.Join(" | ", result.Warnings);
        return new WorkerExecutionResult(true, null,
            hasOutput ? (warning.Length == 0 ? null : warning) : "Analyse exécutée sans texte OCR ni détection.");
    }
}
