namespace OkScript.Application.Devices;

/// <summary>
/// Tracks one cancellation source per execution so one device or one execution can be cancelled
/// without cancelling the others.
/// </summary>
public sealed class DeviceCancellationRegistry : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private bool _disposed;

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    /// <summary>Registers an execution and returns its linked cancellation token.</summary>
    public CancellationToken Register(string executionId, string deviceSerial, CancellationToken linkedToken = default)
    {
        if (string.IsNullOrWhiteSpace(executionId))
            throw new ArgumentException("L'identifiant d'execution est obligatoire.", nameof(executionId));
        if (string.IsNullOrWhiteSpace(deviceSerial))
            throw new ArgumentException("Le serial appareil est obligatoire.", nameof(deviceSerial));
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_entries.ContainsKey(executionId))
                throw new InvalidOperationException($"Execution deja enregistree : {executionId}.");
            var source = CancellationTokenSource.CreateLinkedTokenSource(linkedToken);
            _entries[executionId] = new Entry(deviceSerial.Trim(), source);
            return source.Token;
        }
    }

    public bool IsRegistered(string executionId)
    {
        lock (_gate) return _entries.ContainsKey(executionId);
    }

    public IReadOnlyList<string> GetExecutions(string deviceSerial)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial)) return [];
        var serial = deviceSerial.Trim();
        lock (_gate)
        {
            return _entries
                .Where(pair => pair.Value.DeviceSerial.Equals(serial, StringComparison.OrdinalIgnoreCase))
                .Select(pair => pair.Key)
                .ToArray();
        }
    }

    /// <summary>Cancels one execution; returns false when it is not registered.</summary>
    public bool Cancel(string executionId)
    {
        CancellationTokenSource? source;
        lock (_gate)
        {
            if (!_entries.TryGetValue(executionId, out var entry)) return false;
            source = entry.Source;
        }
        try { source.Cancel(); return true; }
        catch (ObjectDisposedException) { return false; }
    }

    /// <summary>Cancels every active execution of one device; returns how many were cancelled.</summary>
    public int CancelDevice(string deviceSerial)
    {
        if (string.IsNullOrWhiteSpace(deviceSerial)) return 0;
        var serial = deviceSerial.Trim();
        List<CancellationTokenSource> sources;
        lock (_gate)
        {
            sources = _entries.Values
                .Where(entry => entry.DeviceSerial.Equals(serial, StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Source)
                .ToList();
        }
        foreach (var source in sources)
        {
            try { source.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        return sources.Count;
    }

    public void Unregister(string executionId)
    {
        Entry? entry;
        lock (_gate)
        {
            if (!_entries.Remove(executionId, out var found)) return;
            entry = found;
        }
        entry.Source.Dispose();
    }

    public void Dispose()
    {
        List<Entry> entries;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            entries = [.. _entries.Values];
            _entries.Clear();
        }
        foreach (var entry in entries)
        {
            try { entry.Source.Cancel(); }
            catch (ObjectDisposedException) { }
            entry.Source.Dispose();
        }
    }

    private sealed record Entry(string DeviceSerial, CancellationTokenSource Source);
}
