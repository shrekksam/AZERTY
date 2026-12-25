using System.IO;
using OkScript.App.Scheduling;
using OkScript.App.Services;
using OkScript.App.ViewModels;
using OkScript.Application.Composition;
using OkScript.Application.Persistence;
using OkScript.Application.Recovery;
using OkScript.Application.Workflows;
using OkScript.Infrastructure.Diagnostics;
using OkScript.Infrastructure.LdPlayer;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Repositories;

namespace OkScript.App.Composition;

/// <summary>Holds the workflow engine built after an MCP connection, shared by windows and the scheduler.</summary>
public sealed class WorkflowEngineAccessor
{
    public WorkflowEngine? Current { get; set; }
}

/// <summary>
/// Composition root of the WPF application: one service provider, explicit lifetimes, hosted
/// services (recovery, scheduler) started once and stopped centrally with the application.
/// </summary>
public sealed class AppComposition : IAsyncDisposable
{
    public AppComposition(string? logDirectory = null, string? databasePath = null)
    {
        var logs = logDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OkScriptHybrid", "logs");

        Services = new ApplicationServiceProvider();
        Host = new ApplicationComposition(Services);

        Services.AddSingleton(new DiagnosticLogger(logs));
        Services.AddSingleton(_ => new LdPlayerManager());
        Services.AddSingleton(_ => new AdbBinaryCaptureService());
        Services.AddSingleton(_ => new RuntimeHealthMonitor());
        Services.AddSingleton(_ => new WorkflowEngineAccessor());
        Services.AddSingleton(_ => databasePath is null ? new SqliteConnectionFactory() : new SqliteConnectionFactory(databasePath));
        Services.AddSingleton<IPersistenceInitializer>(p => new DatabaseInitializer(p.GetRequiredService<SqliteConnectionFactory>()));
        Services.AddSingleton<IExecutionRepository>(p => new ExecutionRepository(p.GetRequiredService<SqliteConnectionFactory>()));
        Services.AddSingleton<ICheckpointRepository>(p => new CheckpointRepository(p.GetRequiredService<SqliteConnectionFactory>()));
        Services.AddSingleton<IActionJournalRepository>(p => new ActionJournalRepository(p.GetRequiredService<SqliteConnectionFactory>()));
        Services.AddSingleton(p => new RecoveryEngine(
            p.GetRequiredService<IExecutionRepository>(),
            p.GetRequiredService<ICheckpointRepository>(),
            p.GetRequiredService<IActionJournalRepository>()));
        Services.AddSingleton(p => new RecoveryService(p.GetRequiredService<RecoveryEngine>(), p.GetRequiredService<IPersistenceInitializer>()));
        Services.AddSingleton(p => new SchedulerService(() => p.GetRequiredService<WorkflowEngineAccessor>().Current));

        // Main window services (view model depends only on these contracts).
        Services.AddSingleton<IAppLog>(p => new AppLog(p.GetRequiredService<DiagnosticLogger>()));
        Services.AddSingleton(p => new McpConnectionService(
            p.GetRequiredService<WorkflowEngineAccessor>(),
            p.GetRequiredService<LdPlayerManager>(),
            p.GetRequiredService<AdbBinaryCaptureService>(),
            p.GetRequiredService<IAppLog>()));
        Services.AddSingleton<IMcpConnectionService>(p => p.GetRequiredService<McpConnectionService>());
        Services.AddSingleton<IWorkflowRunner>(p => new WorkflowRunner(p.GetRequiredService<WorkflowEngineAccessor>()));
        Services.AddSingleton<IWorkerHealthMonitor>(p => new WorkerHealthMonitor(p.GetRequiredService<IMcpConnectionService>()));
        Services.AddSingleton<IDiagnosticExportService>(p => new DiagnosticExportService(
            p.GetRequiredService<DiagnosticLogger>(), p.GetRequiredService<IWorkerHealthMonitor>()));
        Services.AddSingleton<IWorkflowFileService>(_ => new WorkflowFileService());
        Services.AddSingleton<ILdPlayerService>(p => new LdPlayerService(
            p.GetRequiredService<LdPlayerManager>(), p.GetRequiredService<AdbBinaryCaptureService>()));
        Services.AddSingleton<IDialogService>(_ => new DialogService());
        Services.AddSingleton<IWindowPresenter>(_ => new WpfWindowPresenter(this));
        Services.AddSingleton<IWindowNavigationService>(p => new WindowNavigationService(
            p.GetRequiredService<IWindowPresenter>(), p.GetRequiredService<IAppLog>()));

        Host.AddHostedService(p => p.GetRequiredService<RecoveryService>());
        Host.AddHostedService(p => p.GetRequiredService<SchedulerService>());
    }

    public ApplicationServiceProvider Services { get; }
    public ApplicationComposition Host { get; }

    public DiagnosticLogger Diagnostics => Services.GetRequiredService<DiagnosticLogger>();
    public LdPlayerManager LdPlayer => Services.GetRequiredService<LdPlayerManager>();
    public AdbBinaryCaptureService LdPlayerCapture => Services.GetRequiredService<AdbBinaryCaptureService>();
    public RuntimeHealthMonitor Health => Services.GetRequiredService<RuntimeHealthMonitor>();
    public WorkflowEngineAccessor WorkflowEngines => Services.GetRequiredService<WorkflowEngineAccessor>();
    public RecoveryService Recovery => Services.GetRequiredService<RecoveryService>();
    public SchedulerService Scheduler => Services.GetRequiredService<SchedulerService>();
    public McpConnectionService Mcp => Services.GetRequiredService<McpConnectionService>();

    /// <summary>Builds the main window view model from the registered services.</summary>
    public MainWindowViewModel CreateMainWindowViewModel() => new(
        Services.GetRequiredService<IMcpConnectionService>(),
        Services.GetRequiredService<IDialogService>(),
        Services.GetRequiredService<IWindowNavigationService>(),
        Services.GetRequiredService<IWorkflowFileService>(),
        Services.GetRequiredService<IWorkerHealthMonitor>(),
        Services.GetRequiredService<IDiagnosticExportService>(),
        Services.GetRequiredService<ILdPlayerService>(),
        Services.GetRequiredService<IWorkflowRunner>(),
        Services.GetRequiredService<IAppLog>());

    /// <summary>Token cancelled when the application stops; windows link their work to it.</summary>
    public CancellationToken StoppingToken => Host.StoppingToken;

    public void LogError(string source, string message, Exception? exception = null) =>
        Diagnostics.Write(DiagnosticLevel.Error, source, message, exception);

    public void LogWarning(string source, string message, Exception? exception = null) =>
        Diagnostics.Write(DiagnosticLevel.Warning, source, message, exception);

    public Task StartAsync(CancellationToken cancellationToken = default) => Host.StartAsync(cancellationToken);
    public Task StopAsync(CancellationToken cancellationToken = default) => Host.StopAsync(cancellationToken);
    public ApplicationHealthSnapshot GetHealthSnapshot() => Host.GetHealthSnapshot();
    public ValueTask DisposeAsync() => Host.DisposeAsync();
}
