namespace OkScript.Application.Composition;

/// <summary>A service whose lifetime is driven by the application host (start once, stop centrally).</summary>
public interface IApplicationHostedService
{
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}

/// <summary>Application lifecycle contract: single initialization, centralized stop and health snapshot.</summary>
public interface IApplicationHost
{
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
    ApplicationHealthSnapshot GetHealthSnapshot();
}

/// <summary>Read-only health view of the application host.</summary>
public sealed record ApplicationHealthSnapshot(
    string State,
    bool IsStarted,
    DateTimeOffset? StartedAt,
    DateTimeOffset? StoppedAt,
    IReadOnlyList<string> Services,
    string? LastError);

/// <summary>
/// Hosts the application services. <see cref="StartAsync"/> runs once and is idempotent,
/// <see cref="StopAsync"/> cancels <see cref="StoppingToken"/>, stops hosted services in reverse
/// order, disposes the provider and is idempotent. A stopped or faulted host cannot restart.
/// </summary>
public sealed class ApplicationComposition : IApplicationHost, IAsyncDisposable
{
    private const string Created = "created";
    private const string Running = "running";
    private const string Stopping = "stopping";
    private const string Stopped = "stopped";
    private const string Faulted = "faulted";

    private readonly ApplicationServiceProvider _provider;
    private readonly object _sync = new();
    private readonly List<Func<ApplicationServiceProvider, IApplicationHostedService>> _hostedFactories = [];
    private readonly List<(string Name, IApplicationHostedService Service)> _started = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _hostCts;
    private CancellationToken _stoppingToken = CancellationToken.None;
    private string _state = Created;
    private DateTimeOffset? _startedAt;
    private DateTimeOffset? _stoppedAt;
    private string? _lastError;
    private bool _disposed;

    public ApplicationComposition(ApplicationServiceProvider provider)
        => _provider = provider ?? throw new ArgumentNullException(nameof(provider));

    public string State => _state;

    /// <summary>Cancelled by the host on centralized stop; services and windows can link to it.</summary>
    public CancellationToken StoppingToken => _stoppingToken;

    /// <summary>Registers a hosted service factory; factories run once, in registration order, at start.</summary>
    public void AddHostedService<TService>(Func<ApplicationServiceProvider, TService> factory)
        where TService : class, IApplicationHostedService
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (_sync)
        {
            if (_state != Created) throw new InvalidOperationException("Les services heberges doivent etre declares avant le demarrage.");
            _hostedFactories.Add(provider => factory(provider));
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync) { if (_disposed) throw new ObjectDisposedException(nameof(ApplicationComposition)); }
            if (_state == Running) return;
            if (_state != Created)
                throw new InvalidOperationException($"Demarrage refuse : la composition est en etat '{_state}'.");

            // Hosted services receive the host token: it stays valid after StartAsync returns
            // and is cancelled by StopAsync. The caller token is forwarded to the host token.
            var hostCts = new CancellationTokenSource();
            _hostCts = hostCts;
            _stoppingToken = hostCts.Token;
            using var callerRegistration = cancellationToken.CanBeCanceled
                ? cancellationToken.Register(static state =>
                {
                    try { ((CancellationTokenSource)state!).Cancel(); }
                    catch (ObjectDisposedException) { }
                }, hostCts)
                : default;
            List<Func<ApplicationServiceProvider, IApplicationHostedService>> factories;
            lock (_sync) { factories = [.. _hostedFactories]; }

            try
            {
                foreach (var factory in factories)
                {
                    hostCts.Token.ThrowIfCancellationRequested();
                    var service = factory(_provider);
                    _started.Add((service.GetType().Name, service));
                    await service.StartAsync(hostCts.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                await StopStartedCoreAsync(CancellationToken.None).ConfigureAwait(false);
                _state = Faulted;
                _stoppedAt = DateTimeOffset.UtcNow;
                throw;
            }

            _state = Running;
            _startedAt = DateTimeOffset.UtcNow;
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_disposed || _state == Stopped) return;
            var wasRunning = _state == Running;
            _state = Stopping;

            if (wasRunning)
            {
                try { _hostCts?.Cancel(); }
                catch (ObjectDisposedException) { }
                await StopStartedCoreAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                _started.Clear();
            }

            await _provider.DisposeAsync().ConfigureAwait(false);
            _hostCts?.Dispose();
            _hostCts = null;
            _stoppedAt = DateTimeOffset.UtcNow;
            _state = Stopped;
        }
        finally { _gate.Release(); }
    }

    private async Task StopStartedCoreAsync(CancellationToken cancellationToken)
    {
        for (var i = _started.Count - 1; i >= 0; i--)
        {
            try { await _started[i].Service.StopAsync(cancellationToken).ConfigureAwait(false); }
            catch (Exception ex) { _lastError = ex.Message; }
        }
        _started.Clear();
    }

    public ApplicationHealthSnapshot GetHealthSnapshot()
    {
        lock (_sync)
        {
            return new ApplicationHealthSnapshot(
                _state,
                _state == Running,
                _startedAt,
                _stoppedAt,
                _started.Select(s => s.Name).ToArray(),
                _lastError);
        }
    }

    /// <summary>Central stop: equivalent to <see cref="StopAsync"/> without cancellation.</summary>
    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        lock (_sync) { if (_disposed) return; _disposed = true; }
        _gate.Dispose();
    }
}
