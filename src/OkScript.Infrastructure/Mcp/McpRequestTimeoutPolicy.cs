namespace OkScript.Infrastructure.Mcp;

/// <summary>Bounded request timeouts for MCP calls.</summary>
public sealed class McpRequestTimeoutPolicy
{
    public static readonly TimeSpan DefaultInitializeTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultToolCallTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultGenericTimeout = TimeSpan.FromSeconds(15);

    public McpRequestTimeoutPolicy(
        TimeSpan? initializeTimeout = null,
        TimeSpan? toolCallTimeout = null,
        TimeSpan? defaultTimeout = null)
    {
        InitializeTimeout = Validate(initializeTimeout ?? DefaultInitializeTimeout, nameof(initializeTimeout));
        ToolCallTimeout = Validate(toolCallTimeout ?? DefaultToolCallTimeout, nameof(toolCallTimeout));
        DefaultTimeout = Validate(defaultTimeout ?? DefaultGenericTimeout, nameof(defaultTimeout));
    }

    public TimeSpan InitializeTimeout { get; }
    public TimeSpan ToolCallTimeout { get; }
    public TimeSpan DefaultTimeout { get; }

    public TimeSpan GetTimeout(string? method) => method switch
    {
        "initialize" => InitializeTimeout,
        "tools/list" or "tools/call" => ToolCallTimeout,
        _ => DefaultTimeout
    };

    /// <summary>Linked source that also cancels when the request timeout elapses.</summary>
    public CancellationTokenSource CreateTimeoutSource(string? method, CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(GetTimeout(method));
        return source;
    }

    /// <summary>
    /// Runs one MCP request under its timeout. A caller cancellation propagates
    /// <see cref="OperationCanceledException"/>; a timeout raises <see cref="TimeoutException"/>.
    /// </summary>
    public async Task<T> ExecuteAsync<T>(
        string? method, Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        using var source = CreateTimeoutSource(method, cancellationToken);
        try
        {
            return await operation(source.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Delai MCP depasse pour '{method ?? "requete"}' ({GetTimeout(method).TotalMilliseconds:0} ms).");
        }
    }

    private static TimeSpan Validate(TimeSpan value, string name)
    {
        if (value <= TimeSpan.Zero || value == Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(name, "Le delai MCP doit etre strictement positif.");
        return value;
    }
}
