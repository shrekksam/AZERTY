using OkScript.Application.Workflows;
using OkScript.Infrastructure.LdPlayer;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class AdbWorkflowTests
{
    [Fact]
    public void Validate_RejectsAdbStepWithoutSerial()
    {
        var definition = new WorkflowDefinition { Name = "test", Steps = [new WorkflowStep { Id = "tap", Worker = "ldplayer-adb", File = "", Action = "tap", X = 10, Y = 20 }] };
        Assert.Throws<InvalidDataException>(() => WorkflowDefinitionLoader.Validate(definition));
    }

    [Fact]
    public void Validate_AcceptsExplicitDeviceScopedTap()
    {
        var definition = new WorkflowDefinition { Name = "test", Steps = [new WorkflowStep { Id = "tap", Worker = "ldplayer-adb", File = "", DeviceSerial = "emulator-5554", Action = "tap", X = 10, Y = 20 }] };
        WorkflowDefinitionLoader.Validate(definition);
    }

    [Fact]
    public async Task Queue_SerializesCommandsForSameDevice()
    {
        var queue = new AdbDeviceCommandQueue();
        var active = 0; var maxActive = 0;
        async Task<int> Run() => await queue.ExecuteAsync("emulator-5554", async _ =>
        {
            var now = Interlocked.Increment(ref active);
            maxActive = Math.Max(maxActive, now);
            await Task.Delay(40);
            Interlocked.Decrement(ref active);
            return now;
        });
        await Task.WhenAll(Run(), Run(), Run());
        Assert.Equal(1, maxActive);
    }

    [Fact]
    public async Task Queue_AllowsDifferentDevicesToRunConcurrently()
    {
        var queue = new AdbDeviceCommandQueue();
        var entered = 0;
        async Task<int> Run(string serial) => await queue.ExecuteAsync(serial, async _ =>
        {
            Interlocked.Increment(ref entered);
            await Task.Delay(30);
            return entered;
        });
        await Task.WhenAll(Run("emulator-5554"), Run("emulator-5556"));
        Assert.Equal(2, entered);
    }
}
