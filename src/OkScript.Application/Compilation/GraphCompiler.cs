using System.Text.Json;
using OkScript.Application.Conditions;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Compilation;

/// <summary>
/// Compiles a workflow graph to the shared executable graph model. Rejects unknown
/// references, invalid connections, unsupported types, uncontrolled cycles and unbounded loops.
/// </summary>
public sealed class GraphCompiler : IWorkflowGraphCompiler
{
    private static readonly string[] ActionTypes =
    [
        WorkflowNodeType.AdbAction, WorkflowNodeType.OkScriptTask, WorkflowNodeType.VisionAnalyze
    ];

    private readonly WorkflowGraphValidator _validator = new();
    private readonly WorkflowCompatibilityValidator _compatibility = new();

    public Task<GraphCompilationResult> CompileAsync(WorkflowGraph graph, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (graph is null)
            return Task.FromResult(GraphCompilationResult.Failed([new WorkflowValidationIssue("GRAPH_NULL", "Le graphe est null.")]));

        var issues = _validator.Validate(graph).ToList();
        if (issues.Count > 0)
            return Task.FromResult(GraphCompilationResult.Failed(issues));

        if (graph.SchemaVersion is not (1 or WorkflowSchemaMigrator.CurrentSchemaVersion))
        {
            issues.Add(new("SCHEMA_VERSION_UNSUPPORTED", $"Version de schema non supportee : {graph.SchemaVersion}."));
            return Task.FromResult(GraphCompilationResult.Failed(issues));
        }

        issues.AddRange(_compatibility.Validate(graph));

        var nodesById = graph.Nodes.ToDictionary(n => n.Id.Trim(), StringComparer.OrdinalIgnoreCase);
        var connections = graph.Connections;

        // Connection duplicates and configuration checks.
        var connectionKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outgoingPorts = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var connection in connections)
        {
            var sourceId = connection.SourceNodeId.Trim();
            var sourcePort = connection.SourcePort.Trim();
            if (!connectionKeys.Add($"{sourceId}\u0001{sourcePort}"))
                issues.Add(new("CONNECTION_DUPLICATE", $"Plusieurs connexions sortent de '{sourceId}' par le port '{sourcePort}'.", sourceId));
            if (!outgoingPorts.TryGetValue(sourceId, out var ports))
                outgoingPorts[sourceId] = ports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ports.Add(sourcePort);
        }

        foreach (var node in graph.Nodes)
        {
            var type = node.Type.Trim().ToLowerInvariant();
            var config = node.Configuration;
            if (config.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined))
                continue;

            switch (type)
            {
                case WorkflowNodeType.Loop:
                {
                    var maxIterations = ConditionDefinitionReader.GetInt(config, "max_iterations", "maxIterations", "iterations", "count");
                    if (maxIterations is null or < 1)
                        issues.Add(new("LOOP_UNBOUNDED", $"Noeud LOOP '{node.Id}' : max_iterations positif obligatoire.", node.Id));
                    break;
                }
                case WorkflowNodeType.If:
                case WorkflowNodeType.Verify:
                {
                    try
                    {
                        if (ConditionDefinitionReader.TryRead(config) is null)
                            issues.Add(new("INVALID_NODE_CONFIGURATION", $"Noeud '{node.Id}' : condition absente.", node.Id));
                    }
                    catch (InvalidDataException ex)
                    {
                        issues.Add(new("INVALID_NODE_CONFIGURATION", $"Noeud '{node.Id}' : {ex.Message}", node.Id));
                    }
                    break;
                }
                case WorkflowNodeType.Wait:
                {
                    var duration = ConditionDefinitionReader.GetInt(config, "duration_ms", "durationMs", "milliseconds", "delay_ms");
                    if (duration is null or < 0)
                        issues.Add(new("INVALID_NODE_CONFIGURATION", $"Noeud WAIT '{node.Id}' : duration_ms doit etre positif ou nul.", node.Id));
                    break;
                }
            }

