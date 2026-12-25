using System.Text.Json;
using System.Text.Json.Serialization;

namespace OkScript.Infrastructure;

public sealed record McpTool
{
    [JsonPropertyName("name")] public required string Name { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("inputSchema")] public JsonElement? InputSchema { get; init; }
}

public sealed record McpToolCallResult
{
    [JsonPropertyName("content")] public IReadOnlyList<JsonElement> Content { get; init; } = [];
    [JsonPropertyName("isError")] public bool IsError { get; init; }
    [JsonPropertyName("structuredContent")] public JsonElement? StructuredContent { get; init; }
}

public sealed record McpServerInfo
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("version")] public string? Version { get; init; }
}
