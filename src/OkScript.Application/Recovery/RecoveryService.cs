using OkScript.Application.Composition;
using OkScript.Application.Persistence;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Recovery;

/// <summary>
/// Hosted lifecycle around <see cref="RecoveryEngine"/>: ensures the database is initialized, scans
/// interrupted executions once at startup and exposes the last plans. It never executes or replays an action.
/// </summary>
public sealed class RecoveryService : IApplicationHostedService
{
    private readonly RecoveryEngine _engine;
    private readonly IPersistenceInitializer? _initializer;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<RecoveryPlan> _lastPlans = [];
    private bool _initialized;

    public RecoveryService(RecoveryEngine engine, IPersistenceInitializer? initializer = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _initializer = initializer;
    }

    public bool IsInitialized => _initialized;

    /// <summary>Plans produced by the startup scan, oldest interrupted execution first.</summary>
    public IReadOnlyList<RecoveryPlan> LastPlans => _lastPlans;

    /// <summary>Initializes persistence and scans once; subsequent calls are no-ops.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized) return;
            if (_initializer is not null)
                await _initializer.InitializeAsync(cancellationToken).ConfigureAwait(false);
            _lastPlans = await _engine.ScanAsync(cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally { _gate.Release(); }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<RecoveryPlan>> ScanAsync(CancellationToken cancellationToken = default) =>
        _engine.ScanAsync(cancellationToken);

    public Task<RecoveryPlan> InspectAsync(string executionId, CancellationToken cancellationToken = default) =>
        _engine.InspectAsync(executionId, cancellationToken);

    public Task<WorkflowExecutionContext> CreateResumeContextAsync(string executionId, CancellationToken cancellationToken = default) =>
        _engine.CreateResumeContextAsync(executionId, cancellationToken);
}
