namespace OkScript.Application.Vision;

public sealed record OcrAnalysisResult(
    string DeviceSerial,
    string ImagePath,
    string? Text,
    IReadOnlyList<string> Warnings)
{
    public bool HasText => !string.IsNullOrWhiteSpace(Text);
}
