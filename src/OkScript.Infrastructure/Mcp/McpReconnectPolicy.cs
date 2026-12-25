namespace OkScript.Infrastructure.Mcp;

/// <summary>Raised when a controlled MCP reconnect exhausts its bounded attempts.</summary>
public sealed class McpReconnectException : Exception
{
    public McpReconnectException(string message, Exception? innerException = null) : base(message, innerException) { }
}

/// <summary>Controlled MCP reconnect: bounded attempts with capped exponential backoff.</summary>
public sealed class McpReconnectPolicy
{
    public McpReconnectPolicy(
        int maxAttempts = 5,
        TimeSpan? initialDelay = null,
        TimeSpan? maxDelay = null,
        double backoffFactor = 2.0)
    {
        if (maxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "Le nombre de tentatives doit etre au moins 1.");
        var initial = initialDelay ?? TimeSpan.FromMilliseconds(500);
        var max = maxDelay ?? TimeSpan.FromSeconds(30);
        if (initial <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(initialDelay));
        if (max < initial) throw new ArgumentOutOfRangeException(nameof(maxDelay), "Le delai maximal doit etre superieur ou egal au delai initial.");
        if (double.IsNaN(backoffFactor) || double.IsInfinity(backoffFactor) || backoffFactor < 1.0)
            throw new ArgumentOutOfRangeException(nameof(backoffFactor), "Le facteur de backoff doit etre superieur ou egal a 1.");

        MaxAttempts = maxAttempts;
        InitialDelay = initial;
        MaxDelay = max;
        BackoffFactor = backoffFactor;
    }

    public int MaxAttempts { get; }
    public TimeSpan InitialDelay { get; }
    public TimeSpan MaxDelay { get; }
    public double BackoffFactor { get; }

    /// <summary>Delay before the next attempt; <paramref name="attempt"/> is 1-based (attempt already failed).</summary>
    public TimeSpan GetDelay(int attempt)
    {
        if (attempt < 1) throw new ArgumentOutOfRangeException(nameof(attempt));
        var factor = Math.Pow(BackoffFactor, Math.Min(attempt - 1, 30));
        var milliseconds = Math.Min(InitialDelay.TotalMilliseconds * factor, MaxDelay.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(milliseconds);
    }

    public bool ShouldRetry(int failedAttempts) => failedAttempts >= 0 && failedAttempts < MaxAttempts;

    /// <summary>
    /// Runs the operation until <paramref name="isSuccess"/> accepts the result, or exhausts the
    /// bounded attempts. Cancellation of the caller token always propagates.
    /// </summary>
    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        Func<T, bool> isSuccess,
        Action<int, Exception?>? onRetry = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(isSuccess);

        Exception? lastException = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await operation(cancellationToken).ConfigureAwait(false);
                if (isSuccess(result)) return result;
                lastException = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastException = ex;
            }

            if (attempt < MaxAttempts)
            {
                onRetry?.Invoke(attempt, lastException);
                await Task.Delay(GetDelay(attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        throw lastException is null
            ? new McpReconnectException($"Reconnexion MCP impossible apres {MaxAttempts} tentative(s) : operation non confirmee.")
            : new McpReconnectException($"Reconnexion MCP impossible apres {MaxAttempts} tentative(s).", lastException);
    }
}
