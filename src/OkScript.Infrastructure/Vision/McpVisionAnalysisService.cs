using OkScript.Application.Vision;

namespace OkScript.Infrastructure.Vision;

/// <summary>
/// Adapter from the local MCP vision tools to IVisionAnalysisService. It validates inputs,
/// binds observations to one device serial, applies timeouts and never sends input events.
/// </summary>
public sealed class McpVisionAnalysisService : IVisionAnalysisService
{
    public delegate Task<VisionAnalysisResult> RawAnalyze(
        string imagePath, bool enableOcr, bool enableYolo,
        string? modelPath, double confidence, CancellationToken cancellationToken);

    private readonly RawAnalyze _analyze;
    private readonly VisionTimeoutPolicy _timeouts;
    private readonly VisionResponseMapper _mapper;

    public McpVisionAnalysisService(
        VisionService vision,
        VisionTimeoutPolicy? timeouts = null,
        VisionResponseMapper? mapper = null)
        : this(vision is null ? throw new ArgumentNullException(nameof(vision)) : vision.AnalyzeImageAsync, timeouts, mapper)
    {
    }

    public McpVisionAnalysisService(
        RawAnalyze analyze,
        VisionTimeoutPolicy? timeouts = null,
        VisionResponseMapper? mapper = null)
    {
        _analyze = analyze ?? throw new ArgumentNullException(nameof(analyze));
        _timeouts = timeouts ?? VisionTimeoutPolicy.Default;
        _timeouts.Validate();
        _mapper = mapper ?? new VisionResponseMapper();
    }

    public Task<VisionAnalysisResult> AnalyzeAsync(
        VisionAnalysisRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateSerial(request.DeviceSerial);
        ValidateImage(request.ImagePath);
        ValidateModel(request.ModelPath);
        if (!double.IsFinite(request.ConfidenceThreshold) || request.ConfidenceThreshold is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(request), "Le seuil de confiance doit etre compris entre 0 et 1.");
        cancellationToken.ThrowIfCancellationRequested();

        var imagePath = Path.GetFullPath(request.ImagePath);
        var modelPath = Path.GetFullPath(request.ModelPath);
        return AnalyzeCoreAsync(request, imagePath, modelPath, cancellationToken);
    }

    private async Task<VisionAnalysisResult> AnalyzeCoreAsync(
        VisionAnalysisRequest request, string imagePath, string modelPath, CancellationToken cancellationToken)
    {
        var raw = await _timeouts.ExecuteAsync(
            _timeouts.VisionTimeout,
            "Analyse vision YOLO",
            ct => _analyze(imagePath, enableOcr: false, enableYolo: true, modelPath, request.ConfidenceThreshold, ct),
            cancellationToken).ConfigureAwait(false);
        return _mapper.MapAnalysis(raw, request.DeviceSerial.Trim(), request.ConfidenceThreshold);
    }

    public async Task<OcrAnalysisResult> AnalyzeOcrAsync(
        OcrAnalysisRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateSerial(request.DeviceSerial);
        ValidateImage(request.ImagePath);
        cancellationToken.ThrowIfCancellationRequested();

        var imagePath = Path.GetFullPath(request.ImagePath);
        var raw = await _timeouts.ExecuteAsync(
            _timeouts.OcrTimeout,
            "Analyse OCR",
            ct => _analyze(imagePath, enableOcr: true, enableYolo: false, null, 0.25, ct),
            cancellationToken).ConfigureAwait(false);
        return _mapper.MapOcr(raw, request.DeviceSerial.Trim(), imagePath);
    }

    private static void ValidateSerial(string deviceSerial)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
    }

    private static void ValidateImage(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !Path.IsPathFullyQualified(imagePath))
            throw new ArgumentException("Le chemin d'image doit etre absolu.", nameof(imagePath));
        if (!File.Exists(imagePath))
            throw new FileNotFoundException("Image introuvable.", imagePath);
    }

    private static void ValidateModel(string modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath))
            throw new ArgumentException("Le modele YOLO local est obligatoire.", nameof(modelPath));
        if (!Path.IsPathFullyQualified(modelPath))
            throw new ArgumentException("Le chemin du modele YOLO doit etre absolu.", nameof(modelPath));
        if (!File.Exists(modelPath))
            throw new FileNotFoundException("Modele YOLO introuvable.", modelPath);
    }
}
