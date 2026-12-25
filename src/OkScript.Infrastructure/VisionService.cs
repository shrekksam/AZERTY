using System.Text.Json;
using System.Text.Json.Nodes;
using OkScript.Application.Vision;

namespace OkScript.Infrastructure;

/// <summary>Client des outils vision ajoutés explicitement par l'extension Python optionnelle.</summary>
public sealed class VisionService(McpClient client)
{
    private readonly McpClient _client = client ?? throw new ArgumentNullException(nameof(client));

    public async Task<VisionCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        var result = await _client.CallToolAsync("vision_capabilities", cancellationToken: cancellationToken).ConfigureAwait(false);
        var payload = McpResultReader.GetPayload(result);
        return payload.Deserialize<VisionCapabilities>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new McpProtocolException("vision_capabilities : réponse invalide.");
    }

    public async Task<VisionAnalysisResult> AnalyzeImageAsync(
        string imagePath, bool enableOcr = true, bool enableYolo = false,
        string? modelPath = null, double confidence = 0.25,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !Path.IsPathFullyQualified(imagePath))
            throw new ArgumentException("Le chemin de l'image doit être absolu.", nameof(imagePath));
        if (!File.Exists(imagePath)) throw new FileNotFoundException("Image introuvable.", imagePath);
        if (confidence is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(confidence));
        if (enableYolo && string.IsNullOrWhiteSpace(modelPath))
            throw new ArgumentException("Un chemin de modèle YOLO local est requis.", nameof(modelPath));

        var args = new JsonObject
        {
            ["image_path"] = Path.GetFullPath(imagePath),
            ["enable_ocr"] = enableOcr,
            ["enable_yolo"] = enableYolo,
            ["confidence"] = confidence
        };
        if (!string.IsNullOrWhiteSpace(modelPath)) args["model_path"] = Path.GetFullPath(modelPath);
        var result = await _client.CallToolAsync("analyze_image", args, cancellationToken).ConfigureAwait(false);
        var payload = McpResultReader.GetPayload(result);
        return payload.Deserialize<VisionAnalysisResult>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new McpProtocolException("analyze_image : réponse invalide.");
    }
}
