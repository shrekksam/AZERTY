namespace OkScript.Application.Workflows;

public sealed class WorkerManager : IAsyncDisposable
{
    private readonly IReadOnlyDictionary<string, IWorkflowWorker> _workers;
    private bool _disposed;

    public WorkerManager(IEnumerable<IWorkflowWorker> workers)
    {
        var map = new Dictionary<string, IWorkflowWorker>(StringComparer.OrdinalIgnoreCase);
        foreach (var worker in workers)
        {
            if (!map.TryAdd(worker.Name, worker))
                throw new ArgumentException($"Worker dupliqué : {worker.Name}", nameof(workers));
        }
        _workers = map;
    }

    public IReadOnlyCollection<string> Names => _workers.Keys.ToArray();

    public IWorkflowWorker Get(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _workers.TryGetValue(name, out var worker)
            ? worker
            : throw new InvalidOperationException($"Worker non enregistré : {name}");
    }

    /// <summary>Releases every worker once, in registration order; disposal errors do not block the others.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var worker in _workers.Values)
        {
            try
            {
                if (worker is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else if (worker is IDisposable disposable)
                    disposable.Dispose();
            }
            catch
            {
                // Central stop must release every remaining worker.
            }
        }
    }
}
