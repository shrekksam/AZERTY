namespace OkScript.Infrastructure.LdPlayer;

/// <summary>Explicit, device-scoped Android input operations. Coordinates are physical screenshot pixels.</summary>
public sealed class AdbInputService
{
    private readonly LdPlayerManager _manager;
    public AdbInputService(LdPlayerManager manager) => _manager = manager;
    public Task<AdbCommandResult> TapAsync(string serial, int x, int y, CancellationToken token = default)
    {
        ValidateCoordinate(x); ValidateCoordinate(y);
        return _manager.ExecuteAdbAsync(serial, ["shell", "input", "tap", x.ToString(), y.ToString()], token);
    }
    public Task<AdbCommandResult> SwipeAsync(string serial, int x1, int y1, int x2, int y2, int durationMs = 300, CancellationToken token = default)
    {
        foreach (var value in new[] { x1, y1, x2, y2 }) ValidateCoordinate(value);
        if (durationMs is < 1 or > 60000) throw new ArgumentOutOfRangeException(nameof(durationMs));
        return _manager.ExecuteAdbAsync(serial, ["shell", "input", "swipe", x1.ToString(), y1.ToString(), x2.ToString(), y2.ToString(), durationMs.ToString()], token);
    }
    public Task<AdbCommandResult> PressKeyAsync(string serial, int keyCode, CancellationToken token = default)
    {
        if (keyCode is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(keyCode));
        return _manager.ExecuteAdbAsync(serial, ["shell", "input", "keyevent", keyCode.ToString()], token);
    }
    private static void ValidateCoordinate(int value) { if (value is < 0 or > 100000) throw new ArgumentOutOfRangeException(nameof(value)); }
}
