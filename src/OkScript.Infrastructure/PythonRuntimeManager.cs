using System.Diagnostics;
using OkScript.Application;

namespace OkScript.Infrastructure;

public sealed class PythonRuntimeManager : IAsyncDisposable
{
    private readonly McpConnectionInfoReader _connectionReader;
    private Process? _process;

    public PythonRuntimeManager(McpConnectionInfoReader connectionReader)
        => _connectionReader = connectionReader;

    public event EventHandler<string>? OutputReceived;
    public Process? Process => _process;

    public async Task StartAsync(RuntimeOptions options, CancellationToken cancellationToken = default)
    {
        options.Validate();

        if (!File.Exists(options.PythonExecutable))
            throw new FileNotFoundException("Python executable not found.", options.PythonExecutable);
        if (!Directory.Exists(options.ProjectDirectory))
            throw new DirectoryNotFoundException(options.ProjectDirectory);
        if (_process is { HasExited: false })
            throw new InvalidOperationException("The Python runtime is already running.");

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

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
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
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        // The MCP server may take time to initialize. This method only starts the process;
        // the orchestration layer will poll the connection directory in the next increment.
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
    }

    public async Task<McpConnectionInfo?> FindConnectionAsync(
        RuntimeOptions options, CancellationToken cancellationToken = default)
    {
        return await _connectionReader.ReadLatestAsync(
            options.ProjectDirectory,
            options.ConnectionRelativeDirectory,
            cancellationToken);
    }

    public async Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
    {
        var process = _process;
        if (process is null || process.HasExited)
            return;

        // Graceful MCP shutdown will be wired in the MCP client increment.
        // Until then, this starter uses a bounded process-tree termination.
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(gracePeriod);
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await StopAsync(TimeSpan.FromSeconds(3)); }
        catch { /* disposal must not crash the WPF shutdown path */ }
        _process?.Dispose();
        _process = null;
    }
}
