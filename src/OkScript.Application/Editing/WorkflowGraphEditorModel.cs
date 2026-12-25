using System.Text.Json;
using System.Text.Json.Nodes;
using OkScript.Application.Compilation;
using OkScript.Application.Execution;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Editing;

public sealed record GraphEditorNode(
    string Id,
    string Type,
    string Name,
    double X,
    double Y,
    string ConfigurationJson,
    string State = "idle");

public sealed record GraphEditorConnection(
    string SourceNodeId,
    string SourcePort,
    string TargetNodeId,
    string TargetPort);

/// <summary>
/// UI-independent graph editor state: nodes, connections, positions, JSON save/load,
/// validation and execution state coloring. WPF view models and controls bind to it.
/// </summary>
public sealed class WorkflowGraphEditorModel
{
    private readonly List<GraphEditorNode> _nodes = [];
    private readonly List<GraphEditorConnection> _connections = [];

    public IReadOnlyList<GraphEditorNode> Nodes => _nodes;
    public IReadOnlyList<GraphEditorConnection> Connections => _connections;
    public string WorkflowId { get; set; } = "workflow";
    public string WorkflowName { get; set; } = "Nouveau workflow";
    public string Description { get; set; } = string.Empty;
    public int MaxParallelism { get; set; } = 1;

