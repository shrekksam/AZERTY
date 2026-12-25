using System.Diagnostics;
using OkScript.Application;
using OkScript.Infrastructure.Python;

namespace OkScript.Infrastructure;

public sealed class PythonRuntimeManager : IPythonProcessLauncher, IAsyncDisposable
{
    private readonly McpConnectionInfoReader _connectionReader;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private bool _disposed;

    public PythonRuntimeManager(McpConnectionInfoReader connectionReader)
        => _connectionReader = connectionReader;

    public event EventHandler<string>? OutputReceived;
    public event EventHandler<int?>? Exited;
    public Process? Process => _process;
    public bool IsRunning => _process is { HasExited: false };
    public int? ProcessId => _process is { HasExited: false } process ? process.Id : null;

    /// <summary>Starts the Python runtime once; a concurrent or repeated start is refused.</summary>
    public async Task StartAsync(RuntimeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        if (!File.Exists(options.PythonExecutable))
            throw new FileNotFoundException("Python executable not found.", options.PythonExecutable);
        if (!Directory.Exists(options.ProjectDirectory))
            throw new DirectoryNotFoundException(options.ProjectDirectory);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Process? process = null;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_process is { HasExited: false })
                throw new InvalidOperationException("The Python runtime is already running.");
            cancellationToken.ThrowIfCancellationRequested();

            // A previous process that exited on its own is released before the restart.
            if (_process is not null)
            {
                _process.Dispose();
                _process = null;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = options.PythonExecutable,
                WorkingDirectory = Path.GetFullPath(options.ProjectDirectory),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            foreach (var argument in options.Arguments)
                startInfo.ArgumentList.Add(argument);

            process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    OutputReceived?.Invoke(this, e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                    OutputReceived?.Invoke(this, "[stderr] " + e.Data);
            };

            if (!process.Start())
                throw new InvalidOperationException("Failed to start Python runtime.");

            _process = process;
            process.Exited += (_, _) => Exited?.Invoke(this, SafeExitCode(process));
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            // The MCP server may take time to initialize. This method only starts the process;
            // the orchestration layer polls the connection directory.
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            if (!ReferenceEquals(_process, process) && process is not null) process.Dispose();
            throw;
        }
        finally { _gate.Release(); }
    }

    public async Task<McpConnectionInfo?> FindConnectionAsync(
        RuntimeOptions options, CancellationToken cancellationToken = default)
    {
        return await _connectionReader.ReadLatestAsync(
            options.ProjectDirectory,
            options.ConnectionRelativeDirectory,
            cancellationToken);
    }

    /// <summary>Stops the runtime within the grace period, then kills the process tree; state is always released.</summary>
    public async Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            var process = _process;
            if (process is null) return;
            try
            {
                if (!process.HasExited)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(gracePeriod);
                    try
                    {
                        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        if (!process.HasExited)
                            process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                process.Dispose();
                _process = null;
            }
        }
        finally { _gate.Release(); }
    }

    private static int? SafeExitCode(Process process)
    {
        try { return process.HasExited ? process.ExitCode : null; }
        catch (InvalidOperationException) { return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try { await StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch { /* disposal must not crash the WPF shutdown path */ }
        _gate.Dispose();
    }
}
