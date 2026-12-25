namespace OkScript.Application.Vision;

public sealed record VisionAnalysisRequest(
    string DeviceSerial,
    string ImagePath,
    string ModelPath,
    string? TargetClass,
    double ConfidenceThreshold);
