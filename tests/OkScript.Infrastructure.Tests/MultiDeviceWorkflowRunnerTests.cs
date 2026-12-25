using OkScript.Application.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class MultiDeviceWorkflowRunnerTests
{
    [Fact]
    public async Task ExecutesDeviceLanesAndPreservesPerDeviceStepOrder()
    {
        var worker = new RecordingWorker();
        var engine = new WorkflowEngine(new WorkerManager([worker]));
        var runner = new MultiDeviceWorkflowRunner(engine);
        var definition = new WorkflowDefinition
        {
            Name = "multi",
            MaxParallelism = 2,
            Steps = new[]
            {
                Step("a1", "emulator-5554"), Step("b1", "emulator-5556"),
                Step("a2", "emulator-5554"), Step("b2", "emulator-5556")
            }
        };

        var result = await runner.ExecuteAsync(definition);

        Assert.Equal("succeeded", result.State);
        Assert.Equal(4, result.Steps.Count);
        Assert.True(worker.WasParallel);
        Assert.True(worker.IndexOf("a1") < worker.IndexOf("a2"));
        Assert.True(worker.IndexOf("b1") < worker.IndexOf("b2"));
    }

    [Fact]
    public async Task DetailedResultKeepsDeviceLanesSeparateAndIsolatesFailure()
    {
        var worker = new SelectiveFailureWorker();
        var runner = new MultiDeviceWorkflowRunner(new WorkflowEngine(new WorkerManager([worker])));
        var definition = new WorkflowDefinition
        {
            Name = "isolated",
            MaxParallelism = 2,
            Steps = new[] { Step("ok", "emulator-5554"), Step("bad", "emulator-5556") }
        };

        var result = await runner.ExecuteDetailedAsync(definition);

        Assert.Equal("failed", result.State);
        Assert.Equal(2, result.Devices.Count);
        Assert.Equal("succeeded", result.Devices.Single(x => x.DeviceSerial == "emulator-5554").State);
        Assert.Equal("failed", result.Devices.Single(x => x.DeviceSerial == "emulator-5556").State);
        Assert.Single(result.Devices.Single(x => x.DeviceSerial == "emulator-5554").Steps);
    }

    [Fact]
    public async Task CancellationIsPropagatedToAllDeviceLanes()
    {
        var worker = new BlockingWorker();
        var runner = new MultiDeviceWorkflowRunner(new WorkflowEngine(new WorkerManager([worker])));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var definition = new WorkflowDefinition
        {
            Name = "cancel",
            MaxParallelism = 2,
            Steps = new[] { Step("a", "emulator-5554"), Step("b", "emulator-5556") }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.ExecuteDetailedAsync(definition, cancellationToken: cts.Token));
    }

    private sealed class SelectiveFailureWorker : IWorkflowWorker
    {
        public string Name => "ldplayer-adb";
        public Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken ct) =>
            Task.FromResult(step.DeviceSerial == "emulator-5556"
                ? new WorkerExecutionResult(false, null, "ADB unavailable")
                : new WorkerExecutionResult(true, "ok"));
    }

    private sealed class BlockingWorker : IWorkflowWorker
    {
        public string Name => "ldplayer-adb";
        public async Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new WorkerExecutionResult(true, "done");
        }
    }

    private static WorkflowStep Step(string id, string serial) => new()
    {
        Id = id, Worker = "ldplayer-adb", DeviceSerial = serial, Action = "capture", TimeoutSeconds = 10
    };

    private sealed class RecordingWorker : IWorkflowWorker
    {
        private int _active, _max;
        private readonly List<string> _order = [];
        private readonly object _gate = new();
        public string Name => "ldplayer-adb";
        public bool WasParallel => _max > 1;
        public int IndexOf(string id) { lock (_gate) return _order.IndexOf(id); }
        public async Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken ct)
        {
            var active = Interlocked.Increment(ref _active);
            int current; do { current = _max; if (active <= current) break; } while (Interlocked.CompareExchange(ref _max, active, current) != current);
            lock (_gate) _order.Add(step.Id);
            await Task.Delay(80, ct);
            Interlocked.Decrement(ref _active);
            return new WorkerExecutionResult(true, step.Id);
        }
    }
}
