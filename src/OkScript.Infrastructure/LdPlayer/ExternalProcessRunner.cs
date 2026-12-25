using System.Diagnostics;

namespace OkScript.Infrastructure.LdPlayer;

internal static class ExternalProcessRunner
{
    public static async Task<AdbCommandResult> RunAsync(string executable, IEnumerable<string> arguments,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!File.Exists(executable)) throw new FileNotFoundException("Exécutable introuvable.", executable);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Impossible de démarrer le processus externe.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        try { await process.WaitForExitAsync(timeoutCts.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"Le processus {Path.GetFileName(executable)} a dépassé {timeout.TotalSeconds:0} secondes.");
        }
        return new AdbCommandResult(process.ExitCode, await stdout, await stderr);
    }
}
