using OkScript.App.Services;
using OkScript.App.ViewModels;
using OkScript.Application.Workflows;
using Xunit;

namespace OkScript.App.Tests;

public sealed class MainWindowViewModelTests
{
    // ---- view model -------------------------------------------------------

    [Fact]
    public async Task Connect_UpdatesStatusAndDetails_FromConnectionService()
    {
        var mcp = new FakeMcp { Outcome = new McpConnectionOutcome(true, "Connecté", "serveur MCP · PID 42", null) };
        var log = new FakeLog();
        var vm = Create(mcp: mcp, log: log);
        var stateChanges = 0;
        vm.StateChanged += (_, _) => stateChanges++;

        Assert.True(vm.CanConnect);
        await vm.ConnectAsync();

        Assert.Equal("Connecté", vm.RuntimeStatus);
        Assert.Equal("serveur MCP · PID 42", vm.RuntimeDetails);
        Assert.True(vm.CanConnect);
        Assert.True(stateChanges >= 2);
    }

    [Fact]
    public void ViewModel_DoesNotExposeOrDependOnWpfTypes()
    {
        var type = typeof(MainWindowViewModel);
        var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var memberTypes = type.GetProperties(flags).Select(p => p.PropertyType)
            .Concat(type.GetFields(flags).Select(f => f.FieldType))
            .Concat(type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType))
            .Select(t => t.Namespace ?? string.Empty);