            foreach (var required in RequiredPorts(type))
            {
                if (!outgoingPorts.TryGetValue(node.Id.Trim(), out var ports) || !ports.Contains(required))
                    issues.Add(new("PORT_NOT_CONNECTED", $"Noeud '{node.Id}' : port '{required}' non connecte.", node.Id));
            }
        }

        // Entry node.
        var startNodes = graph.Nodes.Where(n => n.Type.Trim().Equals(WorkflowNodeType.Start, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (startNodes.Length > 1)
            issues.Add(new("MULTIPLE_ENTRY_NODES", "Le graphe contient plusieurs noeuds START."));
        else if (startNodes.Length == 0)
        {
            var incoming = connections.Select(c => c.TargetNodeId.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!graph.Nodes.Any(n => !incoming.Contains(n.Id.Trim())))
                issues.Add(new("NO_ENTRY_NODE", "Aucun noeud d'entree : ajoutez un noeud START ou un noeud sans connexion entrante."));
        }

        // Controlled cycles: every cyclic component must contain a bounded LOOP node.
        if (issues.All(i => i.Code != "CONNECTION_ORPHAN_SOURCE" && i.Code != "CONNECTION_ORPHAN_TARGET"))
            issues.AddRange(FindUncontrolledCycles(graph, nodesById));

        if (issues.Count > 0)
            return Task.FromResult(GraphCompilationResult.Failed(issues));

        var executable = graph with { SchemaVersion = WorkflowSchemaMigrator.CurrentSchemaVersion };
        return Task.FromResult(GraphCompilationResult.Ok(executable));
    }

    private static IEnumerable<string> RequiredPorts(string type) => type switch
    {
        WorkflowNodeType.Start => [WorkflowPort.Out],
        WorkflowNodeType.If => [WorkflowPort.True, WorkflowPort.False],
        WorkflowNodeType.Loop => [WorkflowPort.Body, WorkflowPort.Done],
        WorkflowNodeType.Wait => [WorkflowPort.Out],
        WorkflowNodeType.Verify => [WorkflowPort.Out],
        WorkflowNodeType.End => [],
        _ when ActionTypes.Contains(type, StringComparer.OrdinalIgnoreCase) => [WorkflowPort.Out],
        _ => []
    };

    private static IEnumerable<WorkflowValidationIssue> FindUncontrolledCycles(
        WorkflowGraph graph, IReadOnlyDictionary<string, WorkflowNode> nodesById)
    {
        var adjacency = graph.Nodes.ToDictionary(n => n.Id.Trim(), _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var connection in graph.Connections)
        {
            var source = connection.SourceNodeId.Trim();
            var target = connection.TargetNodeId.Trim();
            if (adjacency.TryGetValue(source, out var list) && adjacency.ContainsKey(target))
                list.Add(target);
        }

        var issues = new List<WorkflowValidationIssue>();
        foreach (var component in StronglyConnectedComponents(adjacency))
        {
            var cyclic = component.Count > 1 ||
                         (component.Count == 1 && adjacency[component[0]].Contains(component[0], StringComparer.OrdinalIgnoreCase));
            if (!cyclic) continue;
            var controlled = component.Any(id => IsBoundedLoop(nodesById[id]));
            if (!controlled)
                issues.Add(new("UNCONTROLLED_CYCLE",
                    $"Cycle non controle detecte sans noeud LOOP borne : {string.Join(", ", component)}.", component[0]));
        }
        return issues;
    }

    private static bool IsBoundedLoop(WorkflowNode node)
    {
        if (!node.Type.Trim().Equals(WorkflowNodeType.Loop, StringComparison.OrdinalIgnoreCase)) return false;
        var max = ConditionDefinitionReader.GetInt(node.Configuration, "max_iterations", "maxIterations", "iterations", "count");
        return max is >= 1;
    }

    private static List<List<string>> StronglyConnectedComponents(IReadOnlyDictionary<string, List<string>> adjacency)
    {
        var index = 0;
        var indices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lowLink = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        var components = new List<List<string>>();

        void Connect(string node)
        {
            indices[node] = index;
            lowLink[node] = index;
            index++;
            stack.Push(node);
            onStack.Add(node);

            foreach (var next in adjacency[node])
            {
                if (!indices.ContainsKey(next))
                {
                    Connect(next);
                    lowLink[node] = Math.Min(lowLink[node], lowLink[next]);
                }
                else if (onStack.Contains(next))
                {
                    lowLink[node] = Math.Min(lowLink[node], indices[next]);
                }
            }

            if (lowLink[node] != indices[node]) return;
            var component = new List<string>();
            string current;
            do
            {
                current = stack.Pop();
                onStack.Remove(current);
                component.Add(current);
            } while (!current.Equals(node, StringComparison.OrdinalIgnoreCase));
            components.Add(component);
        }

        foreach (var node in adjacency.Keys)
            if (!indices.ContainsKey(node)) Connect(node);
        return components;
    }
}
