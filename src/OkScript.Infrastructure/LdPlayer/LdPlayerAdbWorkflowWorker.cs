using OkScript.Application.Workflows;

namespace OkScript.Infrastructure.LdPlayer;

/// <summary>Workflow worker targeting one explicit ADB serial. It never broadcasts commands.</summary>
public sealed class LdPlayerAdbWorkflowWorker : IWorkflowWorker
{
    private readonly AdbInputService _input;
    private readonly AdbBinaryCaptureService _capture;
    private readonly AdbDeviceCommandQueue _queue;

    public LdPlayerAdbWorkflowWorker(AdbInputService input, AdbBinaryCaptureService capture, AdbDeviceCommandQueue? queue = null)
    { _input = input; _capture = capture; _queue = queue ?? new AdbDeviceCommandQueue(); }

    public string Name => "ldplayer-adb";

    public async Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken)
    {
        var serial = step.DeviceSerial ?? throw new InvalidDataException("device_serial absent.");
        return await _queue.ExecuteAsync(serial, async ct =>
        {
            switch (step.Action?.ToLowerInvariant())
            {
                case "tap":
                {
                    var r = await _input.TapAsync(serial, step.X!.Value, step.Y!.Value, ct);
                    return new WorkerExecutionResult(r.Success, null, r.Success ? null : r.StandardError);
                }
                case "swipe":
                {
                    var r = await _input.SwipeAsync(serial, step.X!.Value, step.Y!.Value, step.X2!.Value, step.Y2!.Value, step.DurationMs, ct);
                    return new WorkerExecutionResult(r.Success, null, r.Success ? null : r.StandardError);
                }
                case "keyevent":
                {
                    var r = await _input.PressKeyAsync(serial, step.KeyCode!.Value, ct);
                    return new WorkerExecutionResult(r.Success, null, r.Success ? null : r.StandardError);
                }
                case "capture":
                {
                    var path = await _capture.CaptureAsync(serial, ct);
                    return new WorkerExecutionResult(true, path);
                }
                default: return new WorkerExecutionResult(false, null, "Action ADB non prise en charge.");
            }
        }, cancellationToken).ConfigureAwait(false);
    }
}
