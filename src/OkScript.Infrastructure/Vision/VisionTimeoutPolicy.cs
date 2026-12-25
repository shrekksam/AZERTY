namespace OkScript.Infrastructure.Vision;

/// <summary>Applies a bounded timeout while preserving external cancellation.</summary>
public sealed record VisionTimeoutPolicy(TimeSpan VisionTimeout, TimeSpan OcrTimeout)
{
    public static VisionTimeoutPolicy Default { get; } = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));

    public void Validate()
    {
        if (VisionTimeout <= TimeSpan.Zero || VisionTimeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(VisionTimeout));
        if (OcrTimeout <= TimeSpan.Zero || OcrTimeout > TimeSpan.FromMinutes(10))
            throw new ArgumentOutOfRangeException(nameof(OcrTimeout));
    }

    public async Task<T> ExecuteAsync<T>(
        TimeSpan timeout,
        string operation,
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            return await action(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new TimeoutException($"{operation} : delai depasse ({timeout.TotalMilliseconds:0} ms).", ex);
        }
    }
}
