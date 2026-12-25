using System.Collections.Concurrent;

namespace OkScript.Application.Devices;

/// <summary>Raised when a device already runs another execution and waiting is refused or times out.</summary>
public sealed class DeviceBusyException : Exception
{
    public DeviceBusyException(string deviceSerial, string? message = null)
        : base(message ?? $"L'appareil '{deviceSerial}' execute deja une autre tache.")
        => DeviceSerial = deviceSerial;

    public string DeviceSerial { get; }
}

/// <summary>
/// One execution lock per device serial: at most one execution pilots a device at a time,
/// while other devices keep running independently.
/// </summary>
public sealed class DeviceExecutionLockManager : IDisposable
{
    private readonly ConcurrentDictionary<string, Gate> _gates = new(StringComparer.OrdinalIgnoreCase);

    public int ActiveCount => _gates.Values.Count(gate => gate.Held);

    public bool IsLocked(string deviceSerial) =>
        _gates.TryGetValue(Normalize(deviceSerial), out var gate) && gate.Held;

    /// <summary>Non-blocking acquisition; returns null when the device is already busy.</summary>
    public IDisposable? TryAcquire(string deviceSerial)
    {
        var gate = GetGate(Normalize(deviceSerial));
        return gate.Semaphore.Wait(0) ? new Lease(gate) : null;
    }

    /// <summary>
    /// Waits for the device lock. With <paramref name="waitTimeout"/> null the wait is bounded only by
    /// <paramref name="cancellationToken"/>; on timeout a <see cref="DeviceBusyException"/> is thrown.
    /// </summary>
    public async Task<IDisposable> AcquireAsync(
        string deviceSerial, TimeSpan? waitTimeout = null, CancellationToken cancellationToken = default)
    {
        var serial = Normalize(deviceSerial);
        var gate = GetGate(serial);
        if (gate.Semaphore.Wait(0)) return new Lease(gate);

        var acquired = waitTimeout is null
            ? await WaitAsync(gate, cancellationToken).ConfigureAwait(false)
            : await gate.Semaphore.WaitAsync(waitTimeout.Value, cancellationToken).ConfigureAwait(false);
        if (!acquired)
            throw new DeviceBusyException(serial, $"L'appareil '{serial}' est occupe (delai d'attente depasse).");
        return new Lease(gate);
    }

    private static async Task<bool> WaitAsync(Gate gate, CancellationToken cancellationToken)
    {
        await gate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private Gate GetGate(string serial) => _gates.GetOrAdd(serial, _ => new Gate());

    private static string Normalize(string deviceSerial)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
        return deviceSerial.Trim();
    }

    public void Dispose()
    {
        foreach (var gate in _gates.Values) gate.Semaphore.Dispose();
        _gates.Clear();
    }

    private sealed class Gate
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public volatile bool Held;
    }

    private sealed class Lease : IDisposable
    {
        private readonly Gate _gate;
        private int _released;

        public Lease(Gate gate)
        {
            _gate = gate;
            gate.Held = true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 1) return;
            _gate.Held = false;
            _gate.Semaphore.Release();
        }
    }
}
