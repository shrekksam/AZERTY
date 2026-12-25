using System.Diagnostics;

namespace OkScript.Infrastructure.LdPlayer;

/// <summary>Binary-safe ADB capture; writes stdout directly to a PNG file.</summary>
public sealed class AdbBinaryCaptureService
{
    private readonly LdPlayerOptions _options;
    public AdbBinaryCaptureService(LdPlayerOptions? options = null) => _options = options ?? new LdPlayerOptions();

    public async Task<string> CaptureAsync(string serial, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serial)) throw new ArgumentException("Identifiant ADB requis.", nameof(serial));
        if (!File.Exists(_options.ResolveAdb())) throw new FileNotFoundException("adb.exe introuvable.", _options.ResolveAdb());
        Directory.CreateDirectory(_options.CaptureDirectory);
        var path = Path.Combine(_options.CaptureDirectory, $"ldplayer-{Sanitize(serial)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        var start = new ProcessStartInfo(_options.ResolveAdb()) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-s", serial, "exec-out", "screencap", "-p" }) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Impossible de démarrer adb.exe.");
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.ProcessTimeoutSeconds, 2, 120)));
        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await process.StandardOutput.BaseStream.CopyToAsync(file, timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token);
            var error = await stderrTask;
            if (process.ExitCode != 0) { File.Delete(path); throw new InvalidOperationException("Capture ADB échouée : " + error.Trim()); }
            var header = new byte[8];
            await using var check = File.OpenRead(path);
            if (await check.ReadAsync(header, cancellationToken) != 8 || !header.AsSpan().SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10 }))
            { File.Delete(path); throw new InvalidDataException("La sortie ADB n'est pas une image PNG valide."); }
            return path;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try { process.Kill(true); } catch { }
            if (File.Exists(path)) File.Delete(path);
            throw new TimeoutException("La capture ADB a dépassé le délai autorisé.");
        }
        catch { try { process.Kill(true); } catch { } if (File.Exists(path)) File.Delete(path); throw; }
    }
    private static string Sanitize(string value) => string.Concat(value.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
}
