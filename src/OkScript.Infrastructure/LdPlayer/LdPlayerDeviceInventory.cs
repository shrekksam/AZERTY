using OkScript.Application.Scheduling;

namespace OkScript.Infrastructure.LdPlayer;

/// <summary>ADB inventory built from the running LDPlayer instances detected on the machine.</summary>
public sealed class LdPlayerDeviceInventory(LdPlayerManager manager) : ISchedulerDeviceInventory
{
    private readonly LdPlayerManager _manager = manager ?? throw new ArgumentNullException(nameof(manager));

    public async Task<IReadOnlyList<string>> GetAvailableSerialsAsync(CancellationToken cancellationToken = default)
    {
        var instances = await _manager.DetectAsync(cancellationToken).ConfigureAwait(false);
        return instances
            .Where(instance => !string.IsNullOrWhiteSpace(instance.AdbSerial))
            .Select(instance => instance.AdbSerial!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(serial => serial, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
