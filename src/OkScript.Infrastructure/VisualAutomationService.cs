using OkScript.Application.Vision;
using OkScript.Infrastructure.LdPlayer;

namespace OkScript.Infrastructure;

public sealed record VisualDeviceRunResult(string DeviceSerial, string State, string ImagePath,
    string? DetectionLabel, double? Confidence, int? TapX, int? TapY, string Detail);

/// <summary>One-shot capture -> local YOLO analysis -> optional explicitly-authorized tap per ADB serial.</summary>
public sealed class VisualAutomationService(AdbBinaryCaptureService capture, VisionService vision, AdbInputService input, AdbDisplayMetricsService? displayMetrics = null)
{
    private readonly AdbBinaryCaptureService _capture = capture ?? throw new ArgumentNullException(nameof(capture));
    private readonly VisionService _vision = vision ?? throw new ArgumentNullException(nameof(vision));
    private readonly AdbInputService _input = input ?? throw new ArgumentNullException(nameof(input));
    private readonly AdbDisplayMetricsService? _displayMetrics = displayMetrics;
    private readonly SemaphoreSlim _visionGate = new(1, 1);

    public async Task<IReadOnlyList<VisualDeviceRunResult>> ExecuteOnceAsync(
        IReadOnlyList<string> serials, string modelPath, string targetLabel, double minimumConfidence,
        bool allowTap, int maxParallelism = 2, IProgress<VisualDeviceRunResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serials);
        if (serials.Count == 0) throw new ArgumentException("Au moins un serial ADB est requis.", nameof(serials));
        if (serials.Any(string.IsNullOrWhiteSpace) || serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serials.Count)
            throw new ArgumentException("Les serials ADB doivent être non vides et uniques.", nameof(serials));
        if (string.IsNullOrWhiteSpace(modelPath) || !Path.IsPathFullyQualified(modelPath) || !File.Exists(modelPath))
            throw new FileNotFoundException("Le modèle YOLO local est introuvable.", modelPath);
        if (string.IsNullOrWhiteSpace(targetLabel)) throw new ArgumentException("Le libellé YOLO cible est requis.", nameof(targetLabel));
        if (minimumConfidence is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(minimumConfidence));
        if (maxParallelism is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(maxParallelism));

        using var gate = new SemaphoreSlim(maxParallelism, maxParallelism);
        var tasks = serials.Select(async serial =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var image = await _capture.CaptureAsync(serial, cancellationToken).ConfigureAwait(false);
                VisionAnalysisResult analysis;
                await _visionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    analysis = await _vision.AnalyzeImageAsync(image, enableOcr: false, enableYolo: true,
                        modelPath: modelPath, confidence: minimumConfidence, cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                finally { _visionGate.Release(); }
                if (!VisualActionPlanner.TryCreateTap(analysis, targetLabel, minimumConfidence, out var tap))
                {
                    var noMatch = new VisualDeviceRunResult(serial, "no-match", image, null, null, null, null,
                        $"Aucune détection '{targetLabel}' avec confiance >= {minimumConfidence:P0}.");
                    progress?.Report(noMatch); return noMatch;
                }
                if (!allowTap)
                {
                    var preview = new VisualDeviceRunResult(serial, "preview", image, tap!.Label, tap.Confidence, tap.X, tap.Y,
                        "Détection trouvée ; action désactivée (mode aperçu).");
                    progress?.Report(preview); return preview;
                }
                var coordinates = tap!;
                if (_displayMetrics is not null)
                {
                    var display = await _displayMetrics.GetAsync(serial, cancellationToken).ConfigureAwait(false);
                    var mapped = VisualCoordinateMapper.Map(coordinates.X, coordinates.Y, analysis.Width, analysis.Height, display.Width, display.Height);
                    coordinates = coordinates with { X = mapped.X, Y = mapped.Y };
                }
                var command = await _input.TapAsync(serial, coordinates.X, coordinates.Y, cancellationToken).ConfigureAwait(false);
                var result = new VisualDeviceRunResult(serial, command.Success ? "tapped" : "failed", image, coordinates.Label,
                    coordinates.Confidence, coordinates.X, coordinates.Y, command.Success ? "Tap ADB envoyé." : command.StandardError);
                progress?.Report(result); return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                var failed = new VisualDeviceRunResult(serial, "failed", "", null, null, null, null, ex.Message);
                progress?.Report(failed); return failed;
            }
            finally { gate.Release(); }
        }).ToArray();
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }
}
