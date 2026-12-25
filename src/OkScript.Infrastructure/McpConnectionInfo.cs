using System.Text.Json.Serialization;

namespace OkScript.Infrastructure;

public sealed record McpConnectionInfo
{
    [JsonPropertyName("url")]
    public required string Url { get; init; }

    [JsonPropertyName("token")]
    public required string Token { get; init; }

    [JsonPropertyName("pid")]
    public int ProcessId { get; init; }

    [JsonPropertyName("process_start_time")]
    public double ProcessStartTime { get; init; }

    [JsonPropertyName("project_directory")]
    public required string ProjectDirectory { get; init; }
}
