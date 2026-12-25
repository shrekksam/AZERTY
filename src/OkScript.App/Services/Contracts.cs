using OkScript.Application.Workflows;

namespace OkScript.App.Services;

public enum AppLogLevel { Information, Warning, Error }

public sealed record AppLogEntry(AppLogLevel Level, string Source, string Message);

/// <summary>Log writing contract used by the view model (no WPF or Infrastructure type).</summary>
public interface IAppLog
{
    void Write(AppLogLevel level, string source, string message, Exception? exception = null);
    event EventHandler<AppLogEntry>? EntryWritten;
}

/// <summary>User dialogs used by the view model; implemented with WPF dialogs in the view layer.</summary>
public interface IDialogService
{
    string? PickWorkflowFile();
    string? PickDiagnosticReportPath();
    bool Confirm(string message, string title);
}

/// <summary>Screen navigation contract (see docs: ShowDashboard, ShowWorkflowEditor, ShowScheduler, ShowHistory, ShowDiagnostics).</summary>
public interface IWindowNavigationService
{
    void ShowDashboard();
    void ShowWorkflowEditor(string? workflowPath = null);
    void ShowScheduler();
    void ShowHistory();
    void ShowDiagnostics();
}

/// <summary>Opens and tracks application windows; faked in navigation tests.</summary>
public interface IWindowPresenter
{
    bool IsOpen(string windowKey);
    void Activate(string windowKey);
    void Open(string windowKey, string? argument);
}

public sealed record McpConnectionOutcome(bool Connected, string Status, string Details, string? Error);

public sealed record TaskRunSubmission(string RunId, string State, string? Phase, bool IsTerminal);

public sealed record TaskRunStatus(
    string RunId, string State, string? Phase, bool IsTerminal, string? Error, string? LogPath, string? Result);

/// <summary>MCP connection lifecycle and operations used by the main window.</summary>
public interface IMcpConnectionService : IAsyncDisposable
{
    bool IsConnected { get; }
    int? RuntimeProcessId { get; }
    bool HasVision { get; }
    Task<McpConnectionOutcome> ConnectAsync(CancellationToken cancellationToken = default);
    Task<string> ListTasksAsync(CancellationToken cancellationToken = default);
    Task<TaskRunSubmission> StartTaskAsync(string absoluteTaskPath, CancellationToken cancellationToken = default);
    Task<TaskRunStatus> GetRunStatusAsync(string runId, CancellationToken cancellationToken = default);
    Task<string> StopRunAsync(string runId, CancellationToken cancellationToken = default);
    Task<string> RefreshDevicesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetDeviceLinesAsync(CancellationToken cancellationToken = default);
    Task<string> CaptureConfiguredTargetAsync(CancellationToken cancellationToken = default);
}

/// <summary>Workflow execution gateway over the live engine.</summary>
public interface IWorkflowRunner
{
    bool IsReady { get; }
    Task<WorkflowRunResult> ExecuteAsync(
        WorkflowDefinition definition,
        IProgress<(string StepId, string State, int Attempt)>? progress,
        CancellationToken cancellationToken);
}

/// <summary>Formatted runtime health used by the main window status bar.</summary>
public interface IWorkerHealthMonitor
{
    string CaptureStatus();
    object? CaptureSnapshot();
}

public interface IDiagnosticExportService
{
    Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default);
}

/// <summary>File access helpers for workflows and Python task files.</summary>
public interface IWorkflowFileService
{
    bool IsValidWorkflowPath(string? path);
    bool IsValidTaskPath(string? path);
    Task<WorkflowDefinition> LoadWorkflowAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>LDPlayer inventory item shown by the main window.</summary>
public sealed record LdPlayerDeviceView(
    int Index, string Title, long WindowHandle, bool AndroidStarted, int ProcessId, string? AdbSerial)
{
    public override string ToString() =>
        $"Index {Index} · fenêtre 0x{WindowHandle:X} · PID {ProcessId} · ADB {AdbSerial ?? "non associé"}";
}

public interface ILdPlayerService
{
    Task<IReadOnlyList<LdPlayerDeviceView>> DetectAsync(CancellationToken cancellationToken = default);
    int Arrange(int workAreaWidth, int workAreaHeight, int columns, int originX, int originY);
    Task<string> CaptureAsync(string adbSerial, CancellationToken cancellationToken = default);
}
