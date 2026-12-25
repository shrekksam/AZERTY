namespace OkScript.Application.Vision;

public sealed record VisionCapabilities(
    bool OpenCvAvailable, bool OcrAvailable, bool YoloAvailable,
    string? OpenCvVersion, string? YoloVersion, string? OcrEngine,
    IReadOnlyList<string> SupportedImageExtensions);

public sealed record VisionDetection(
    string Label, double Confidence, double X1, double Y1, double X2, double Y2);

public sealed record VisionAnalysisResult(
    string ImagePath, int Width, int Height, string? OcrText,
    IReadOnlyList<VisionDetection> Detections, IReadOnlyList<string> Warnings,
    string? DeviceSerial = null, double? ConfidenceThreshold = null);
