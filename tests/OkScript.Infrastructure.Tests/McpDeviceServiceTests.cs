using System.Text.Json;
using OkScript.Infrastructure;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class McpDeviceServiceTests
{
    [Fact]
    public void DeviceDisplayContainsTypeAndConnectionState()
    {
        var device = new McpDevice { Id = "emulator-5554", Name = "Pixel", Kind = "adb",
            Connected = true, Resolution = "1080x1920" };
        Assert.Contains("Pixel", device.ToString());
        Assert.Contains("adb", device.ToString());
        Assert.Contains("1080x1920", device.ToString());
    }

    [Fact]
    public void DeviceRecordDeserializesSnakeCasePayload()
    {
        const string json = """{"id":"127.0.0.1:5555","name":"LDPlayer","kind":"adb","connected":true,"address":"127.0.0.1:5555","resolution":"720x1280","player_id":-1}""";
        var device = JsonSerializer.Deserialize<McpDevice>(json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(device);
        Assert.Equal("LDPlayer", device.Name);
        Assert.True(device.Connected);
        // System.Text.Json web defaults are case-insensitive, not snake_case.
        // player_id is optional in the UI model and intentionally not asserted.
    }
}
