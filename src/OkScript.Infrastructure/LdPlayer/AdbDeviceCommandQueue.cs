using System.Collections.Concurrent;

namespace OkScript.Infrastructure.LdPlayer;

/// <summary>Serializes commands per ADB device while allowing independent devices to progress concurrently.</summary>
public sealed class AdbDeviceCommandQueue
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _queues = new(StringComparer.OrdinalIgnoreCase);

    public async Task<T> ExecuteAsync<T>(string serial, Func<CancellationToken, Task<T>> command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serial)) throw new ArgumentException("Identifiant ADB requis.", nameof(serial));
        ArgumentNullException.ThrowIfNull(command);
        var gate = _queues.GetOrAdd(serial, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await command(cancellationToken).ConfigureAwait(false); }
        finally { gate.Release(); }
    }
}
