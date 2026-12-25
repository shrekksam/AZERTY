using System.Text.Json;
using System.Text.Json.Serialization;

namespace OkScript.Infrastructure;

/// <summary>Projection du record retourné par ok.core.mcp_runner.</summary>
public sealed record McpRunRecord
{
    [JsonPropertyName("run_id")] public string RunId { get; init; } = "";
    [JsonPropertyName("state")] public string State { get; init; } = "unknown";
    [JsonPropertyName("phase")] public string? Phase { get; init; }
    [JsonPropertyName("error")] public string? Error { get; init; }
    [JsonPropertyName("result")] public JsonElement? Result { get; init; }
    [JsonPropertyName("log_path")] public string? LogPath { get; init; }
    [JsonPropertyName("artifact_directory")] public string? ArtifactDirectory { get; init; }
    [JsonPropertyName("created_at")] public double? CreatedAt { get; init; }
    [JsonPropertyName("finished_at")] public double? FinishedAt { get; init; }

    public bool IsTerminal => State is "succeeded" or "failed" or "cancelled";

    public static McpRunRecord FromToolResult(McpToolCallResult result)
    {
        var root = McpResultReader.GetPayload(result);
        var record = root.Deserialize<McpRunRecord>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (record is null || string.IsNullOrWhiteSpace(record.RunId))
            throw new McpProtocolException("La réponse ok-script ne contient pas de run_id valide.");
        return record;
    }
}

/// <summary>Normalise structuredContent et le contenu textuel MCP sans supposer un seul format.</summary>
public static class McpResultReader
{
    public static JsonElement GetPayload(McpToolCallResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.StructuredContent.HasValue && result.StructuredContent.Value.ValueKind == JsonValueKind.Object)
            return result.StructuredContent.Value.Clone();

        foreach (var item in result.Content)
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("text", out var textNode) || textNode.ValueKind != JsonValueKind.String)
                continue;
            var text = textNode.GetString();
            if (string.IsNullOrWhiteSpace(text)) continue;
            try
            {
                using var document = JsonDocument.Parse(text);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                    return document.RootElement.Clone();
            }
            catch (JsonException) { }
        }
        throw new McpProtocolException("La réponse MCP ne contient aucun objet JSON exploitable.");
    }

    public static string ToDisplayText(McpToolCallResult result)
    {
        try { return JsonSerializer.Serialize(GetPayload(result), new JsonSerializerOptions { WriteIndented = true }); }
        catch (McpProtocolException)
        {
            return string.Join(Environment.NewLine, result.Content
                .Where(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("text", out _))
                .Select(x => x.GetProperty("text").GetString())
                .Where(x => !string.IsNullOrWhiteSpace(x)));
        }
    }
}
