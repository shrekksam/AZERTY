using System.Text.Json;

namespace OkScript.Domain.Workflows;

public sealed record WorkflowNode(
    string Id,
    string Type,
    string Name,
    JsonElement Configuration)
{
    public static WorkflowNode Create(string id, string type, string name, object? configuration = null)
    {
        var element = configuration is null
            ? JsonSerializer.SerializeToElement(new Dictionary<string, object?>())
            : configuration is JsonElement json
                ? json.Clone()
                : JsonSerializer.SerializeToElement(configuration);
        return new WorkflowNode(id, type, name, element);
    }
}