    public GraphEditorNode AddNode(
        string type,
        double x = 60,
        double y = 60,
        string? id = null,
        string? name = null,
        string? configurationJson = null)
    {
        if (string.IsNullOrWhiteSpace(type) || !WorkflowNodeType.IsKnown(type))
            throw new ArgumentException($"Type de noeud non supporte : '{type}'.", nameof(type));
        var canonical = WorkflowNodeType.All.First(t => t.Equals(type.Trim(), StringComparison.OrdinalIgnoreCase));
        var nodeId = string.IsNullOrWhiteSpace(id) ? GenerateId(canonical) : id!.Trim();
        if (_nodes.Any(n => n.Id.Equals(nodeId, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"Identifiant de noeud duplique : '{nodeId}'.");
        var config = configurationJson ?? DefaultConfigurationJson(canonical);
        _ = JsonNode.Parse(config) as JsonObject ?? throw new InvalidDataException("La configuration doit etre un objet JSON.");
        var node = new GraphEditorNode(nodeId, canonical, string.IsNullOrWhiteSpace(name) ? nodeId : name!.Trim(),
            Round(x), Round(y), config, "idle");
        _nodes.Add(node);
        return node;
    }

    public bool RemoveNode(string nodeId)
    {
        var index = _nodes.FindIndex(n => n.Id.Equals(nodeId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;
        _nodes.RemoveAt(index);
        _connections.RemoveAll(c =>
            c.SourceNodeId.Equals(nodeId, StringComparison.OrdinalIgnoreCase) ||
            c.TargetNodeId.Equals(nodeId, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    public GraphEditorNode UpdateNode(
        string nodeId,
        string? name = null,
        double? x = null,
        double? y = null,
        string? configurationJson = null,
        string? state = null)
    {
        var index = _nodes.FindIndex(n => n.Id.Equals(nodeId, StringComparison.OrdinalIgnoreCase));
        if (index < 0) throw new KeyNotFoundException($"Noeud introuvable : '{nodeId}'.");
        var current = _nodes[index];
        if (configurationJson is not null)
        {
            try
            {
                if (JsonNode.Parse(configurationJson) is not JsonObject)
                    throw new InvalidDataException("La configuration doit etre un objet JSON.");
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("Configuration JSON invalide : " + ex.Message, ex);
            }
        }
        var updated = current with
        {
            Name = name is null ? current.Name : (string.IsNullOrWhiteSpace(name) ? current.Id : name.Trim()),
            X = x is null ? current.X : Round(x.Value),
            Y = y is null ? current.Y : Round(y.Value),
            ConfigurationJson = configurationJson ?? current.ConfigurationJson,
            State = state ?? current.State
        };
        _nodes[index] = updated;
        return updated;
    }

    public void MoveNode(string nodeId, double x, double y) => UpdateNode(nodeId, x: x, y: y);

    public GraphEditorConnection Connect(string sourceNodeId, string sourcePort, string targetNodeId, string targetPort)
    {
        var source = FindNode(sourceNodeId);
        var target = FindNode(targetNodeId);
        if (string.IsNullOrWhiteSpace(sourcePort)) throw new ArgumentException("Port source obligatoire.", nameof(sourcePort));
        if (string.IsNullOrWhiteSpace(targetPort)) throw new ArgumentException("Port cible obligatoire.", nameof(targetPort));
        var port = sourcePort.Trim().ToLowerInvariant();
        var input = targetPort.Trim().ToLowerInvariant();
        if (_connections.Any(c =>
                c.SourceNodeId.Equals(source.Id, StringComparison.OrdinalIgnoreCase) &&
                c.SourcePort.Equals(port, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"Le port '{sourcePort}' du noeud '{source.Id}' est deja connecte.");
        if (_connections.Any(c => c == new GraphEditorConnection(source.Id, port, target.Id, input)))
            throw new InvalidDataException("Connexion deja existante.");
        var connection = new GraphEditorConnection(source.Id, port, target.Id, input);
        _connections.Add(connection);
        return connection;
    }

    public bool Disconnect(GraphEditorConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return _connections.RemoveAll(c => c == connection) > 0;
    }

    public int DisconnectPort(string sourceNodeId, string sourcePort) =>
        _connections.RemoveAll(c =>
            c.SourceNodeId.Equals(sourceNodeId, StringComparison.OrdinalIgnoreCase) &&
            c.SourcePort.Equals(sourcePort, StringComparison.OrdinalIgnoreCase));

    public void Clear()
    {
        _nodes.Clear();
        _connections.Clear();
    }

    public void Reset() => Clear();

    public void SetState(string nodeId, string state) =>
        UpdateNode(nodeId, state: string.IsNullOrWhiteSpace(state) ? "idle" : state.Trim().ToLowerInvariant());

    public void ResetStates()
    {
        for (var i = 0; i < _nodes.Count; i++)
            _nodes[i] = _nodes[i] with { State = "idle" };
    }

    /// <summary>Colors nodes from a control-flow execution result.</summary>
    public void ApplyExecutionResult(WorkflowExecutionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ResetStates();
        if (string.IsNullOrWhiteSpace(result.LastNodeId)) return;
        if (!_nodes.Any(n => n.Id.Equals(result.LastNodeId, StringComparison.OrdinalIgnoreCase))) return;
        var state = result.Success ? "succeeded" : result.ErrorCode == "PORT_NOT_CONNECTED" ? "error" : "failed";
        SetState(result.LastNodeId, state);
    }

    public WorkflowGraph BuildGraph()
    {
        var nodes = new List<WorkflowNode>(_nodes.Count);
        foreach (var node in _nodes)
        {
            var config = JsonNode.Parse(node.ConfigurationJson) as JsonObject ?? [];
            config["position"] = new JsonObject { ["x"] = node.X, ["y"] = node.Y };
            var element = JsonSerializer.SerializeToElement(config);
            nodes.Add(new WorkflowNode(node.Id, node.Type, node.Name, element));
        }
        var connections = _connections
            .Select(c => new WorkflowConnection(c.SourceNodeId, c.SourcePort, c.TargetNodeId, c.TargetPort))
            .ToArray();
        return new WorkflowGraph(WorkflowSchemaMigrator.CurrentSchemaVersion, WorkflowId, WorkflowName, nodes, connections)
        {
            Metadata = new WorkflowGraphMetadata(Description, MaxParallelism: MaxParallelism)
        };
    }

    public async Task<IReadOnlyList<WorkflowValidationIssue>> ValidateAsync(CancellationToken cancellationToken = default)
    {
        var result = await new GraphCompiler().CompileAsync(BuildGraph(), cancellationToken).ConfigureAwait(false);
        return result.Issues;
    }

    public string ToJson() => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["schemaVersion"] = WorkflowSchemaMigrator.CurrentSchemaVersion,
        ["id"] = WorkflowId,
        ["name"] = WorkflowName,
        ["metadata"] = new Dictionary<string, object?>
        {
            ["description"] = Description,
            ["maxParallelism"] = MaxParallelism
        },
        ["nodes"] = _nodes.Select(n => new Dictionary<string, object?>
        {
            ["id"] = n.Id,
            ["type"] = n.Type,
            ["name"] = n.Name,
            ["configuration"] = BuildNodeConfiguration(n)
        }).ToArray(),
        ["connections"] = _connections.Select(c => new Dictionary<string, object?>
        {
            ["sourceNodeId"] = c.SourceNodeId,
            ["sourcePort"] = c.SourcePort,
            ["targetNodeId"] = c.TargetNodeId,
            ["targetPort"] = c.TargetPort
        }).ToArray()
    }, new JsonSerializerOptions { WriteIndented = true });

    public void LoadFromJson(string json)
    {
        var graph = WorkflowSchemaMigrator.Migrate(json);
        Clear();
        WorkflowId = graph.Id;
        WorkflowName = graph.Name;
        Description = graph.Metadata?.Description ?? string.Empty;
        MaxParallelism = graph.Metadata?.MaxParallelism ?? 1;
        var index = 0;
        foreach (var node in graph.Nodes)
        {
            var config = node.Configuration;
            var jsonText = config.ValueKind == JsonValueKind.Object ? config.GetRawText() : "{}";
            double x = 60 + (index % 4) * 240;
            double y = 60 + (index / 4) * 160;
            if (config.ValueKind == JsonValueKind.Object && config.TryGetProperty("position", out var position) &&
                position.ValueKind == JsonValueKind.Object &&
                position.TryGetProperty("x", out var px) && px.TryGetDouble(out var parsedX) &&
                position.TryGetProperty("y", out var py) && py.TryGetDouble(out var parsedY))
            {
                x = parsedX;
                y = parsedY;
            }
            _nodes.Add(new GraphEditorNode(node.Id, node.Type, node.Name, Round(x), Round(y), jsonText, "idle"));
            index++;
        }
        foreach (var connection in graph.Connections)
            _connections.Add(new GraphEditorConnection(connection.SourceNodeId, connection.SourcePort,
                connection.TargetNodeId, connection.TargetPort));
    }

    public static string DefaultConfigurationJson(string type) => type.ToLowerInvariant() switch
    {
        WorkflowNodeType.AdbAction => """{"device_serial":"*","action":"tap","x":100,"y":100,"timeout_seconds":30,"retries":0}""",
        WorkflowNodeType.OkScriptTask => """{"file":"","timeout_seconds":300,"retries":0}""",
        WorkflowNodeType.VisionAnalyze => """{"file":"","timeout_seconds":120,"retries":0}""",
        WorkflowNodeType.If => """{"condition":{"evaluator_type":"variable","left":{"kind":"variable","name":"flag"}}}""",
        WorkflowNodeType.Verify => """{"condition":{"evaluator_type":"variable","left":{"kind":"variable","name":"flag"}}}""",
        WorkflowNodeType.Loop => """{"max_iterations":3,"index_variable":"i"}""",
        WorkflowNodeType.Wait => """{"duration_ms":1000}""",
        _ => "{}"
    };

    public static IReadOnlyList<string> OutputPortsFor(string type) => type.ToLowerInvariant() switch
    {
        WorkflowNodeType.Start => [WorkflowPort.Out],
        WorkflowNodeType.If => [WorkflowPort.True, WorkflowPort.False],
        WorkflowNodeType.Loop => [WorkflowPort.Body, WorkflowPort.Done],
        WorkflowNodeType.Wait => [WorkflowPort.Out],
        WorkflowNodeType.Verify => [WorkflowPort.Out, WorkflowPort.Error],
        WorkflowNodeType.End => [],
        _ => [WorkflowPort.Out]
    };

    private JsonElement BuildNodeConfiguration(GraphEditorNode node)
    {
        var config = JsonNode.Parse(node.ConfigurationJson) as JsonObject ?? [];
        config["position"] = new JsonObject { ["x"] = node.X, ["y"] = node.Y };
        return JsonSerializer.SerializeToElement(config);
    }

    private GraphEditorNode FindNode(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Identifiant de noeud obligatoire.", nameof(id));
        return _nodes.FirstOrDefault(n => n.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Noeud introuvable : '{id}'.");
    }

    private string GenerateId(string type)
    {
        var prefix = type switch
        {
            WorkflowNodeType.Start => "start",
            WorkflowNodeType.End => "end",
            WorkflowNodeType.AdbAction => "adb",
            WorkflowNodeType.OkScriptTask => "task",
            WorkflowNodeType.VisionAnalyze => "vision",
            _ => type
        };
        var number = 1;
        while (number < 10_000)
        {
            var candidate = $"{prefix}_{number}";
            if (_nodes.All(n => !n.Id.Equals(candidate, StringComparison.OrdinalIgnoreCase))) return candidate;
            number++;
        }
        return $"{prefix}_{Guid.NewGuid():N}";
    }

    private static double Round(double value) => Math.Round(value, 1);
}
