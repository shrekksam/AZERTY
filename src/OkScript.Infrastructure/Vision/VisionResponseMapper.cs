using OkScript.Application.Vision;

namespace OkScript.Infrastructure.Vision;

/// <summary>Validates and maps vision/OCR responses, binding them to the requested device serial.</summary>
public sealed class VisionResponseMapper
{
    public VisionAnalysisResult MapAnalysis(VisionAnalysisResult? response, string deviceSerial, double confidenceThreshold)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
        if (response is null)
            throw new McpProtocolException("analyse_image : reponse vide ou malformee.");
        if (response.Width <= 0 || response.Height <= 0)
            throw new McpProtocolException("analyse_image : dimensions d'image invalides.");
        if (string.IsNullOrWhiteSpace(response.ImagePath))
            throw new McpProtocolException("analyse_image : chemin d'image absent.");
        if (response.Detections is null)
            throw new McpProtocolException("analyse_image : liste de detections absente.");
        foreach (var detection in response.Detections)
        {
            if (detection is null || string.IsNullOrWhiteSpace(detection.Label) ||
                !double.IsFinite(detection.Confidence) || detection.Confidence is < 0 or > 1 ||
                !double.IsFinite(detection.X1) || !double.IsFinite(detection.Y1) ||
                !double.IsFinite(detection.X2) || !double.IsFinite(detection.Y2))
                throw new McpProtocolException("analyse_image : detection malformee dans la reponse MCP.");
        }
        if (response.DeviceSerial is not null && !response.DeviceSerial.Equals(deviceSerial, StringComparison.OrdinalIgnoreCase))
            throw new McpProtocolException(
                $"analyse_image : la reponse cible l'appareil '{response.DeviceSerial}' au lieu de '{deviceSerial}'.");

        return response with
        {
            DeviceSerial = deviceSerial,
            ConfidenceThreshold = confidenceThreshold,
            Detections = response.Detections.ToArray(),
            Warnings = response.Warnings?.ToArray() ?? []
        };
    }

    public OcrAnalysisResult MapOcr(VisionAnalysisResult? response, string deviceSerial, string imagePath)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
        if (response is null)
            throw new McpProtocolException("analyse OCR : reponse vide ou malformee.");
        if (response.DeviceSerial is not null && !response.DeviceSerial.Equals(deviceSerial, StringComparison.OrdinalIgnoreCase))
            throw new McpProtocolException(
                $"analyse OCR : la reponse cible l'appareil '{response.DeviceSerial}' au lieu de '{deviceSerial}'.");
        if (response.Warnings is null)
            throw new McpProtocolException("analyse OCR : avertissements absents.");
        return new OcrAnalysisResult(deviceSerial, imagePath, string.IsNullOrEmpty(response.OcrText) ? null : response.OcrText,
            response.Warnings.ToArray());
    }
}
