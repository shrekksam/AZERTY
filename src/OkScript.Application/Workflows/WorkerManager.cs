namespace OkScript.Application.Workflows;

public sealed class WorkerManager
{
    private readonly IReadOnlyDictionary<string, IWorkflowWorker> _workers;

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

    public IWorkflowWorker Get(string name) =>
        _workers.TryGetValue(name, out var worker)
            ? worker
            : throw new InvalidOperationException($"Worker non enregistré : {name}");
}
