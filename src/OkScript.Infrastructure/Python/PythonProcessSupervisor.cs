using OkScript.Application;

namespace OkScript.Infrastructure.Python;

/// <summary>Process-level seam of the Python runtime; <see cref="PythonRuntimeManager"/> is the real implementation.</summary>
public interface IPythonProcessLauncher
{
    bool IsRunning { get; }
    int? ProcessId { get; }
    event EventHandler<string>? OutputReceived;
    event EventHandler<int?>? Exited;
    Task StartAsync(RuntimeOptions options, CancellationToken cancellationToken = default);
    Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default);
}

public interface IPythonProcessSupervisor
{
    Task StartAsync(CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
    Task<WorkerHealthSnapshot> GetHealthAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Supervises the Python runtime: single start, centralized stdout/stderr, graceful stop and
/// bounded supervised restarts driven by <see cref="PythonRestartPolicy"/>.
/// </summary>
public sealed class PythonProcessSupervisor : IPythonProcessSupervisor, IAsyncDisposable
{
    private readonly IPythonProcessLauncher _launcher;
    private readonly RuntimeOptions _options;
    private readonly PythonRestartPolicy _restartPolicy;
    private readonly PythonOutputCollector _output;
    private readonly PythonRuntimeHealthTracker _health = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Func<DateTimeOffset> _clock;
    private bool _stopping;
    private bool _disposed;

    public PythonProcessSupervisor(
        IPythonProcessLauncher launcher,
        RuntimeOptions options,
        PythonRestartPolicy? restartPolicy = null,
        PythonOutputCollector? output = null,
        Func<DateTimeOffset>? clock = null)
    {
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _restartPolicy = restartPolicy ?? new PythonRestartPolicy();
        _output = output ?? new PythonOutputCollector();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

        _launcher.OutputReceived += OnOutputReceived;
        _launcher.Exited += OnLauncherExited;
    }

    public PythonOutputCollector Output => _output;
    public RuntimeOptions Options => _options;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_launcher.IsRunning) return; // single start: a repeated start is a no-op
            _stopping = false;
            await StartCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping = true;
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (_launcher.IsRunning)
            {
                try { await _launcher.StopAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { await _launcher.StopAsync(TimeSpan.FromSeconds(3), CancellationToken.None).ConfigureAwait(false); }
            }
            _health.MarkStopped(null, _clock());
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<WorkerHealthSnapshot> GetHealthAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_health.Snapshot());
    }

    /// <summary>
    /// Handles an unexpected exit: asks the restart policy and either restarts after the bounded
    /// delay or marks the runtime as faulted. Returns true when a restart succeeded.
    /// </summary>
    public async Task<bool> HandleExitAsync(int? exitCode, TimeSpan uptime, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed || _stopping) return false;
            _health.MarkStopped(exitCode, _clock());
            if (exitCode == 0) return false; // clean exit: stay stopped, no restart
            var decision = _restartPolicy.Decide(_health.RestartCount, exitCode, uptime);
            if (!decision.ShouldRestart)
            {
                _health.MarkFaulted(decision.Reason, exitCode, _clock());
                return false;
            }

            _health.MarkRestarting(decision.Reason);
            _health.IncrementRestartCount();
            try
            {
                if (decision.Delay > TimeSpan.Zero)
                    await Task.Delay(decision.Delay, cancellationToken).ConfigureAwait(false);
                if (_stopping) return false;
                await StartCoreAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                _health.MarkStopped(exitCode, _clock());
                throw;
            }
            catch (Exception ex)
            {
                _health.MarkFaulted(ex.Message, exitCode, _clock());
                return false;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        _health.MarkStarting();
        try
        {
            await _launcher.StartAsync(_options, cancellationToken).ConfigureAwait(false);
            _health.MarkRunning(_launcher.ProcessId, _clock());
        }
        catch (Exception ex)
        {
            _health.MarkFaulted(ex.Message, null, _clock());
            throw;
        }
    }

    private void OnOutputReceived(object? sender, string line) => _output.Append(line);

    private void OnLauncherExited(object? sender, int? exitCode)
    {
        if (_stopping || _disposed) return;
        var uptime = _health.Uptime(_clock());
        _ = Task.Run(async () =>
        {
            try { await HandleExitAsync(exitCode, uptime, _lifetime.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch { /* health already records faults; never crash the exit handler */ }
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _stopping = true;
        _lifetime.Cancel();
        _launcher.OutputReceived -= OnOutputReceived;
        _launcher.Exited -= OnLauncherExited;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_launcher.IsRunning)
            {
                try { await _launcher.StopAsync(TimeSpan.FromSeconds(3), CancellationToken.None).ConfigureAwait(false); }
                catch { /* shutdown must not throw */ }
            }
            _health.MarkStopped(null, _clock());
        }
        finally
        {
            _gate.Release();
        }
        _gate.Dispose();
        _lifetime.Dispose();
    }
}
