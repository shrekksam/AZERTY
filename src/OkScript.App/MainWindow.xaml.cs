using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using OkScript.App.Composition;
using OkScript.Infrastructure.Diagnostics;
using OkScript.Application.Diagnostics;
using OkScript.Application.Workflows;
using OkScript.Infrastructure;
using OkScript.Infrastructure.LdPlayer;

namespace OkScript.App;

public partial class MainWindow : Window
{
    private readonly McpConnectionInfoReader _reader = new();
    private McpClient? _mcpClient;
    private VisionService? _visionService;
    private OkScriptTaskService? _taskService;
    private OkScriptRunService? _runService;
    private McpDeviceService? _deviceService;
    private readonly LdPlayerManager _ldPlayerManager;
    private readonly AdbBinaryCaptureService _ldPlayerCapture;
    private CancellationTokenSource? _monitorCancellation;
    private string? _activeRunId;
    private CancellationTokenSource? _workflowCancellation;
    private readonly DiagnosticLogger _diagnostics;
    private readonly RuntimeHealthMonitor _healthMonitor;
    private RuntimeHealthSnapshot? _lastHealth;
    private readonly DispatcherTimer _healthTimer;

    private static AppComposition Composition => App.ActiveComposition
        ?? throw new InvalidOperationException("Composition applicative indisponible.");

    private static WorkflowEngine? LiveEngine
    {
        get => Composition.WorkflowEngines.Current;
        set => Composition.WorkflowEngines.Current = value;
    }

