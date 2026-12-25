using System.Text.Json;
using OkScript.Application.Conditions;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Compilation;

/// <summary>Migrates legacy v1.6 workflow documents and schema-1 graphs to schema 2.</summary>
public static class WorkflowSchemaMigrator
{
    public const int CurrentSchemaVersion = 2;

    private static readonly JsonSerializerOptions DefinitionOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static WorkflowGraph Migrate(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Document JSON vide.");
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        return Migrate(document.RootElement);
    }

    public static WorkflowGraph Migrate(JsonElement document)
    {
        if (document.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Un workflow JSON doit etre un objet.");

        if (TryGetProperty(document, out _, "nodes") || TryGetProperty(document, out _, "schemaVersion"))
            return ReadGraph(document);

        if (TryGetProperty(document, out _, "steps"))
        {
            var definition = JsonSerializer.Deserialize<WorkflowDefinition>(document.GetRawText(), DefinitionOptions)
                ?? throw new InvalidDataException("Definition de workflow v1.6 vide.");
            WorkflowDefinitionLoader.Validate(definition);
            return FromDefinition(definition);
        }

        throw new InvalidDataException("Document JSON non reconnu : ni workflow v1.6 ('steps') ni graphe ('nodes').");
    }

    public static WorkflowGraph FromDefinition(WorkflowDefinition definition, string? graphId = null)
    {
        WorkflowDefinitionLoader.Validate(definition);
        var id = string.IsNullOrWhiteSpace(graphId) ? ToSlug(definition.Name) : graphId!.Trim();
        var nodes = new List<WorkflowNode>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddNode(WorkflowNode node)
        {
            if (!usedIds.Add(node.Id))
                throw new InvalidDataException($"Identifiant de noeud deja utilise lors de la migration : '{node.Id}'.");
            nodes.Add(node);
        }

        AddNode(WorkflowNode.Create("start", WorkflowNodeType.Start, "start"));
        foreach (var step in definition.Steps)
        {
            AddNode(new WorkflowNode(
                step.Id,
                step.Worker.Trim().ToLowerInvariant(),
                step.Id,
                JsonSerializer.SerializeToElement(step, DefinitionOptions)));
        }
        AddNode(WorkflowNode.Create("end", WorkflowNodeType.End, "end"));

        var connections = new List<WorkflowConnection>();
        for (var i = 0; i < nodes.Count - 1; i++)
            connections.Add(new WorkflowConnection(nodes[i].Id, WorkflowPort.Out, nodes[i + 1].Id, WorkflowPort.In));

        return new WorkflowGraph(CurrentSchemaVersion, id, definition.Name, nodes, connections)
        {
            Metadata = new WorkflowGraphMetadata(definition.Description, MaxParallelism: definition.MaxParallelism)
        };
    }

    public static WorkflowGraph ToSchema2(WorkflowGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return graph.SchemaVersion == CurrentSchemaVersion ? graph : graph with { SchemaVersion = CurrentSchemaVersion };
    }

    private static WorkflowGraph ReadGraph(JsonElement document)
    {
        var version = ConditionDefinitionReader.GetInt(document, "schemaVersion") ?? 1;
        if (version is < 1 or > CurrentSchemaVersion)
            throw new NotSupportedException($"Version de schema de workflow non supportee : {version}.");

        var name = ConditionDefinitionReader.GetString(document, "name")
            ?? throw new InvalidDataException("Le graphe doit avoir un nom.");
        var id = ConditionDefinitionReader.GetString(document, "id");
        if (string.IsNullOrWhiteSpace(id)) id = ToSlug(name);

        if (!TryGetProperty(document, out var nodesElement, "nodes") || nodesElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Le graphe doit contenir un tableau 'nodes'.");

        var nodes = new List<WorkflowNode>();
        foreach (var nodeElement in nodesElement.EnumerateArray())
        {
            if (nodeElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Chaque noeud doit etre un objet JSON.");
            var nodeId = ConditionDefinitionReader.GetString(nodeElement, "id") ?? string.Empty;
            var nodeType = ConditionDefinitionReader.GetString(nodeElement, "type") ?? string.Empty;
            var nodeName = ConditionDefinitionReader.GetString(nodeElement, "name") ?? nodeId;
            JsonElement configuration;
            if (TryGetProperty(nodeElement, out var configElement, "configuration") ||
                TryGetProperty(nodeElement, out configElement, "config"))
            {
                configuration = configElement.Clone();
            }
            else
            {
                configuration = JsonSerializer.SerializeToElement(new Dictionary<string, object?>());
            }
            nodes.Add(new WorkflowNode(nodeId, nodeType, nodeName, configuration));
        }

        var connections = new List<WorkflowConnection>();
        if (TryGetProperty(document, out var connectionsElement, "connections"))
        {
            if (connectionsElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Le champ 'connections' doit etre un tableau.");
            foreach (var connectionElement in connectionsElement.EnumerateArray())
            {
                if (connectionElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Chaque connexion doit etre un objet JSON.");
                connections.Add(new WorkflowConnection(
                    ConditionDefinitionReader.GetString(connectionElement, "sourceNodeId") ?? string.Empty,
                    ConditionDefinitionReader.GetString(connectionElement, "sourcePort") ?? string.Empty,
                    ConditionDefinitionReader.GetString(connectionElement, "targetNodeId") ?? string.Empty,
                    ConditionDefinitionReader.GetString(connectionElement, "targetPort") ?? string.Empty));
            }
        }

        WorkflowGraphMetadata? metadata = null;
        if (TryGetProperty(document, out var metadataElement, "metadata") && metadataElement.ValueKind == JsonValueKind.Object)
        {
            metadata = new WorkflowGraphMetadata(
                ConditionDefinitionReader.GetString(metadataElement, "description"),
                ConditionDefinitionReader.GetString(metadataElement, "author"),
                ConditionDefinitionReader.GetString(metadataElement, "createdAt"),
                ConditionDefinitionReader.GetString(metadataElement, "updatedAt"),
                ConditionDefinitionReader.GetInt(metadataElement, "maxParallelism") ?? 1);
        }

        return new WorkflowGraph(version, id!.Trim(), name.Trim(), nodes, connections) { Metadata = metadata };
    }

    private static bool TryGetProperty(JsonElement element, out JsonElement value, params string[] names) =>
        ConditionDefinitionReader.TryGetProperty(element, out value, names);

    private static string ToSlug(string value)
    {
        var chars = value.Trim().Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Length == 0 ? "workflow" : slug;
    }
}
