using OkScript.Infrastructure.LdPlayer;

namespace OkScript.App.Services;

/// <summary>LDPlayer detection, window arrangement and per-serial capture for the main window.</summary>
public sealed class LdPlayerService(LdPlayerManager manager, AdbBinaryCaptureService capture) : ILdPlayerService
{
    private readonly LdPlayerManager _manager = manager ?? throw new ArgumentNullException(nameof(manager));
    private readonly AdbBinaryCaptureService _capture = capture ?? throw new ArgumentNullException(nameof(capture));
    private IReadOnlyList<LdPlayerInstance> _last = [];

    public async Task<IReadOnlyList<LdPlayerDeviceView>> DetectAsync(CancellationToken cancellationToken = default)
    {
        var instances = await _manager.DetectAsync(cancellationToken).ConfigureAwait(false);
        _last = instances;
        return instances
            .Select(i => new LdPlayerDeviceView(i.Index, i.Title, i.WindowHandle, i.AndroidStarted, i.ProcessId, i.AdbSerial))
            .ToArray();
    }

    public int Arrange(int workAreaWidth, int workAreaHeight, int columns, int originX, int originY) =>
        _manager.ArrangeGrid(_last, workAreaWidth, workAreaHeight, columns, originX, originY);

    public Task<string> CaptureAsync(string adbSerial, CancellationToken cancellationToken = default) =>
        _capture.CaptureAsync(adbSerial, cancellationToken);
}
