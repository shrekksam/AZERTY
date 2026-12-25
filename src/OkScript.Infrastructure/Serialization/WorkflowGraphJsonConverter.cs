using System.Text.Json;
using System.Text.Json.Serialization;
using OkScript.Application.Compilation;
using OkScript.Domain.Workflows;

namespace OkScript.Infrastructure.Serialization;

/// <summary>Serializes WorkflowGraph as schema v2 and reads schema v2 graphs or legacy v1.6 workflows.</summary>
public sealed class WorkflowGraphJsonConverter : JsonConverter<WorkflowGraph>
{
    public static JsonSerializerOptions CreateOptions() => new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new WorkflowGraphJsonConverter() }
    };

    public override WorkflowGraph Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return WorkflowSchemaMigrator.Migrate(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, WorkflowGraph value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", value.SchemaVersion < WorkflowSchemaMigrator.CurrentSchemaVersion
            ? WorkflowSchemaMigrator.CurrentSchemaVersion
            : value.SchemaVersion);
        writer.WriteString("id", value.Id);
        writer.WriteString("name", value.Name);

        if (value.Metadata is { } metadata)
        {
            writer.WritePropertyName("metadata");
            writer.WriteStartObject();
            if (metadata.Description is not null) writer.WriteString("description", metadata.Description);
            if (metadata.Author is not null) writer.WriteString("author", metadata.Author);
            if (metadata.CreatedAt is not null) writer.WriteString("createdAt", metadata.CreatedAt);
            if (metadata.UpdatedAt is not null) writer.WriteString("updatedAt", metadata.UpdatedAt);
            writer.WriteNumber("maxParallelism", metadata.MaxParallelism);
            writer.WriteEndObject();
        }

        writer.WritePropertyName("nodes");
        writer.WriteStartArray();
        foreach (var node in value.Nodes)
        {
            writer.WriteStartObject();
            writer.WriteString("id", node.Id);
            writer.WriteString("type", node.Type);
            writer.WriteString("name", node.Name);
            writer.WritePropertyName("configuration");
            if (node.Configuration.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
            }
            else
            {
                node.Configuration.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        writer.WritePropertyName("connections");
        writer.WriteStartArray();
        foreach (var connection in value.Connections)
        {
            writer.WriteStartObject();
            writer.WriteString("sourceNodeId", connection.SourceNodeId);
            writer.WriteString("sourcePort", connection.SourcePort);
            writer.WriteString("targetNodeId", connection.TargetNodeId);
            writer.WriteString("targetPort", connection.TargetPort);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
