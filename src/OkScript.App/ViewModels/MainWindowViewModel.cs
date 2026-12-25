using System.ComponentModel;
using System.IO;
using System.Text;
using OkScript.App.Services;

namespace OkScript.App.ViewModels;

/// <summary>
/// State and actions of the main window. It depends only on service contracts, not on WPF:
/// the view binds its texts, lists and button states through <see cref="StateChanged"/>.
/// </summary>
public sealed class MainWindowViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly IMcpConnectionService _mcp;
    private readonly IDialogService _dialogs;
    private readonly IWindowNavigationService _navigation;
    private readonly IWorkflowFileService _workflows;
    private readonly IWorkerHealthMonitor _health;
    private readonly IDiagnosticExportService _diagnosticExport;
    private readonly ILdPlayerService _ldPlayer;
    private readonly IWorkflowRunner _runner;
    private readonly IAppLog _log;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<string> _output = [];
    private CancellationTokenSource? _monitorCancellation;
    private CancellationTokenSource? _workflowCancellation;
    private string? _activeRunId;
    private bool _disposed;

    public MainWindowViewModel(
        IMcpConnectionService mcp,
        IDialogService dialogs,
        IWindowNavigationService navigation,
        IWorkflowFileService workflows,
        IWorkerHealthMonitor health,
        IDiagnosticExportService diagnosticExport,
        ILdPlayerService ldPlayer,
        IWorkflowRunner runner,
        IAppLog log)
    {
        _mcp = mcp ?? throw new ArgumentNullException(nameof(mcp));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _workflows = workflows ?? throw new ArgumentNullException(nameof(workflows));
        _health = health ?? throw new ArgumentNullException(nameof(health));
        _diagnosticExport = diagnosticExport ?? throw new ArgumentNullException(nameof(diagnosticExport));
        _ldPlayer = ldPlayer ?? throw new ArgumentNullException(nameof(ldPlayer));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _log.EntryWritten += OnLogEntryWritten;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<string>? OutputAppended;
    public event EventHandler? StateChanged;

    // ---- observable state -------------------------------------------------

    public string RuntimeStatus { get; private set; } = "Non configuré";
    public string RuntimeDetails { get; private set; } = "Définissez OK_SCRIPT_PROJECT puis connectez le runtime Python.";
    public bool CanConnect { get; private set; } = true;
    public string TaskPath { get; set; } = string.Empty;
    public string WorkflowPath { get; set; } = string.Empty;
    public string RunState { get; private set; } = "Aucune exécution";
    public string RunPhase { get; private set; } = string.Empty;
    public bool StopEnabled { get; private set; }
    public bool RunWorkflowEnabled { get; private set; } = true;
    public bool CancelWorkflowEnabled { get; private set; }
    public bool RefreshDevicesEnabled { get; private set; } = true;
    public bool CaptureEnabled { get; private set; } = true;
    public bool DetectLdPlayerEnabled { get; private set; } = true;
    public bool CaptureLdPlayerEnabled { get; private set; } = true;
    public string HealthText { get; private set; } = "Métriques indisponibles";
    public IReadOnlyList<string>? Devices { get; private set; }
    public IReadOnlyList<LdPlayerDeviceView>? LdPlayers { get; private set; }

    public IReadOnlyList<string> OutputLines
    {
        get { lock (_output) return _output.ToArray(); }
    }

    // ---- actions ----------------------------------------------------------

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        CanConnect = false;
        RuntimeStatus = "Recherche…";
        RuntimeDetails = "Lecture du fichier de connexion et initialisation MCP.";
        RaiseState();
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
            var outcome = await _mcp.ConnectAsync(linked.Token).ConfigureAwait(true);
            RuntimeStatus = outcome.Status;
            RuntimeDetails = outcome.Details;
        }
        catch (OperationCanceledException)
        {
            RuntimeStatus = "Annulé";
            RuntimeDetails = "Connexion MCP annulée.";
        }
        catch (Exception ex)
        {
            RuntimeStatus = "Erreur MCP";
            RuntimeDetails = ex.Message;
        }
        finally
        {
            CanConnect = true;
            RaiseState();
        }
    }

    public async Task ListTasksAsync()
    {
        if (!_mcp.IsConnected)
        {
            AppendOutput("Connectez d'abord le runtime MCP.");
            return;
        }
        try
        {
            var text = await _mcp.ListTasksAsync(_lifetime.Token).ConfigureAwait(true);
            AppendOutput("Tâches enregistrées dans le runtime :");
            AppendOutput(text);
        }
        catch (Exception ex) { AppendOutput("Impossible de lister les tâches : " + ex.Message); }
    }

    public async Task RunTaskAsync()
    {
        if (!_mcp.IsConnected)
        {
            AppendOutput("Connectez d'abord le runtime MCP.");
            return;
        }
        var path = TaskPath.Trim().Trim('"');
        if (!_workflows.IsValidTaskPath(path))
        {
            AppendOutput("Chemin invalide : indiquez un fichier .py existant avec un chemin absolu.");
            return;
        }
        if (_activeRunId is not null)
        {
            AppendOutput("Une exécution est déjà suivie. Attendez son état terminal.");
            return;
        }

        try
        {
            SetRunState("Soumission…", "loading");
            var record = await _mcp.StartTaskAsync(path, _lifetime.Token).ConfigureAwait(true);
            _activeRunId = record.RunId;
            StopEnabled = !record.IsTerminal;
            AppendOutput($"Run créé : {record.RunId}\nÉtat initial : {record.State}\nPhase : {record.Phase ?? "—"}");
            if (!record.IsTerminal) StartMonitoring(record.RunId);
            else
            {
                _activeRunId = null;
                var status = await _mcp.GetRunStatusAsync(record.RunId, _lifetime.Token).ConfigureAwait(true);
                ApplyRunRecord(status);
            }
        }
        catch (Exception ex)
        {
            SetRunState("Échec du lancement", "error");
            AppendOutput(ex.Message);
            _activeRunId = null;
        }
        finally { RaiseState(); }
    }

    public async Task StopTaskAsync()
    {
        var runId = _activeRunId;
        if (!_mcp.IsConnected || runId is null) return;
        StopEnabled = false;
        RaiseState();
        try
        {
            var text = await _mcp.StopRunAsync(runId, _lifetime.Token).ConfigureAwait(true);
            AppendOutput("Demande d'arrêt envoyée. L'arrêt est coopératif ; attendez l'état terminal.");
            AppendOutput(text);
        }
        catch (Exception ex)
        {
            AppendOutput("Erreur lors de l'arrêt : " + ex.Message);
            StopEnabled = true;
            RaiseState();
        }
    }

    public async Task RefreshDevicesAsync()
    {
        if (!_mcp.IsConnected)
        {
            AppendOutput("Connectez d'abord le runtime MCP.");
            return;
        }
        RefreshDevicesEnabled = false;
        RaiseState();
        try
        {
            var summary = await _mcp.RefreshDevicesAsync(_lifetime.Token).ConfigureAwait(true);
            Devices = await _mcp.GetDeviceLinesAsync(_lifetime.Token).ConfigureAwait(true);
            AppendOutput(summary);
        }
        catch (Exception ex) { AppendOutput("Inventaire indisponible : " + ex.Message); }
        finally
        {
            RefreshDevicesEnabled = true;
            RaiseState();
        }
    }

    public async Task CaptureTargetAsync()
    {
        if (!_mcp.IsConnected)
        {
            AppendOutput("Connectez d'abord le runtime MCP.");
            return;
        }
        CaptureEnabled = false;
        RaiseState();
        try
        {
            AppendOutput("Capture de la cible configurée :");
            AppendOutput(await _mcp.CaptureConfiguredTargetAsync(_lifetime.Token).ConfigureAwait(true));
        }
        catch (Exception ex) { AppendOutput("Capture impossible : " + ex.Message); }
        finally
        {
            CaptureEnabled = true;
            RaiseState();
        }
    }

    public async Task DetectLdPlayerAsync()
    {
        DetectLdPlayerEnabled = false;
        RaiseState();
        try
        {
            var instances = await _ldPlayer.DetectAsync(_lifetime.Token).ConfigureAwait(true);
            LdPlayers = instances;
            AppendOutput($"LDPlayer : {instances.Count} instance(s) détectée(s).");
            foreach (var instance in instances) AppendOutput(instance.ToString());
        }
        catch (Exception ex) { AppendOutput("Détection LDPlayer impossible : " + ex.Message); }
        finally
        {
            DetectLdPlayerEnabled = true;
            RaiseState();
        }
    }

    public void ArrangeLdPlayer(int workAreaWidth, int workAreaHeight, int columns, int originX, int originY)
    {
        if (LdPlayers is not { Count: > 0 })
        {
            AppendOutput("Détectez d'abord les instances LDPlayer.");
            return;
        }
        var arranged = _ldPlayer.Arrange(workAreaWidth, workAreaHeight, columns, originX, originY);
        AppendOutput($"Organisation des fenêtres : {arranged} fenêtre(s) déplacée(s). Les instances sans handle valide sont ignorées.");
    }

    public async Task CaptureLdPlayerAsync(int selectedIndex)
    {
        var devices = LdPlayers;
        if (devices is null || selectedIndex < 0 || selectedIndex >= devices.Count)
        {
            AppendOutput("Sélectionnez une instance LDPlayer démarrée.");
            return;
        }
        var instance = devices[selectedIndex];
        if (string.IsNullOrWhiteSpace(instance.AdbSerial))
        {
            AppendOutput("Aucun identifiant ADB n'a pu être associé à cette instance. Aucune capture effectuée.");
            return;
        }
        CaptureLdPlayerEnabled = false;
        RaiseState();
        try
        {
            var path = await _ldPlayer.CaptureAsync(instance.AdbSerial, _lifetime.Token).ConfigureAwait(true);
            AppendOutput($"Capture individuelle de {instance.Title} ({instance.AdbSerial}) : {path}");
        }
        catch (Exception ex) { AppendOutput("Capture LDPlayer impossible : " + ex.Message); }
        finally
        {
            CaptureLdPlayerEnabled = true;
            RaiseState();
        }
    }

    public void SelectWorkflowFile()
    {
        var selected = _dialogs.PickWorkflowFile();
        if (selected is null) return;
        WorkflowPath = selected;
        RaiseState();
    }

    public async Task RunWorkflowAsync()
    {
        var path = WorkflowPath.Trim().Trim('"');
        if (!_workflows.IsValidWorkflowPath(path))
        {
            AppendOutput("Sélectionnez un fichier workflow JSON existant avec un chemin absolu.");
            return;
        }
        if (!_runner.IsReady)
        {
            AppendOutput("Connectez d'abord le runtime MCP.");
            return;
        }
        if (_workflowCancellation is not null)
        {
            AppendOutput("Un workflow est déjà actif.");
            return;
        }

        _workflowCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        RunWorkflowEnabled = false;
        CancelWorkflowEnabled = true;
        RaiseState();
        try
        {
            var definition = await _workflows.LoadWorkflowAsync(path, _workflowCancellation.Token).ConfigureAwait(true);
            var progress = new Progress<(string StepId, string State, int Attempt)>(p =>
                AppendOutput($"Workflow · {p.StepId} · {p.State} · tentative {p.Attempt}"));
            var result = await _runner.ExecuteAsync(definition, progress, _workflowCancellation.Token).ConfigureAwait(true);
            AppendOutput($"Workflow '{result.WorkflowName}' terminé : {result.State}");
            foreach (var step in result.Steps)
                AppendOutput($"  {step.StepId}: {step.State}, tentatives={step.Attempts}, run={step.RunId ?? "—"}{(step.Error is null ? "" : ", erreur=" + step.Error)}");
        }
        catch (OperationCanceledException) { AppendOutput("Workflow annulé ou délai dépassé."); }
        catch (Exception ex) { AppendOutput("Erreur workflow : " + ex.Message); }
        finally
        {
            _workflowCancellation?.Dispose();
            _workflowCancellation = null;
            RunWorkflowEnabled = true;
            CancelWorkflowEnabled = false;
            RaiseState();
        }
    }

    public void CancelWorkflow()
    {
        _workflowCancellation?.Cancel();
        CancelWorkflowEnabled = false;
        RaiseState();
    }

    public async Task ExportDiagnosticsAsync()
    {
        var destination = _dialogs.PickDiagnosticReportPath();
        if (destination is null) return;
        try
        {
            await _diagnosticExport.ExportAsync(destination, _lifetime.Token).ConfigureAwait(true);
            AppendOutput("Rapport de diagnostic exporté : " + destination);
        }
        catch (Exception ex) { _log.Write(AppLogLevel.Error, "diagnostics-export", ex.Message, ex); }
    }

    public void OpenGraphEditor() => _navigation.ShowWorkflowEditor(WorkflowPath.Trim().Trim('"'));

    public void OpenScheduler() => _navigation.ShowScheduler();

    public void OpenDashboard() => _navigation.ShowDashboard();

    public void UpdateHealth()
    {
        HealthText = _health.CaptureStatus();
        Raise(nameof(HealthText));
    }

    // ---- helpers ----------------------------------------------------------

    private void StartMonitoring(string runId)
    {
        _monitorCancellation?.Cancel();
        _monitorCancellation?.Dispose();
        _monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _ = MonitorRunAsync(runId, _monitorCancellation.Token);
    }

    private async Task MonitorRunAsync(string runId, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var record = await _mcp.GetRunStatusAsync(runId, cancellationToken).ConfigureAwait(false);
                ApplyRunRecord(record);
                if (record.IsTerminal)
                {
                    _activeRunId = null;
                    StopEnabled = false;
                    RaiseState();
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            RunState = "Erreur de supervision";
            AppendOutput("Le suivi MCP a échoué : " + ex.Message);
            // Keep the run id: the remote run may still be active and must not be duplicated.
            StopEnabled = _activeRunId is not null;
            RaiseState();
        }
    }

    private void ApplyRunRecord(TaskRunStatus record)
    {
        RunState = $"{record.State} · {record.RunId}";
        RunPhase = record.Phase ?? string.Empty;
        StopEnabled = !record.IsTerminal;
        if (record.IsTerminal)
        {
            AppendOutput($"Exécution terminée : {record.State}");
            if (!string.IsNullOrWhiteSpace(record.Error)) AppendOutput("Erreur : " + record.Error);
            if (!string.IsNullOrWhiteSpace(record.LogPath)) AppendOutput("Journal : " + record.LogPath);
            if (!string.IsNullOrWhiteSpace(record.Result)) AppendOutput("Résultat : " + record.Result);
        }
        RaiseState();
    }

    private void SetRunState(string state, string phase)
    {
        RunState = state;
        RunPhase = phase;
        RaiseState();
    }

    private void OnLogEntryWritten(object? sender, AppLogEntry entry)
    {
        if (Volatile.Read(ref _disposed)) return;
        AppendOutput($"[{entry.Level}] {entry.Source}: {entry.Message}");
    }

    private void AppendOutput(string text)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}";
        lock (_output) { _output.Add(line); }
        OutputAppended?.Invoke(this, line);
    }

    private void RaiseState()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Raise(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _log.EntryWritten -= OnLogEntryWritten;
        _workflowCancellation?.Cancel();
        _monitorCancellation?.Cancel();
        _monitorCancellation?.Dispose();
        _monitorCancellation = null;
        await _mcp.DisposeAsync().ConfigureAwait(false);
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
