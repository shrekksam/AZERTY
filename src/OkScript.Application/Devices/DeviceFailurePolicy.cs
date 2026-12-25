using OkScript.Application.Workflows;

namespace OkScript.Application.Devices;

/// <summary>
/// Converts workflow results and exceptions into one device result. An error stays isolated to its
/// device and a failed or unknown action is never retried automatically.
/// </summary>
public sealed class DeviceFailurePolicy
{
    public DeviceExecutionResult FromWorkflowResult(
        string deviceSerial, string executionId, WorkflowRunResult result, TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(result);
        var failedStep = result.Steps.FirstOrDefault(step => string.Equals(step.State, "failed", StringComparison.OrdinalIgnoreCase));
        var state = failedStep is null ? result.State : DeviceExecutionStates.Failed;
        return new DeviceExecutionResult(deviceSerial, executionId, state, result.Steps, failedStep?.Error, false, duration);
    }

    public DeviceExecutionResult FromException(
        string deviceSerial, string executionId, Exception exception, TimeSpan duration, bool cancelled = false)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var state = cancelled ? DeviceExecutionStates.Cancelled : DeviceExecutionStates.Failed;
        var error = cancelled ? exception.Message : (exception.Message.Length == 0 ? exception.GetType().Name : exception.Message);
        return new DeviceExecutionResult(deviceSerial, executionId, state, [], error, false, duration);
    }

    public DeviceExecutionResult Busy(string deviceSerial, string executionId, string error, TimeSpan duration) =>
        new(deviceSerial, executionId, DeviceExecutionStates.Busy, [], error, true, duration);

    /// <summary>Automatic retry is refused after any failure, cancellation or unknown action result.</summary>
    public static bool IsAutomaticRetryAllowed(DeviceExecutionResult result, string? stepState = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Succeeded) return false;
        return !string.Equals(stepState, "unknown", StringComparison.OrdinalIgnoreCase);
    }
}
