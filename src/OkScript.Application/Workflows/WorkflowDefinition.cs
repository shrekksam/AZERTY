using System.Text.Json.Serialization;

namespace OkScript.Application.Workflows;

public sealed record WorkflowDefinition
{
    [JsonPropertyName("name")] public required string Name { get; init; }
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("max_parallelism")] public int MaxParallelism { get; init; } = 1;
    [JsonPropertyName("steps")] public required IReadOnlyList<WorkflowStep> Steps { get; init; }
}

public sealed record WorkflowStep
{
    [JsonPropertyName("id")] public required string Id { get; init; }
    [JsonPropertyName("worker")] public string Worker { get; init; } = "okscript-task";
    [JsonPropertyName("file")] public string File { get; set; } = string.Empty;
    [JsonPropertyName("timeout_seconds")] public int TimeoutSeconds { get; init; } = 900;
    [JsonPropertyName("retries")] public int Retries { get; init; }
    [JsonPropertyName("continue_on_error")] public bool ContinueOnError { get; init; }
    [JsonPropertyName("device_serial")] public string? DeviceSerial { get; init; }
    [JsonPropertyName("action")] public string? Action { get; init; }
    [JsonPropertyName("x")] public int? X { get; init; }
    [JsonPropertyName("y")] public int? Y { get; init; }
    [JsonPropertyName("x2")] public int? X2 { get; init; }
    [JsonPropertyName("y2")] public int? Y2 { get; init; }
    [JsonPropertyName("duration_ms")] public int DurationMs { get; init; } = 300;
    [JsonPropertyName("key_code")] public int? KeyCode { get; init; }
}

public sealed record WorkflowStepResult(
    string StepId, string State, int Attempts, string? Error = null, string? RunId = null);

public sealed record WorkflowRunResult(
    string WorkflowName, string State, IReadOnlyList<WorkflowStepResult> Steps,
    DateTimeOffset StartedAt, DateTimeOffset FinishedAt);
