namespace OkScript.App.Services;

/// <summary>
/// Screen navigation used by the view model. It opens each screen once, reactivates an already
/// open screen and turns any opening error into a log entry instead of crashing the application.
/// </summary>
public sealed class WindowNavigationService : IWindowNavigationService
{
    public const string DashboardKey = "dashboard";
    public const string WorkflowEditorKey = "workflow-editor";
    public const string SchedulerKey = "scheduler";
    public const string HistoryKey = "history";
    public const string DiagnosticsKey = "diagnostics";

    private readonly IWindowPresenter _presenter;
    private readonly IAppLog _log;

    public WindowNavigationService(IWindowPresenter presenter, IAppLog log)
    {
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public void ShowDashboard() => Open(DashboardKey, null);

    public void ShowWorkflowEditor(string? workflowPath = null) =>
        Open(WorkflowEditorKey, string.IsNullOrWhiteSpace(workflowPath) ? null : workflowPath.Trim().Trim('"'));

    public void ShowScheduler() => Open(SchedulerKey, null);

    public void ShowHistory() => Open(HistoryKey, null);

    public void ShowDiagnostics() => Open(DiagnosticsKey, null);

    private void Open(string key, string? argument)
    {
        try
        {
            if (_presenter.IsOpen(key))
            {
                _presenter.Activate(key);
                return;
            }
            _presenter.Open(key, argument);
        }
        catch (Exception ex)
        {
            _log.Write(AppLogLevel.Error, "navigation", $"Ouverture de l'écran '{key}' impossible : {ex.Message}", ex);
        }
    }
}
