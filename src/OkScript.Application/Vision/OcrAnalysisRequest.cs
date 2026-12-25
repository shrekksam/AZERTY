namespace OkScript.Application.Vision;

public sealed record OcrAnalysisRequest(
    string DeviceSerial,
    string ImagePath);
