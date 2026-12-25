namespace OkScript.Infrastructure.Mcp;

/// <summary>Holds the MCP tools actually exposed by the server (from <c>tools/list</c>), never a static list.</summary>
public sealed class McpCapabilityRegistry
{
    private readonly object _gate = new();
    private IReadOnlyList<McpTool> _tools = [];
    private DateTimeOffset? _updatedAt;

    public IReadOnlyList<McpTool> Tools
    {
        get { lock (_gate) return _tools; }
    }

    public IReadOnlyList<string> Names
    {
        get { lock (_gate) return _tools.Select(tool => tool.Name).ToArray(); }
    }

    public int Count
    {
        get { lock (_gate) return _tools.Count; }
    }

    public DateTimeOffset? UpdatedAt
    {
        get { lock (_gate) return _updatedAt; }
    }

    /// <summary>Replaces the exposed capability set with the last server answer; duplicates by name are collapsed.</summary>
    public void Replace(IEnumerable<McpTool> tools, DateTimeOffset? updatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(tools);
        var normalized = new Dictionary<string, McpTool>(StringComparer.OrdinalIgnoreCase);
        foreach (var tool in tools)
        {
            if (tool is null || string.IsNullOrWhiteSpace(tool.Name)) continue;
            var name = tool.Name.Trim();
            if (!normalized.ContainsKey(name)) normalized[name] = tool with { Name = name };
        }
        lock (_gate)
        {
            _tools = normalized.Values.OrderBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            _updatedAt = updatedAt ?? DateTimeOffset.UtcNow;
        }
    }

    public bool Has(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var trimmed = name.Trim();
        lock (_gate) return _tools.Any(tool => tool.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public McpTool? Find(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();
        lock (_gate) return _tools.FirstOrDefault(tool => tool.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public void Clear()
    {
        lock (_gate)
        {
            _tools = [];
            _updatedAt = null;
        }
    }
}
