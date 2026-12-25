namespace OkScript.Application;

public sealed record RuntimeOptions
{
    public required string PythonExecutable { get; init; }
    public required string ProjectDirectory { get; init; }
    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();
    public string ConnectionRelativeDirectory { get; init; } = "logs/mcp/connections";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(PythonExecutable))
            throw new ArgumentException("PythonExecutable is required.");
        if (string.IsNullOrWhiteSpace(ProjectDirectory))
            throw new ArgumentException("ProjectDirectory is required.");
        if (string.IsNullOrWhiteSpace(ConnectionRelativeDirectory))
            throw new ArgumentException("ConnectionRelativeDirectory is required.");
    }
}