    public MainWindow()
    {
        InitializeComponent();
        _diagnostics = Composition.Diagnostics;
        _ldPlayerManager = Composition.LdPlayer;
        _ldPlayerCapture = Composition.LdPlayerCapture;
        _healthMonitor = Composition.Health;
        _diagnostics.EntryWritten += (_, entry) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsLoaded) AppendOutput($"[{entry.Level}] {entry.Source}: {entry.Message}");
        }));
        _healthTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _healthTimer.Tick += (_, _) => UpdateHealth();
        _healthTimer.Start();
        _diagnostics.Write(DiagnosticLevel.Information, "application", "Centre de contrôle démarré.");
    }

    private void UpdateHealth()
    {
        var snapshot = _healthMonitor.Capture(null);
        _lastHealth = snapshot;
        if (_runtimeProcess is not null) snapshot = _healthMonitor.Capture(_runtimeProcess);
        _lastHealth = snapshot;
        HealthStatusText.Text = snapshot.ProcessAvailable
            ? $"Python PID {snapshot.ProcessId} · RAM {FormatBytes(snapshot.WorkingSetBytes)} · CPU {(snapshot.CpuPercent?.ToString("F1") ?? "—")}% · {snapshot.Status}"
            : snapshot.Status;
    }

    private System.Diagnostics.Process? _runtimeProcess;
    private static string FormatBytes(long? value) => value is null ? "—" : $"{value.Value / 1024d / 1024d:F0} Mo";

    private async void ShowDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Rapport JSON (*.json)|*.json", FileName = $"okscript-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.json" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await new DiagnosticReportExporter(_diagnostics).ExportAsync(dialog.FileName, _lastHealth);
            AppendOutput("Rapport de diagnostic exporté : " + dialog.FileName);
        }
        catch (Exception ex) { _diagnostics.Write(DiagnosticLevel.Error, "diagnostics-export", ex.Message, ex); }
    }

    private async void CheckConnection_Click(object sender, RoutedEventArgs e)
    {
        CheckConnectionButton.IsEnabled = false;
        RuntimeStatusText.Text = "Recherche…";
        RuntimeDetailsText.Text = "Lecture du fichier de connexion et initialisation MCP.";
        var projectPath = Environment.GetEnvironmentVariable("OK_SCRIPT_PROJECT");
        if (string.IsNullOrWhiteSpace(projectPath) || !Directory.Exists(projectPath))
        {
            SetRuntimeStatus("Non configuré", "Définir OK_SCRIPT_PROJECT vers le dossier du projet Python ok-script.");
            CheckConnectionButton.IsEnabled = true;
            return;
        }

        try
        {
            var info = await _reader.ReadLatestAsync(projectPath!, "logs/mcp/connections");
            if (info is null)
            {
                SetRuntimeStatus("Déconnecté", "Aucun fichier de connexion MCP valide trouvé.");
                return;
            }
            if (_mcpClient is not null) await _mcpClient.DisposeAsync();
            try { _runtimeProcess = System.Diagnostics.Process.GetProcessById(info.ProcessId); }
            catch (ArgumentException) { _runtimeProcess = null; }
            _mcpClient = new McpClient(info);
            _diagnostics.Write(DiagnosticLevel.Information, "mcp", $"Connexion candidate détectée pour PID {info.ProcessId}.", processId: info.ProcessId);
            var server = await _mcpClient.InitializeAsync();
            var tools = await _mcpClient.ListToolsAsync();
            _taskService = new OkScriptTaskService(_mcpClient);
            _runService = new OkScriptRunService(_taskService);
            _deviceService = new McpDeviceService(_mcpClient);
            var workflowWorkers = new List<IWorkflowWorker>
            {
                new OkScriptTaskWorkflowWorker(_runService, _taskService),
                new LdPlayerAdbWorkflowWorker(new AdbInputService(_ldPlayerManager), _ldPlayerCapture)
            };
            if (tools.Any(t => t.Name == "analyze_image"))
            {
                _visionService = new VisionService(_mcpClient);
                workflowWorkers.Add(new VisionAnalysisWorkflowWorker(_visionService));
            }
            else _visionService = null;
            LiveEngine = new WorkflowEngine(new WorkerManager(workflowWorkers));
            var serverLabel = server?.Name is { Length: > 0 } serverName ? serverName : "serveur MCP";
            SetRuntimeStatus("Connecté", $"{serverLabel} · PID {info.ProcessId}\n{tools.Count} outils disponibles : {string.Join(", ", tools.Select(t => t.Name))}");
            _diagnostics.Write(DiagnosticLevel.Information, "mcp", $"Connexion MCP établie : {tools.Count} outils.", processId: info.ProcessId);
            OutputTextBox.Text = "Connexion MCP établie." + Environment.NewLine + "Outils : " + string.Join(", ", tools.Select(t => t.Name));
        }
        catch (Exception ex)
        {
            _diagnostics.Write(DiagnosticLevel.Error, "mcp-connect", ex.Message, ex);
            SetRuntimeStatus("Erreur MCP", ex.Message);
            _taskService = null;
            _runService = null;
            _visionService = null;
            if (_mcpClient is not null) { await _mcpClient.DisposeAsync(); _mcpClient = null; }
        }
        finally { CheckConnectionButton.IsEnabled = true; }
    }

    private async void ListTasks_Click(object sender, RoutedEventArgs e)
    {
        var taskService = _taskService;
        if (taskService is null) { AppendOutput("Connectez d'abord le runtime MCP."); return; }
        try
        {
            var result = await taskService.ListTasksAsync();
            AppendOutput("Tâches enregistrées dans le runtime :");
            AppendOutput(McpResultReader.ToDisplayText(result));
        }
        catch (Exception ex) { AppendOutput("Impossible de lister les tâches : " + ex.Message); }
    }

    private async void RunTask_Click(object sender, RoutedEventArgs e)
    {
        var runService = _runService;
        if (runService is null) { AppendOutput("Connectez d'abord le runtime MCP."); return; }
        var path = TaskPathTextBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path) || !path.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
        {
            AppendOutput("Chemin invalide : indiquez un fichier .py existant avec un chemin absolu.");
            return;
        }
        if (_activeRunId is not null) { AppendOutput("Une exécution est déjà suivie. Attendez son état terminal."); return; }

        try
        {
            SetRunState("Soumission…", "loading");
            var record = await runService.StartTaskAsync(path);
            _activeRunId = record.RunId;
            StopTaskButton.IsEnabled = !record.IsTerminal;
            AppendOutput($"Run créé : {record.RunId}\nÉtat initial : {record.State}\nPhase : {record.Phase ?? "—"}");
            if (!record.IsTerminal) StartMonitoring(record.RunId);
            else { _activeRunId = null; ShowRunRecord(record); }
        }
        catch (Exception ex) { SetRunState("Échec du lancement", "error"); AppendOutput(ex.Message); _activeRunId = null; }
    }

    private async void StopTask_Click(object sender, RoutedEventArgs e)
    {
        var runService = _runService;
        var runId = _activeRunId;
        if (runService is null || runId is null) return;
        StopTaskButton.IsEnabled = false;
        try
        {
            var result = await runService.StopAsync(runId);
            AppendOutput("Demande d'arrêt envoyée. L'arrêt est coopératif ; attendez l'état terminal.");
            AppendOutput(McpResultReader.ToDisplayText(result));
        }
        catch (Exception ex) { AppendOutput("Erreur lors de l'arrêt : " + ex.Message); StopTaskButton.IsEnabled = true; }
    }



    private void SelectWorkflow_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Workflow JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) WorkflowPathTextBox.Text = dialog.FileName;
    }

    private void OpenGraphEditor_Click(object sender, RoutedEventArgs e)
    {
        var editor = new OkScript.App.Views.WorkflowGraphEditor(WorkflowPathTextBox.Text.Trim().Trim('"')) { Owner = this };
        editor.Show();
    }

    private void OpenScheduler_Click(object sender, RoutedEventArgs e)
    {
        var scheduler = new OkScript.App.Views.SchedulerWindow(Composition.Scheduler) { Owner = this };
        scheduler.Show();
    }

    private async void RunWorkflow_Click(object sender, RoutedEventArgs e)
    {
        var engine = LiveEngine;
        var path = WorkflowPathTextBox.Text.Trim().Trim('"');
        if (engine is null) { AppendOutput("Connectez d'abord le runtime MCP."); return; }
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        { AppendOutput("Sélectionnez un fichier workflow JSON existant avec un chemin absolu."); return; }
        if (_workflowCancellation is not null) { AppendOutput("Un workflow est déjà actif."); return; }

        _workflowCancellation = CancellationTokenSource.CreateLinkedTokenSource(Composition.StoppingToken);
        RunWorkflowButton.IsEnabled = false;
        CancelWorkflowButton.IsEnabled = true;
        try
        {
            var definition = await WorkflowDefinitionLoader.LoadAsync(path, _workflowCancellation.Token);
            var progress = new Progress<(string StepId, string State, int Attempt)>(p =>
                AppendOutput($"Workflow · {p.StepId} · {p.State} · tentative {p.Attempt}"));
            var result = await engine.ExecuteAsync(definition, progress, _workflowCancellation.Token);
            AppendOutput($"Workflow '{result.WorkflowName}' terminé : {result.State}");
            foreach (var step in result.Steps)
                AppendOutput($"  {step.StepId}: {step.State}, tentatives={step.Attempts}, run={step.RunId ?? "—"}{(step.Error is null ? "" : ", erreur=" + step.Error)}");
        }
        catch (OperationCanceledException) { AppendOutput("Workflow annulé ou délai dépassé."); }
        catch (Exception ex) { AppendOutput("Erreur workflow : " + ex.Message); }
        finally
        {
            _workflowCancellation.Dispose();
            _workflowCancellation = null;
            RunWorkflowButton.IsEnabled = true;
            CancelWorkflowButton.IsEnabled = false;
        }
    }

    private void CancelWorkflow_Click(object sender, RoutedEventArgs e)
    {
        _workflowCancellation?.Cancel();
        CancelWorkflowButton.IsEnabled = false;
    }

    private async void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        var service = _deviceService;
        if (service is null)
        {
            AppendOutput("Connectez d'abord le runtime MCP.");
            return;
        }

        RefreshDevicesButton.IsEnabled = false;
        try
        {
            // The refresh tool schedules the source DeviceManager refresh.
            await service.RefreshDevicesAsync();
            await Task.Delay(700);
            var devices = await service.ListDevicesAsync();
            DevicesListBox.ItemsSource = devices;
            AppendOutput($"Inventaire périphériques : {devices.Count} élément(s).");
        }
        catch (Exception ex) { AppendOutput("Inventaire indisponible : " + ex.Message); }
        finally { RefreshDevicesButton.IsEnabled = true; }
    }

    private void OpenLdPlayerDashboard_Click(object sender, RoutedEventArgs e)
    {
        var dashboard = new LdPlayerDashboardWindow(_ldPlayerManager, _ldPlayerCapture, _diagnostics, _visionService)
        {
            Owner = this
        };
        dashboard.Show();
    }

    private async void DetectLdPlayer_Click(object sender, RoutedEventArgs e)
    {
        DetectLdPlayerButton.IsEnabled = false;
        try
        {
            var instances = await _ldPlayerManager.DetectAsync();
            LdPlayerListBox.ItemsSource = instances;
            AppendOutput($"LDPlayer : {instances.Count} instance(s) détectée(s).");
            foreach (var instance in instances)
                AppendOutput($"Index {instance.Index} · fenêtre 0x{instance.WindowHandle:X} · PID {instance.ProcessId} · ADB {instance.AdbSerial ?? "non associé"}");
        }
        catch (Exception ex) { AppendOutput("Détection LDPlayer impossible : " + ex.Message); }
        finally { DetectLdPlayerButton.IsEnabled = true; }
    }

    private void ArrangeLdPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (LdPlayerListBox.ItemsSource is not IEnumerable<LdPlayerInstance> instances)
        { AppendOutput("Détectez d'abord les instances LDPlayer."); return; }
        var area = SystemParameters.WorkArea;
        var arranged = _ldPlayerManager.ArrangeGrid(instances.ToArray(), (int)area.Width, (int)area.Height, columns: 2, originX: (int)area.Left, originY: (int)area.Top);
        AppendOutput($"Organisation des fenêtres : {arranged} fenêtre(s) déplacée(s). Les instances sans handle valide sont ignorées.");
    }

    private async void CaptureLdPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (LdPlayerListBox.SelectedItem is not LdPlayerInstance instance)
        { AppendOutput("Sélectionnez une instance LDPlayer démarrée."); return; }
        if (string.IsNullOrWhiteSpace(instance.AdbSerial))
        { AppendOutput("Aucun identifiant ADB n'a pu être associé à cette instance. Aucune capture effectuée."); return; }
        CaptureLdPlayerButton.IsEnabled = false;
        try
        {
            var path = await _ldPlayerCapture.CaptureAsync(instance.AdbSerial);
            AppendOutput($"Capture individuelle de {instance.Title} ({instance.AdbSerial}) : {path}");
        }
        catch (Exception ex) { AppendOutput("Capture LDPlayer impossible : " + ex.Message); }
        finally { CaptureLdPlayerButton.IsEnabled = true; }
    }

    private async void CaptureTarget_Click(object sender, RoutedEventArgs e)
    {
        var service = _deviceService;
        if (service is null) { AppendOutput("Connectez d'abord le runtime MCP."); return; }
        CaptureButton.IsEnabled = false;
        try
        {
            var result = await service.CaptureConfiguredTargetAsync();
            AppendOutput("Capture de la cible configurée :");
            AppendOutput(McpResultReader.ToDisplayText(result));
        }
        catch (Exception ex) { AppendOutput("Capture impossible : " + ex.Message); }
        finally { CaptureButton.IsEnabled = true; }
    }

    private void StartMonitoring(string runId)
    {
        _healthTimer.Stop();
        _diagnostics.Write(DiagnosticLevel.Information, "application", "Fermeture du centre de contrôle.");
        _workflowCancellation?.Cancel();
        _monitorCancellation?.Cancel();
        _monitorCancellation?.Dispose();
        _monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(Composition.StoppingToken);
        _ = MonitorRunAsync(runId, _monitorCancellation.Token);
    }

    private async Task MonitorRunAsync(string runId, CancellationToken cancellationToken)
    {
        var runService = _runService;
        if (runService is null) return;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var record = await runService.GetStatusAsync(runId, cancellationToken);
                ShowRunRecord(record);
                if (record.IsTerminal)
                {
                    _activeRunId = null;
                    StopTaskButton.IsEnabled = false;
                    return;
                }
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            RunStateText.Text = "Erreur de supervision";
            AppendOutput("Le suivi MCP a échoué : " + ex.Message);
            StopTaskButton.IsEnabled = _activeRunId is not null;
            // Keep the run id: the remote run may still be active and must not be duplicated.
        }
    }

    private void ShowRunRecord(McpRunRecord record)
    {
        RunStateText.Text = $"{record.State} · {record.RunId}";
        RunPhaseText.Text = record.Phase ?? string.Empty;
        StopTaskButton.IsEnabled = !record.IsTerminal;
        if (record.IsTerminal)
        {
            AppendOutput($"Exécution terminée : {record.State}");
            if (!string.IsNullOrWhiteSpace(record.Error)) AppendOutput("Erreur : " + record.Error);
            if (!string.IsNullOrWhiteSpace(record.LogPath)) AppendOutput("Journal : " + record.LogPath);
            if (record.Result is { } result && result.ValueKind != System.Text.Json.JsonValueKind.Null)
                AppendOutput("Résultat : " + result.ToString());
        }
    }

    private void SetRuntimeStatus(string status, string details)
    { RuntimeStatusText.Text = status; RuntimeDetailsText.Text = details; }

    private void SetRunState(string state, string phase)
    { RunStateText.Text = state; RunPhaseText.Text = phase; }

    private void AppendOutput(string text)
    { OutputTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}"); OutputTextBox.ScrollToEnd(); }

    protected override async void OnClosed(EventArgs e)
    {
        _healthTimer.Stop();
        _diagnostics.Write(DiagnosticLevel.Information, "application", "Fermeture du centre de contrôle.");
        _workflowCancellation?.Cancel();
        _monitorCancellation?.Cancel();
        _monitorCancellation?.Dispose();
        if (_mcpClient is not null) await _mcpClient.DisposeAsync();
        _runtimeProcess?.Dispose();
        if (App.ActiveComposition is { } composition && composition.WorkflowEngines.Current is { } engine)
        {
            composition.WorkflowEngines.Current = null;
            try { await engine.DisposeAsync(); }
            catch { /* central stop releases remaining services */ }
        }
        base.OnClosed(e);
    }
}
