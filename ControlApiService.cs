using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using OkScript.Application.Devices;
using OkScript.Application.Persistence;
using OkScript.Application.Recovery;
using OkScript.Application.Scheduling;
using OkScript.Application.Workflows;
using OkScript.ControlApi.Configuration;
using OkScript.ControlApi.Contracts;
using OkScript.ControlApi.Middleware;
using OkScript.Domain.Workflows;

namespace OkScript.ControlApi.Services;

/// <summary>
/// Control plane implementation: explicit serial, one lock per device, cancel/resume by execution id,
/// persistence of every state change and bounded history. Execution uses the shared workflow engine
/// (MCP runtime); no SQLite, ADB or Win32 call is made by the endpoints.
/// </summary>
public sealed class ControlApiService : IControlApiService, IAsyncDisposable
{
    private const string ServiceName = "OkScript.ControlApi";
    private const string ServiceVersion = "2.1.0";
    private const int MaxRetainedSteps = 200;

    private static readonly Regex SerialPattern = new(
        "^[A-Za-z0-9][A-Za-z0-9._:-]{0,127}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IWorkflowExecutionEngine _engine;
    private readonly IExecutionRepository _executions;
    private readonly IExecutionHistoryRepository _history;
    private readonly IExecutionEventRepository _events;
    private readonly IScheduleRepository _schedules;
    private readonly ISchedulerDeviceInventory _devices;
    private readonly RecoveryEngine _recovery;
    private readonly DeviceExecutionLockManager _locks;
    private readonly DeviceCancellationRegistry _cancellations;
    private readonly DeviceExecutionContextFactory _contexts;
    private readonly ControlApiOptions _options;
    private readonly ILogger<ControlApiService> _logger;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<string, ActiveExecution> _active = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _activeBySerial = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, IReadOnlyList<ExecutionStepDto>> _steps = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _stepOrder = new();
    private bool _disposed;

    public ControlApiService(
        IWorkflowExecutionEngine engine,
        IExecutionRepository executions,
        IExecutionHistoryRepository history,
        IExecutionEventRepository events,
        IScheduleRepository schedules,
        ISchedulerDeviceInventory devices,
        RecoveryEngine recovery,
        DeviceExecutionLockManager locks,
        DeviceCancellationRegistry cancellations,
        DeviceExecutionContextFactory contexts,
        ControlApiOptions options,
        ILogger<ControlApiService> logger,
        TimeProvider? time = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _executions = executions ?? throw new ArgumentNullException(nameof(executions));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _schedules = schedules ?? throw new ArgumentNullException(nameof(schedules));
        _devices = devices ?? throw new ArgumentNullException(nameof(devices));
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
        _locks = locks ?? throw new ArgumentNullException(nameof(locks));
        _cancellations = cancellations ?? throw new ArgumentNullException(nameof(cancellations));
        _contexts = contexts ?? throw new ArgumentNullException(nameof(contexts));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _time = time ?? TimeProvider.System;
    }

    public Task<HealthDto> GetHealthAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new HealthDto("ok", ServiceName, ServiceVersion, _time.GetUtcNow(), "ready"));
    }

    public async Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<string> serials;
        try
        {
            serials = await _devices.GetAvailableSerialsAsync(cancellationToken).ConfigureAwait(false) ?? [];
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Inventaire des appareils indisponible.");
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "device_inventory_unavailable",
                "Inventaire des appareils indisponible.");
        }

        return serials
            .Where(serial => !string.IsNullOrWhiteSpace(serial))
            .Select(serial => serial.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(serial => serial, StringComparer.OrdinalIgnoreCase)
            .Select(serial => new DeviceDto(
                serial,
                _locks.IsLocked(serial),
                _activeBySerial.TryGetValue(serial, out var executionId) ? executionId : null))
            .ToArray();
    }

    public async Task<IReadOnlyList<WorkflowDto>> GetWorkflowsAsync(CancellationToken cancellationToken)
    {
        var directory = _options.ResolveWorkflowsDirectory();
        if (!Directory.Exists(directory)) return [];

        var workflows = new List<WorkflowDto>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var definition = await WorkflowDefinitionLoader.LoadAsync(Path.GetFullPath(file), cancellationToken).ConfigureAwait(false);
                workflows.Add(new WorkflowDto(
                    Path.GetFileNameWithoutExtension(file),
                    Path.GetFileName(file),
                    Path.GetFullPath(file),
                    definition.Name,
                    definition.Steps.Count));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException
                                           or UnauthorizedAccessException or JsonException)
            {
                // Not a workflow file (or invalid): simply not listed.
            }
        }
        return workflows;
    }

    public async Task<ExecutionDto> StartExecutionAsync(StartExecutionRequest request, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (request is null) throw new ArgumentException("Corps de requete obligatoire.");
        var workflowPath = ResolveWorkflowPath(request.WorkflowPath);
        var serial = ValidateSerial(request.DeviceSerial);
        var definition = await WorkflowDefinitionLoader.LoadAsync(workflowPath, cancellationToken).ConfigureAwait(false);
        var workflowId = Path.GetFileNameWithoutExtension(workflowPath);
        var executionId = Guid.NewGuid().ToString("N");
        var now = _time.GetUtcNow();

        var lease = _locks.TryAcquire(serial)
            ?? throw new ApiException(StatusCodes.Status409Conflict, "device_busy",
                $"L'appareil '{serial}' execute deja une execution.");

        CancellationToken token;
        try
        {
            token = _cancellations.Register(executionId, serial, _stopping.Token);
            await _executions.SaveAsync(new ExecutionRecord
            {
                ExecutionId = executionId,
                WorkflowId = workflowId,
                DeviceSerial = serial,
                State = "running",
                StartedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            }, cancellationToken).ConfigureAwait(false);
            await AppendEventAsync(executionId, serial, "ExecutionStarted",
                new { executionId, workflowId, deviceSerial = serial }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            if (_cancellations.IsRegistered(executionId)) _cancellations.Unregister(executionId);
            throw;
        }

        Launch(executionId, workflowId, serial, definition,
            linked => CreateFreshContext(serial, executionId, linked), token, lease);

        return new ExecutionDto(executionId, workflowId, serial, "running", null, null, now, now, null, []);
    }

    public async Task<ExecutionDto?> GetExecutionAsync(string executionId, CancellationToken cancellationToken)
    {
        var id = RequireId(executionId);
        var record = await _executions.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (record is null) return null;
        return Map(record, _steps.TryGetValue(record.ExecutionId, out var steps) ? steps : []);
    }

    public async Task CancelExecutionAsync(string executionId, CancellationToken cancellationToken)
    {
        var id = RequireId(executionId);
        var record = await _executions.GetAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Execution '{id}' introuvable.");
        if (IsTerminal(record.State))
            throw new ApiException(StatusCodes.Status409Conflict, "execution_terminal",
                $"L'execution '{id}' est deja terminee ({record.State}).");
        if (!_cancellations.Cancel(id))
            throw new ApiException(StatusCodes.Status409Conflict, "execution_not_running",
                $"L'execution '{id}' n'est pas en cours dans ce processus.");
    }

    public async Task<ExecutionDto> ResumeExecutionAsync(string executionId, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var id = RequireId(executionId);
        RecoveryPlan plan;
        try
        {
            plan = await _recovery.InspectAsync(id, cancellationToken).ConfigureAwait(false);
        }
        catch (KeyNotFoundException ex)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "not_found", ex.Message);
        }

        if (plan.Proposal != RecoveryProposal.Resume)
            throw new ApiException(StatusCodes.Status409Conflict, "resume_refused",
                $"Reprise refusee ({plan.Proposal}) : {plan.Reason}");

        var workflowPath = FindWorkflowPath(plan.WorkflowId)
            ?? throw new ApiException(StatusCodes.Status409Conflict, "workflow_not_found",
                $"Workflow '{plan.WorkflowId}' introuvable dans le repertoire des workflows.");
        var definition = await WorkflowDefinitionLoader.LoadAsync(workflowPath, cancellationToken).ConfigureAwait(false);
        var knownIds = new HashSet<string>(definition.Steps.Select(step => step.Id), StringComparer.OrdinalIgnoreCase);
        var completed = new HashSet<string>(
            plan.CompletedNodes.Where(node => knownIds.Contains(node)), StringComparer.OrdinalIgnoreCase);
        var remaining = definition.Steps.Where(step => !completed.Contains(step.Id)).ToArray();
        if (remaining.Length == 0)
            throw new ApiException(StatusCodes.Status409Conflict, "resume_refused",
                "Aucune etape restante a executer pour cette reprise.");

        var serial = ValidateSerial(plan.DeviceSerial);
        var lease = _locks.TryAcquire(serial)
            ?? throw new ApiException(StatusCodes.Status409Conflict, "device_busy",
                $"L'appareil '{serial}' execute deja une execution.");
        var now = _time.GetUtcNow();
        CancellationToken token;
        try
        {
            token = _cancellations.Register(id, serial, _stopping.Token);
            var current = await _executions.GetAsync(id, cancellationToken).ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Execution '{id}' introuvable.");
            await _executions.SaveAsync(current with
            {
                State = "running",
                StartedAt = now,
                FinishedAt = null,
                ErrorCode = null,
                ErrorMessage = null,
                UpdatedAt = now
            }, cancellationToken).ConfigureAwait(false);
            await AppendEventAsync(id, serial, "ExecutionStarted",
                new { executionId = id, workflowId = plan.WorkflowId, deviceSerial = serial, resumed = true },
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            lease.Dispose();
            if (_cancellations.IsRegistered(id)) _cancellations.Unregister(id);
            throw;
        }

        Launch(id, plan.WorkflowId, serial, definition with { Steps = remaining },
            linked =>
            {
                var context = _recovery.CreateResumeContext(plan, linked);
                context.State = WorkflowExecutionState.Running;
                return context;
            }, token, lease);

        var updated = await _executions.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return new ExecutionDto(id, plan.WorkflowId, serial, "running", plan.ResumeNodeId, null,
            updated?.CreatedAt ?? now, now, null, []);
    }

    public async Task<IReadOnlyList<ExecutionDto>> GetHistoryAsync(string? deviceSerial, int? limit, CancellationToken cancellationToken)
    {
        var max = _options.MaxHistoryItems;
        var take = limit ?? Math.Min(50, max);
        if (take < 1 || take > max)
            throw new ArgumentException($"limit doit etre compris entre 1 et {max}.", nameof(limit));
        var serial = string.IsNullOrWhiteSpace(deviceSerial) ? null : ValidateSerial(deviceSerial);
        var records = await _history.GetRecentAsync(take, serial, cancellationToken).ConfigureAwait(false);
        return records
            .Select(record => Map(record, _steps.TryGetValue(record.ExecutionId, out var steps) ? steps : []))
            .ToArray();
    }

    public async Task<IReadOnlyList<ScheduleDto>> GetSchedulesAsync(CancellationToken cancellationToken)
    {
        var schedules = await _schedules.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return schedules.Select(Map).ToArray();
    }

    public async Task<ScheduleDto> CreateScheduleAsync(CreateScheduleRequest request, CancellationToken cancellationToken)
    {
        if (request is null) throw new ArgumentException("Corps de requete obligatoire.");
        var name = RequireText(request.Name, "name", 1, 128);
        var workflowPath = ResolveWorkflowPath(request.WorkflowPath);
        var triggerType = RequireText(request.TriggerType, "triggerType", 1, 32).ToLowerInvariant();
        var triggerConfig = ScheduleTrigger.ValidateConfig(triggerType, request.TriggerConfigJson);
        var device = string.IsNullOrWhiteSpace(request.DeviceSerial) ? null : ValidateSerial(request.DeviceSerial);
        var priority = request.Priority ?? JobPriority.Normal;
        if (priority is < 0 or > 1000)
            throw new ArgumentException("priority doit etre compris entre 0 et 1000.", nameof(request.Priority));
        var dependsOn = (request.DependsOn ?? [])
            .Where(dependency => !string.IsNullOrWhiteSpace(dependency))
            .Select(dependency => dependency.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (await _schedules.GetByNameAsync(name, cancellationToken).ConfigureAwait(false) is not null)
            throw new ApiException(StatusCodes.Status409Conflict, "schedule_name_taken",
                $"Un horaire porte deja le nom '{name}'.");

        var now = _time.GetUtcNow();
        var schedule = new ScheduleDefinition
        {
            ScheduleId = "sch-" + Guid.NewGuid().ToString("N"),
            Name = name,
            WorkflowPath = workflowPath,
            TriggerType = triggerType,
            TriggerConfigJson = triggerConfig,
            Priority = priority,
            DependsOn = dependsOn,
            DeviceSerial = device,
            Enabled = request.Enabled ?? true,
            NextRunAt = ScheduleTrigger.ComputeNext(triggerType, triggerConfig, now),
            CreatedAt = now,
            UpdatedAt = now
        };
        schedule.Validate();
        await _schedules.InsertAsync(schedule, cancellationToken).ConfigureAwait(false);
        return Map(schedule);
    }

    // ---- execution lifecycle ----------------------------------------------

    private void Launch(
        string executionId,
        string workflowId,
        string serial,
        WorkflowDefinition definition,
        Func<CancellationToken, WorkflowExecutionContext> contextFactory,
        CancellationToken token,
        IDisposable lease)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = Task.Run(async () =>
        {
            await started.Task.ConfigureAwait(false);
            await RunExecutionAsync(executionId, workflowId, serial, definition, contextFactory, token, lease).ConfigureAwait(false);
        });
        _active[executionId] = new ActiveExecution(executionId, serial, lease, task);
        _activeBySerial[serial] = executionId;
        started.SetResult();
    }

    private async Task RunExecutionAsync(
        string executionId,
        string workflowId,
        string serial,
        WorkflowDefinition definition,
        Func<CancellationToken, WorkflowExecutionContext> contextFactory,
        CancellationToken token,
        IDisposable lease)
    {
        var startedAt = _time.GetUtcNow();
        var state = "failed";
        string? error = null;
        IReadOnlyList<ExecutionStepDto> steps = [];
        try
        {
            var context = contextFactory(token);
            var result = await _engine.ExecuteAsync(definition, context, null, token).ConfigureAwait(false);
            steps = result.Steps
                .Select(step => new ExecutionStepDto(step.StepId, step.State, step.Attempts, step.Error))
                .ToArray();
            var failedStep = steps.FirstOrDefault(step => string.Equals(step.State, "failed", StringComparison.OrdinalIgnoreCase));
            state = failedStep is null ? "succeeded" : "failed";
            error = failedStep?.Error;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            state = "cancelled";
            error = "Execution annulee.";
        }
        catch (Exception ex)
        {
            state = "failed";
            error = ex.Message;
        }
        finally
        {
            var finishedAt = _time.GetUtcNow();
            RememberSteps(executionId, steps);
            try
            {
                var current = await _executions.GetAsync(executionId, CancellationToken.None).ConfigureAwait(false);
                await _executions.SaveAsync(new ExecutionRecord
                {
                    ExecutionId = executionId,
                    WorkflowId = workflowId,
                    DeviceSerial = serial,
                    State = state,
                    StartedAt = current?.StartedAt ?? startedAt,
                    FinishedAt = finishedAt,
                    ErrorMessage = error,
                    CreatedAt = current?.CreatedAt ?? startedAt,
                    UpdatedAt = finishedAt
                }, CancellationToken.None).ConfigureAwait(false);
                await AppendEventAsync(executionId, serial, EventTypeFor(state),
                    new { executionId, state, error }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Impossible d'enregistrer l'etat final de l'execution {ExecutionId}.", executionId);
            }
            lease.Dispose();
            _cancellations.Unregister(executionId);
            _active.TryRemove(executionId, out _);
            if (_activeBySerial.TryGetValue(serial, out var currentId) && currentId == executionId)
                _activeBySerial.TryRemove(serial, out _);
        }
    }

    private WorkflowExecutionContext CreateFreshContext(string serial, string executionId, CancellationToken token)
    {
        var context = _contexts.Create(serial, executionId, token);
        context.State = WorkflowExecutionState.Running;
        return context;
    }

    private async Task AppendEventAsync(
        string executionId, string serial, string eventType, object payload, CancellationToken cancellationToken)
    {
        await _events.AppendAsync(new ExecutionEventRecord
        {
            EventId = "evt-" + Guid.NewGuid().ToString("N"),
            ExecutionId = executionId,
            DeviceSerial = serial,
            EventType = eventType,
            PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
            CreatedAt = _time.GetUtcNow()
        }, cancellationToken).ConfigureAwait(false);
    }

    private void RememberSteps(string executionId, IReadOnlyList<ExecutionStepDto> steps)
    {
        _steps[executionId] = steps;
        _stepOrder.Enqueue(executionId);
        while (_stepOrder.Count > MaxRetainedSteps && _stepOrder.TryDequeue(out var oldest))
            _steps.TryRemove(oldest, out _);
    }

    private static string EventTypeFor(string state) => state switch
    {
        "succeeded" => "ExecutionCompleted",
        "cancelled" => "ExecutionCancelled",
        _ => "ExecutionFailed"
    };

    // ---- validation / mapping ----------------------------------------------

    private string ResolveWorkflowPath(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
            throw new ArgumentException("workflowPath est obligatoire.", nameof(requested));
        var trimmed = requested.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
            throw new ArgumentException("workflowPath doit etre un chemin absolu.", nameof(requested));
        if (!trimmed.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("workflowPath doit designer un fichier .json.", nameof(requested));

        var root = _options.ResolveWorkflowsDirectory();
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(trimmed);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(rootWithSeparator, comparison))
            throw new ArgumentException("workflowPath doit designer un fichier du repertoire des workflows configures.", nameof(requested));
        if (!File.Exists(full))
            throw new ArgumentException("Workflow introuvable : " + full, nameof(requested));
        return full;
    }

    private string? FindWorkflowPath(string workflowId)
    {
        if (string.IsNullOrWhiteSpace(workflowId)) return null;
        var directory = _options.ResolveWorkflowsDirectory();
        if (!Directory.Exists(directory)) return null;
        var candidate = Path.Combine(directory, workflowId.Trim() + ".json");
        return File.Exists(candidate) ? Path.GetFullPath(candidate) : null;
    }

    private static string ValidateSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
            throw new ArgumentException("deviceSerial est obligatoire : aucun appareil par defaut.", nameof(serial));
        var trimmed = serial.Trim();
        if (!SerialPattern.IsMatch(trimmed))
            throw new ArgumentException("deviceSerial invalide.", nameof(serial));
        return trimmed;
    }

    private static string RequireId(string? executionId)
    {
        if (string.IsNullOrWhiteSpace(executionId))
            throw new ArgumentException("executionId est obligatoire.", nameof(executionId));
        return executionId.Trim();
    }

    private static string RequireText(string? value, string name, int minLength, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{name} est obligatoire.", name);
        var trimmed = value.Trim();
        if (trimmed.Length < minLength || trimmed.Length > maxLength)
            throw new ArgumentException($"{name} doit contenir entre {minLength} et {maxLength} caracteres.", name);
        return trimmed;
    }

    private static bool IsTerminal(string? state) =>
        !string.IsNullOrWhiteSpace(state) && state.Trim().ToLowerInvariant() is "succeeded" or "failed" or "cancelled";

    private static ExecutionDto Map(ExecutionRecord record, IReadOnlyList<ExecutionStepDto> steps) => new(
        record.ExecutionId,
        record.WorkflowId,
        record.DeviceSerial,
        record.State,
        record.CurrentNodeId,
        record.ErrorMessage,
        record.CreatedAt,
        record.StartedAt,
        record.FinishedAt,
        steps);

    private static ScheduleDto Map(ScheduleDefinition schedule) => new(
        schedule.ScheduleId,
        schedule.Name,
        schedule.WorkflowPath,
        schedule.TriggerType,
        schedule.TriggerConfigJson,
        schedule.Priority,
        schedule.DependsOn,
        schedule.DeviceSerial,
        schedule.Enabled,
        schedule.NextRunAt,
        schedule.LastRunAt,
        schedule.LastStatus,
        schedule.CreatedAt,
        schedule.UpdatedAt);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _stopping.Cancel();
        var tasks = _active.Values.Select(entry => entry.Task).ToArray();
        if (tasks.Length > 0)
        {
            try { await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch { /* shutdown must not throw */ }
        }
        _stopping.Dispose();
    }

    private sealed record ActiveExecution(string ExecutionId, string DeviceSerial, IDisposable Lease, Task Task);
}
