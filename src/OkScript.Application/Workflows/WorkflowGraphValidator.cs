using System.Text.Json;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Workflows;

public sealed record WorkflowValidationIssue(string Code, string Message, string? NodeId = null);

/// <summary>Structural validation of a workflow graph, independent from WPF and execution.</summary>
public sealed class WorkflowGraphValidator
{
    public const int MinSchemaVersion = 1;
    public const int MaxSchemaVersion = 2;

    public IReadOnlyList<WorkflowValidationIssue> Validate(WorkflowGraph? graph)
    {
        var issues = new List<WorkflowValidationIssue>();
        if (graph is null)
        {
            issues.Add(new("GRAPH_NULL", "Le graphe est null."));
            return issues;
        }

        if (graph.SchemaVersion is < MinSchemaVersion or > MaxSchemaVersion)
            issues.Add(new("SCHEMA_VERSION", $"Version de schema non supportee : {graph.SchemaVersion}."));
        if (string.IsNullOrWhiteSpace(graph.Id))
            issues.Add(new("GRAPH_ID_EMPTY", "L'identifiant du graphe est obligatoire."));
        if (string.IsNullOrWhiteSpace(graph.Name))
            issues.Add(new("GRAPH_NAME_EMPTY", "Le nom du graphe est obligatoire."));

        var nodes = graph.Nodes ?? [];
        if (nodes.Count == 0)
            issues.Add(new("NO_NODES", "Le graphe doit contenir au moins un noeud."));

        var nodeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodes)
        {
            if (node is null)
            {
                issues.Add(new("NODE_NULL", "Un noeud est null."));
                continue;
            }
            if (string.IsNullOrWhiteSpace(node.Id))
            {
                issues.Add(new("NODE_ID_EMPTY", "Un noeud possede un identifiant vide."));
                continue;
            }
            if (!nodeIds.Add(node.Id.Trim()))
                issues.Add(new("NODE_ID_DUPLICATE", $"Identifiant de noeud duplique : '{node.Id}'.", node.Id));
            if (!WorkflowNodeType.IsKnown(node.Type))
                issues.Add(new("NODE_TYPE_UNKNOWN", $"Type de noeud non supporte : '{node.Type}'.", node.Id));
            if (node.Configuration.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined))
                issues.Add(new("NODE_CONFIGURATION", $"La configuration du noeud '{node.Id}' doit etre un objet JSON.", node.Id));
        }

        var connections = graph.Connections ?? [];
        for (var i = 0; i < connections.Count; i++)
        {
            var connection = connections[i];
            if (connection is null)
            {
                issues.Add(new("CONNECTION_NULL", $"Connexion {i} nulle."));
                continue;
            }
            if (string.IsNullOrWhiteSpace(connection.SourcePort) || string.IsNullOrWhiteSpace(connection.TargetPort))
                issues.Add(new("CONNECTION_PORT_EMPTY", $"Connexion {i} : les ports source et cible sont obligatoires."));
            if (string.IsNullOrWhiteSpace(connection.SourceNodeId) || !nodeIds.Contains(connection.SourceNodeId.Trim()))
                issues.Add(new("CONNECTION_ORPHAN_SOURCE", $"Connexion {i} : noeud source inconnu '{connection.SourceNodeId}'."));
            if (string.IsNullOrWhiteSpace(connection.TargetNodeId) || !nodeIds.Contains(connection.TargetNodeId.Trim()))
                issues.Add(new("CONNECTION_ORPHAN_TARGET", $"Connexion {i} : noeud cible inconnu '{connection.TargetNodeId}'."));
        }

        return issues;
    }

    public void EnsureValid(WorkflowGraph? graph)
    {
        var issues = Validate(graph);
        if (issues.Count > 0)
            throw new InvalidDataException("Graphe de workflow invalide : " + string.Join(" | ", issues.Select(i => $"{i.Code}: {i.Message}")));
    }
}
