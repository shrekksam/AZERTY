namespace OkScript.Application.Vision;

/// <summary>
/// Vision observation service. It returns observations bound to a device serial and
/// never triggers a tactile action by itself.
/// </summary>
public interface IVisionAnalysisService
{
    Task<VisionAnalysisResult> AnalyzeAsync(
        VisionAnalysisRequest request,
        CancellationToken cancellationToken);

    Task<OcrAnalysisResult> AnalyzeOcrAsync(
        OcrAnalysisRequest request,
        CancellationToken cancellationToken);
}
