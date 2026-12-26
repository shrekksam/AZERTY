using OkScript.ControlApi.Contracts;

namespace OkScript.ControlApi.Services;

/// <summary>
/// Control plane behind the API. Endpoints only use this contract; it orchestrates the shared
/// workflow engine, the per-device lock/cancellation services and the persistence contracts.
/// </summary>
public interface IControlApiService
{
    Task<HealthDto> GetHealthAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<WorkflowDto>> GetWorkflowsAsync(CancellationToken cancellationToken);
    Task<ExecutionDto> StartExecutionAsync(StartExecutionRequest request, CancellationToken cancellationToken);
    Task<ExecutionDto?> GetExecutionAsync(string executionId, CancellationToken cancellationToken);
    Task CancelExecutionAsync(string executionId, CancellationToken cancellationToken);
    Task<ExecutionDto> ResumeExecutionAsync(string executionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ExecutionDto>> GetHistoryAsync(string? deviceSerial, int? limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<ScheduleDto>> GetSchedulesAsync(CancellationToken cancellationToken);
    Task<ScheduleDto> CreateScheduleAsync(CreateScheduleRequest request, CancellationToken cancellationToken);
}
