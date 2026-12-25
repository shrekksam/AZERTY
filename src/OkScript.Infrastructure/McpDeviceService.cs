using System.Text.Json;
using System.Text.Json.Nodes;

namespace OkScript.Infrastructure;

public sealed record McpDevice
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "unknown";
    public bool Connected { get; init; }
    public string Address { get; init; } = "";
    public string Resolution { get; init; } = "";
    public int? PlayerId { get; init; }

    public override string ToString() =>
        $"{(Connected ? "●" : "○")} {Name} [{Kind}]  {Resolution}  {Address}";
}

/// <summary>Accès aux outils périphériques ajoutés par l'extension Python optionnelle.</summary>
public sealed class McpDeviceService(McpClient client)
{
    private readonly McpClient _client = client ?? throw new ArgumentNullException(nameof(client));

    public async Task<IReadOnlyList<McpDevice>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        var result = await _client.CallToolAsync("list_devices", cancellationToken: cancellationToken);
        var payload = McpResultReader.GetPayload(result);
        if (!payload.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
            throw new McpProtocolException("list_devices : tableau 'devices' absent.");
        return devices.Deserialize<List<McpDevice>>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
    }

    public Task<McpToolCallResult> RefreshDevicesAsync(CancellationToken cancellationToken = default) =>
        _client.CallToolAsync("refresh_devices", cancellationToken: cancellationToken);

    /// <summary>
    /// Calls ok-script's existing global screenshot tool. It captures the currently
    /// configured target; it is NOT a per-device screenshot API.
    /// </summary>
    public Task<McpToolCallResult> CaptureConfiguredTargetAsync(CancellationToken cancellationToken = default) =>
        _client.CallToolAsync("screenshot", cancellationToken: cancellationToken);
}