        Assert.DoesNotContain(memberTypes, ns => ns.StartsWith("System.Windows", StringComparison.Ordinal));
        Assert.DoesNotContain(memberTypes, ns => ns.StartsWith("OkScript.Infrastructure", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Connect_Failure_ShowsErrorStatusWithoutThrowing()
    {
        var mcp = new FakeMcp { ThrowOnConnect = new InvalidOperationException("MCP indisponible") };
        var vm = Create(mcp: mcp);

        await vm.ConnectAsync();

        Assert.Equal("Erreur MCP", vm.RuntimeStatus);
        Assert.Equal("MCP indisponible", vm.RuntimeDetails);
        Assert.True(vm.CanConnect);
    }

    [Fact]
    public async Task LogEntries_AreAppendedOnce_AndNoLongerAfterDispose()
    {
        var log = new FakeLog();
        var vm = Create(log: log);
        var appended = new List<string>();
        vm.OutputAppended += (_, line) => appended.Add(line);

        log.Raise(AppLogLevel.Information, "mcp", "Connexion établie");
        await vm.ConnectAsync();
        await vm.ConnectAsync();
        log.Raise(AppLogLevel.Warning, "mcp", "Reconnexion");

        // Each log entry is appended once, even after two connections (no double subscription).
        Assert.Equal(2, vm.OutputLines.Count);
        Assert.Equal(2, appended.Count);
        Assert.Contains("Connexion établie", vm.OutputLines[0]);

        await vm.DisposeAsync();
        log.Raise(AppLogLevel.Error, "mcp", "après fermeture");
        Assert.Equal(2, vm.OutputLines.Count);
    }

    [Fact]
    public async Task RunTask_RejectsInvalidPath_AndDoesNotCallRuntime()
    {
        var mcp = new FakeMcp { Connected = true };
        var vm = Create(mcp: mcp);
        vm.TaskPath = "chemin/relatif.py";

        await vm.RunTaskAsync();

        Assert.Equal(0, mcp.StartCalls);
        Assert.Contains("Chemin invalide", string.Join("\n", vm.OutputLines));
    }

    [Fact]
    public async Task RunTask_WhenNotConnected_AsksToConnectFirst()
    {
        var mcp = new FakeMcp { Connected = false };
        var vm = Create(mcp: mcp);

        await vm.RunTaskAsync();

        Assert.Equal(0, mcp.StartCalls);
        Assert.Contains("Connectez d'abord le runtime MCP", string.Join("\n", vm.OutputLines));
    }

    [Fact]
    public async Task ExportDiagnostics_CancelInDialog_DoesNothing_ThenWritesReport()
    {
        var export = new FakeExport();
        var dialogs = new FakeDialogs { ReportPath = null };
        var vm = Create(dialogs: dialogs, export: export);

        await vm.ExportDiagnosticsAsync();
        Assert.Equal(0, export.Calls);

        dialogs.ReportPath = @"C:\temp\report.json";
        await vm.ExportDiagnosticsAsync();
        Assert.Equal(1, export.Calls);
        Assert.Contains("Rapport de diagnostic exporté", string.Join("\n", vm.OutputLines));
    }

    [Fact]
    public async Task Dispose_ReleasesMcpOnce_AndIsIdempotent()
    {
        var mcp = new FakeMcp();
        var vm = Create(mcp: mcp);

        await vm.DisposeAsync();
        await vm.DisposeAsync();

        Assert.Equal(1, mcp.DisposeCalls);
    }

    [Fact]
    public void OpenActions_DelegateToNavigationService()
    {
        var navigation = new FakeNavigation();
        var vm = Create(navigation: navigation);
        vm.WorkflowPath = "  \"C:\\flows\\demo.json\"  ";

        vm.OpenGraphEditor();
        vm.OpenScheduler();
        vm.OpenDashboard();

        Assert.Equal(new[] { "editor:C:\\flows\\demo.json", "scheduler", "dashboard" }, navigation.Calls);
    }

    // ---- navigation -------------------------------------------------------

    [Fact]
    public void Navigation_ShowDashboard_OpensOnceThenActivates()
    {
        var presenter = new FakePresenter();
        var navigation = new WindowNavigationService(presenter, new FakeLog());

        navigation.ShowDashboard();
        navigation.ShowDashboard();

        Assert.Equal(1, presenter.OpenCount);
        Assert.Equal(1, presenter.ActivateCount);
        Assert.Equal(WindowNavigationService.DashboardKey, presenter.LastKey);
    }

    [Fact]
    public void Navigation_ShowWorkflowEditor_PassesTrimmedPath()
    {
        var presenter = new FakePresenter();
        var navigation = new WindowNavigationService(presenter, new FakeLog());

        navigation.ShowWorkflowEditor("  \"C:\\flows\\demo.json\" ");

        Assert.Equal(WindowNavigationService.WorkflowEditorKey, presenter.LastKey);
        Assert.Equal("C:\\flows\\demo.json", presenter.LastArgument);
    }

    [Fact]
    public void Navigation_Error_IsLoggedAndNotThrown()
    {
        var presenter = new FakePresenter { ThrowOnOpen = new NotSupportedException("Ecran absent") };
        var log = new FakeLog();
        var navigation = new WindowNavigationService(presenter, log);

        var exception = Record.Exception(() => navigation.ShowHistory());

        Assert.Null(exception);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(AppLogLevel.Error, entry.Level);
        Assert.Equal("navigation", entry.Source);
        Assert.Contains("history", entry.Message);
    }

    // ---- helpers ----------------------------------------------------------

    private static MainWindowViewModel Create(
        FakeMcp? mcp = null,
        FakeDialogs? dialogs = null,
        FakeNavigation? navigation = null,
        FakeWorkflowFiles? files = null,
        FakeHealth? health = null,
        FakeExport? export = null,
        FakeLdPlayer? ldPlayer = null,
        FakeRunner? runner = null,
        FakeLog? log = null) =>
        new(
            mcp ?? new FakeMcp(),
            dialogs ?? new FakeDialogs(),
            navigation ?? new FakeNavigation(),
            files ?? new FakeWorkflowFiles(),
            health ?? new FakeHealth(),
            export ?? new FakeExport(),
            ldPlayer ?? new FakeLdPlayer(),
            runner ?? new FakeRunner(),
            log ?? new FakeLog());

    private sealed class FakeLog : IAppLog
    {
        public List<AppLogEntry> Entries { get; } = [];
        public event EventHandler<AppLogEntry>? EntryWritten;
        public void Write(AppLogLevel level, string source, string message, Exception? exception = null)
        {
            var entry = new AppLogEntry(level, source, message);
            Entries.Add(entry);
            EntryWritten?.Invoke(this, entry);
        }
        public void Raise(AppLogLevel level, string source, string message) => Write(level, source, message);
    }

    private sealed class FakeMcp : IMcpConnectionService
    {
        public McpConnectionOutcome Outcome { get; init; } = new(true, "Connecté", "details", null);
        public Exception? ThrowOnConnect { get; init; }
        public bool Connected { get; init; } = true;
        public int StartCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public bool IsConnected => Connected;
        public int? RuntimeProcessId => null;
        public bool HasVision => false;

        public Task<McpConnectionOutcome> ConnectAsync(CancellationToken cancellationToken = default) =>
            ThrowOnConnect is null ? Task.FromResult(Outcome) : Task.FromException<McpConnectionOutcome>(ThrowOnConnect);
        public Task<string> ListTasksAsync(CancellationToken cancellationToken = default) => Task.FromResult("[]");
        public Task<TaskRunSubmission> StartTaskAsync(string absoluteTaskPath, CancellationToken cancellationToken = default)
        {
            StartCalls++;
            return Task.FromResult(new TaskRunSubmission("run-1", "running", "phase", false));
        }
        public Task<TaskRunStatus> GetRunStatusAsync(string runId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TaskRunStatus(runId, "succeeded", null, true, null, null, null));
        public Task<string> StopRunAsync(string runId, CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public Task<string> RefreshDevicesAsync(CancellationToken cancellationToken = default) => Task.FromResult("0");
        public Task<IReadOnlyList<string>> GetDeviceLinesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string> CaptureConfiguredTargetAsync(CancellationToken cancellationToken = default) => Task.FromResult("{}");
        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeDialogs : IDialogService
    {
        public string? WorkflowPath { get; set; } = null;
        public string? ReportPath { get; set; } = null;
        public string? PickWorkflowFile() => WorkflowPath;
        public string? PickDiagnosticReportPath() => ReportPath;
        public bool Confirm(string message, string title) => true;
    }

    private sealed class FakeNavigation : IWindowNavigationService
    {
        public List<string> Calls { get; } = [];
        public void ShowDashboard() => Calls.Add("dashboard");
        public void ShowWorkflowEditor(string? workflowPath = null) => Calls.Add("editor:" + workflowPath);
        public void ShowScheduler() => Calls.Add("scheduler");
        public void ShowHistory() => Calls.Add("history");
        public void ShowDiagnostics() => Calls.Add("diagnostics");
    }

    private sealed class FakeWorkflowFiles : IWorkflowFileService
    {
        public bool WorkflowPathValid { get; set; } = true;
        public bool TaskPathValid { get; set; }
        public bool IsValidWorkflowPath(string? path) => WorkflowPathValid;
        public bool IsValidTaskPath(string? path) => TaskPathValid;
        public Task<WorkflowDefinition> LoadWorkflowAsync(string path, CancellationToken cancellationToken = default) =>
            Task.FromResult(new WorkflowDefinition { Name = "test", Steps = [] });
    }

    private sealed class FakeHealth : IWorkerHealthMonitor
    {
        public string CaptureStatus() => "Python PID 42 · OK";
        public object? CaptureSnapshot() => null;
    }

    private sealed class FakeExport : IDiagnosticExportService
    {
        public int Calls { get; private set; }
        public Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLdPlayer : ILdPlayerService
    {
        public Task<IReadOnlyList<LdPlayerDeviceView>> DetectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LdPlayerDeviceView>>([]);
        public int Arrange(int workAreaWidth, int workAreaHeight, int columns, int originX, int originY) => 0;
        public Task<string> CaptureAsync(string adbSerial, CancellationToken cancellationToken = default) =>
            Task.FromResult("capture.png");
    }

    private sealed class FakeRunner : IWorkflowRunner
    {
        public bool IsReady => true;
        public Task<WorkflowRunResult> ExecuteAsync(
            WorkflowDefinition definition,
            IProgress<(string StepId, string State, int Attempt)>? progress,
            CancellationToken cancellationToken) =>
            Task.FromResult(new WorkflowRunResult(definition.Name, "succeeded", [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
    }

    private sealed class FakePresenter : IWindowPresenter
    {
        public Exception? ThrowOnOpen { get; init; }
        public int OpenCount { get; private set; }
        public int ActivateCount { get; private set; }
        public bool IsOpenFlag { get; set; }
        public string? LastKey { get; private set; }
        public string? LastArgument { get; private set; }

        public bool IsOpen(string windowKey) => IsOpenFlag;

        public void Activate(string windowKey) => ActivateCount++;

        public void Open(string windowKey, string? argument)
        {
            if (ThrowOnOpen is not null) throw ThrowOnOpen;
            OpenCount++;
            IsOpenFlag = true;
            LastKey = windowKey;
            LastArgument = argument;
        }
    }
}
