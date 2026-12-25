using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using OkScript.Application.Workflows;
using OkScript.Infrastructure.Diagnostics;
using System.Windows.Threading;
using System.Text;
using OkScript.Infrastructure.LdPlayer;
using OkScript.Infrastructure;

namespace OkScript.App;

public partial class LdPlayerDashboardWindow : Window
{
    private readonly LdPlayerManager _manager;
    private readonly AdbBinaryCaptureService _capture;
    private readonly ObservableCollection<LdPlayerDashboardItem> _items = new();
    private readonly ObservableCollection<DeviceRunProgressItem> _runItems = new();
    private readonly DispatcherTimer _timer;
    private readonly DiagnosticLogger _diagnostics;
    private readonly VisionService? _visionService;
    private string? _yoloModelPath;
    private CancellationTokenSource? _visualCancellation;
    private readonly Dictionary<string, CancellationTokenSource> _visualDeviceCancellations = new(StringComparer.OrdinalIgnoreCase);
    private string? _workflowPath;
    private CancellationTokenSource? _runCancellation;
    private bool _refreshing;
    private bool _autoRefresh = true;

    public LdPlayerDashboardWindow(LdPlayerManager manager, AdbBinaryCaptureService capture, DiagnosticLogger diagnostics, VisionService? visionService = null)
    {
        InitializeComponent();
        _manager = manager;
        _capture = capture;
        _diagnostics = diagnostics;
        _visionService = visionService;
        DeviceRunsGrid.ItemsSource = _runItems;
        InstancesGrid.ItemsSource = _items;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => { _timer.Start(); await RefreshAsync(); };
        Closed += (_, _) => { _timer.Stop(); _runCancellation?.Cancel(); _visualCancellation?.Cancel(); foreach (var cts in _visualDeviceCancellations.Values) cts.Cancel(); };
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_refreshing || !IsLoaded) return;
        _refreshing = true;
        RefreshButton.IsEnabled = false;
        try
        {
            var selectedIndices = InstancesGrid.SelectedItems.Cast<LdPlayerDashboardItem>().Select(x => x.Index).ToHashSet();
            var instances = await _manager.DetectAsync();
            _items.Clear();
            foreach (var instance in instances)
            {
                var item = new LdPlayerDashboardItem(instance);
                _items.Add(item);
                if (selectedIndices.Contains(item.Index)) InstancesGrid.SelectedItems.Add(item);
            }
            StatusText.Text = $"Inventaire actualisé : {instances.Count} instance(s).";
            FooterText.Text = $"Dernière actualisation : {DateTime.Now:HH:mm:ss} · {instances.Count(x => x.AndroidStarted)} Android démarré(s).";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Détection impossible : " + ex.Message;
            FooterText.Text = "Vérifiez le chemin de ldconsole.exe et son accessibilité.";
        }
        finally { RefreshButton.IsEnabled = true; _refreshing = false; }
    }

    private void ToggleAutoRefresh_Click(object sender, RoutedEventArgs e)
    {
        _autoRefresh = !_autoRefresh;
        if (_autoRefresh) _timer.Start(); else _timer.Stop();
        AutoRefreshButton.Content = _autoRefresh ? "Pause actualisation" : "Reprendre actualisation";
        StatusText.Text = _autoRefresh ? "Actualisation automatique activée." : "Actualisation automatique en pause.";
    }

    private void Arrange_Click(object sender, RoutedEventArgs e)
    {
        var instances = _items.Select(x => x.Instance).ToArray();
        var area = SystemParameters.WorkArea;
        var count = _manager.ArrangeGrid(instances, (int)area.Width, (int)area.Height, columns: 2, originX: (int)area.Left, originY: (int)area.Top);
        StatusText.Text = $"Organisation terminée : {count} fenêtre(s) déplacée(s).";
    }

    private void InstancesGrid_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateSelectionDisplay();

    private void UpdateSelectionDisplay()
    {
        var selected = InstancesGrid.SelectedItems.Cast<LdPlayerDashboardItem>().ToArray();
        if (selected.Length == 0)
        {
            SelectedTitle.Text = "Aucune sélection"; SelectedSerial.Text = "ADB : —"; SelectedPid.Text = "PID : —";
            CaptureButton.IsEnabled = false; RunMultiWorkflowButton.IsEnabled = false; RunVisualAutomationButton.IsEnabled = false; RunVisualMonitorButton.IsEnabled = false; return;
        }
        SelectedTitle.Text = selected.Length == 1 ? selected[0].Title : $"{selected.Length} instances sélectionnées";
        SelectedSerial.Text = "ADB : " + string.Join(", ", selected.Select(x => x.AdbSerial ?? "non associé"));
        SelectedPid.Text = string.Join(" · ", selected.Select(x => $"#{x.Index} PID {x.ProcessId}"));
        CaptureButton.IsEnabled = selected.Length == 1 && selected[0].AndroidStarted && !string.IsNullOrWhiteSpace(selected[0].AdbSerial);
        RunMultiWorkflowButton.IsEnabled = _runCancellation is null && _visualCancellation is null && selected.All(x => x.AndroidStarted && !string.IsNullOrWhiteSpace(x.AdbSerial)) && !string.IsNullOrWhiteSpace(_workflowPath);
        RunVisualAutomationButton.IsEnabled = _visionService is not null && _visualCancellation is null && _runCancellation is null && _yoloModelPath is not null && selected.All(x => x.AndroidStarted && !string.IsNullOrWhiteSpace(x.AdbSerial));
        RunVisualMonitorButton.IsEnabled = RunVisualAutomationButton.IsEnabled;
    }


    private void OpenWorkflowEditor_Click(object sender, RoutedEventArgs e)
    {
        var editor = new WorkflowEditorWindow(_workflowPath) { Owner = this };
        editor.ShowDialog();
        if (!string.IsNullOrWhiteSpace(editor.SavedWorkflowPath))
        {
            _workflowPath = editor.SavedWorkflowPath;
            WorkflowPathText.Text = _workflowPath;
            StatusText.Text = "Workflow enregistré depuis l'éditeur.";
            UpdateSelectionDisplay();
        }
    }

    private void OpenGraphEditor_Click(object sender, RoutedEventArgs e)
    {
        var editor = new OkScript.App.Views.WorkflowGraphEditor(_workflowPath) { Owner = this };
        editor.ShowDialog();
    }

    private void ChooseWorkflow_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Workflow ADB JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        _workflowPath = dialog.FileName;
        WorkflowPathText.Text = _workflowPath;
        UpdateSelectionDisplay();
    }

    private async void RunMultiWorkflow_Click(object sender, RoutedEventArgs e)
    {
        var selected = InstancesGrid.SelectedItems.Cast<LdPlayerDashboardItem>().ToArray();
        if (selected.Length == 0 || selected.Any(x => !x.AndroidStarted || string.IsNullOrWhiteSpace(x.AdbSerial)))
        { StatusText.Text = "Sélection invalide : chaque instance doit être démarrée et associée à un serial ADB."; return; }
        if (string.IsNullOrWhiteSpace(_workflowPath) || !File.Exists(_workflowPath))
        { StatusText.Text = "Choisissez un fichier workflow JSON."; return; }
        if (_runCancellation is not null) return;

        var serials = selected.Select(x => x.AdbSerial!).ToArray();
        if (serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serials.Length)
        { StatusText.Text = "Serials ADB dupliqués : exécution refusée."; return; }

        _runCancellation = new CancellationTokenSource();
        RunMultiWorkflowButton.IsEnabled = false; RunVisualAutomationButton.IsEnabled = false; CancelMultiWorkflowButton.IsEnabled = true;
        ChooseWorkflowButton.IsEnabled = false; _runItems.Clear();
        foreach (var item in selected)
            _runItems.Add(new DeviceRunProgressItem(item.AdbSerial!, "*", "queued", "En attente"));
        try
        {
            var template = await WorkflowDefinitionLoader.LoadAsync(_workflowPath, _runCancellation.Token);
            if (template.Steps.Any(x => !x.Worker.Equals("ldplayer-adb", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Ce panneau accepte uniquement des étapes ldplayer-adb.");
            if (template.Steps.Any(x => !string.Equals(x.DeviceSerial, "*", StringComparison.Ordinal)))
                throw new InvalidDataException("Dans un workflow modèle multi-appareil, chaque étape doit définir device_serial = \"*\".");

            var expanded = new List<WorkflowStep>();
            foreach (var serial in serials)
                foreach (var step in template.Steps)
                    expanded.Add(step with { Id = $"{step.Id}@{SafeId(serial)}", DeviceSerial = serial });
            var definition = template with { Steps = expanded, MaxParallelism = Math.Min(template.MaxParallelism, serials.Length) };
            WorkflowDefinitionLoader.Validate(definition);

            var worker = new LdPlayerAdbWorkflowWorker(new AdbInputService(_manager), _capture);
            var runner = new MultiDeviceWorkflowRunner(new WorkflowEngine(new WorkerManager([worker])));
            var progress = new InlineProgress<(string DeviceSerial, string StepId, string State)>(p =>
            {
                Dispatcher.Invoke(new Action(() =>
                {
                    var current = _runItems.FirstOrDefault(x => x.DeviceSerial.Equals(p.DeviceSerial, StringComparison.OrdinalIgnoreCase));
                    if (current is null) { current = new DeviceRunProgressItem(p.DeviceSerial, p.StepId, p.State, ""); _runItems.Add(current); }
                    current.StepId = p.StepId; current.State = p.State; current.Detail = p.State == "running" ? "Commande en cours" : p.State;
                }));
                _diagnostics.Write(p.State == "failed" ? DiagnosticLevel.Error : DiagnosticLevel.Information,
                    "multi-device-workflow", $"device={p.DeviceSerial}; step={p.StepId}; state={p.State}");
            });
            StatusText.Text = $"Exécution sur {serials.Length} appareil(s)…";
            var result = await runner.ExecuteDetailedAsync(definition, progress, _runCancellation.Token);
            foreach (var device in result.Devices)
            {
                var row = _runItems.FirstOrDefault(x => x.DeviceSerial.Equals(device.DeviceSerial, StringComparison.OrdinalIgnoreCase));
                if (row is null) { row = new DeviceRunProgressItem(device.DeviceSerial, "*", device.State, ""); _runItems.Add(row); }
                row.State = device.State;
                row.Detail = device.Error ?? $"{device.Steps.Count(s => s.State == "succeeded")}/{device.Steps.Count} étape(s) réussie(s)";
                _diagnostics.Write(device.State == "failed" ? DiagnosticLevel.Error : DiagnosticLevel.Information,
                    "multi-device-result", $"device={device.DeviceSerial}; state={device.State}; detail={row.Detail}");
            }
            var elapsed = result.FinishedAt - result.StartedAt;
            RunSummaryText.Text = $"{result.State.ToUpperInvariant()} · {result.Devices.Count(d => d.State == "succeeded")}/{result.Devices.Count} appareils réussis · {elapsed.TotalSeconds:F1} s";
            StatusText.Text = "Workflow multi-appareil terminé.";
        }
        catch (OperationCanceledException) when (_runCancellation.IsCancellationRequested)
        {
            StatusText.Text = "Annulation demandée ; les commandes ADB en cours sont interrompues de manière coopérative.";
            foreach (var row in _runItems.Where(x => x.State is "queued" or "running")) { row.State = "cancelled"; row.Detail = "Annulé"; }
            _diagnostics.Write(DiagnosticLevel.Warning, "multi-device-workflow", "Exécution multi-appareil annulée.");
        }
        catch (Exception ex)
        {
            StatusText.Text = "Échec du workflow : " + ex.Message;
            _diagnostics.Write(DiagnosticLevel.Error, "multi-device-workflow", ex.Message, ex);
        }
        finally
        {
            _runCancellation.Dispose(); _runCancellation = null;
            CancelMultiWorkflowButton.IsEnabled = false; ChooseWorkflowButton.IsEnabled = true;
            UpdateSelectionDisplay();
        }
    }

    private void CancelMultiWorkflow_Click(object sender, RoutedEventArgs e)
    {
        CancelMultiWorkflowButton.IsEnabled = false;
        _runCancellation?.Cancel();
        _visualCancellation?.Cancel();
    }

    private void CancelSelectedVisualDevice_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceRunsGrid.SelectedItem is not DeviceRunProgressItem row)
        { StatusText.Text = "Sélectionnez une ligne d'appareil dans la grille de progression."; return; }
        if (_visualDeviceCancellations.TryGetValue(row.DeviceSerial, out var source))
        {
            source.Cancel();
            row.State = "stopping"; row.Detail = "Arrêt individuel demandé…";
            _diagnostics.Write(DiagnosticLevel.Warning, "visual-monitor", $"Arrêt individuel demandé pour {row.DeviceSerial}.");
        }
        else StatusText.Text = "L'arrêt individuel est disponible pendant la surveillance visuelle.";
    }

    private static string SafeId(string serial) => Convert.ToHexString(Encoding.UTF8.GetBytes(serial));

    private void ChooseYoloModel_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Modèle YOLO (*.pt;*.onnx;*.engine)|*.pt;*.onnx;*.engine|Tous les fichiers (*.*)|*.*", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        _yoloModelPath = dialog.FileName; YoloModelPathText.Text = dialog.FileName; UpdateSelectionDisplay();
    }

    private async void RunVisualAutomation_Click(object sender, RoutedEventArgs e)
    {
        var selected = InstancesGrid.SelectedItems.Cast<LdPlayerDashboardItem>().ToArray();
        var vision = _visionService;
        if (vision is null) { StatusText.Text = "Connectez le runtime MCP avec l'outil analyze_image disponible."; return; }
        if (selected.Length == 0 || selected.Any(x => !x.AndroidStarted || string.IsNullOrWhiteSpace(x.AdbSerial)))
        { StatusText.Text = "Chaque instance sélectionnée doit être démarrée et avoir un serial ADB."; return; }
        var serials = selected.Select(x => x.AdbSerial!).ToArray();
        if (serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serials.Length)
        { StatusText.Text = "Serials ADB dupliqués : exécution refusée."; return; }
        if (_yoloModelPath is null || !File.Exists(_yoloModelPath)) { StatusText.Text = "Sélectionnez un modèle YOLO local valide."; return; }
        if (!double.TryParse(ConfidenceText.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var confidence) || confidence is < 0 or > 1)
        { StatusText.Text = "La confiance doit être un nombre compris entre 0 et 1 (ex. 0.70)."; return; }
        if (string.IsNullOrWhiteSpace(TargetLabelText.Text)) { StatusText.Text = "Indiquez le libellé de classe YOLO à rechercher."; return; }
        _visualCancellation = new CancellationTokenSource();
        RunVisualAutomationButton.IsEnabled = false; RunVisualMonitorButton.IsEnabled = false; RunMultiWorkflowButton.IsEnabled = false; CancelMultiWorkflowButton.IsEnabled = true;
        _runItems.Clear(); foreach (var serial in serials) _runItems.Add(new DeviceRunProgressItem(serial, "capture/analyse", "queued", "En attente"));
        try
        {
            var service = new VisualAutomationService(_capture, vision, new AdbInputService(_manager), new AdbDisplayMetricsService(_manager));
            var progress = new InlineProgress<VisualDeviceRunResult>(r => Dispatcher.BeginInvoke(new Action(() =>
            {
                var row = _runItems.FirstOrDefault(x => x.DeviceSerial.Equals(r.DeviceSerial, StringComparison.OrdinalIgnoreCase));
                if (row is null) { row = new DeviceRunProgressItem(r.DeviceSerial, "YOLO", r.State, r.Detail); _runItems.Add(row); }
                row.StepId = "capture → YOLO → action"; row.State = r.State;
                row.Detail = r.DetectionLabel is null ? r.Detail : $"{r.DetectionLabel} · {r.Confidence:P1} · ({r.TapX},{r.TapY}) · {r.Detail}";
                _diagnostics.Write(r.State == "failed" ? DiagnosticLevel.Error : DiagnosticLevel.Information, "visual-automation",
                    $"device={r.DeviceSerial}; state={r.State}; label={r.DetectionLabel}; confidence={r.Confidence}; x={r.TapX}; y={r.TapY}; detail={r.Detail}");
            })));
            var allowTap = AllowVisualTapCheckBox.IsChecked == true;
            StatusText.Text = allowTap ? "Analyse YOLO et actions ADB autorisées…" : "Mode aperçu : analyse YOLO sans action tactile…";
            var results = await service.ExecuteOnceAsync(serials, _yoloModelPath, TargetLabelText.Text.Trim(), confidence, allowTap,
                maxParallelism: Math.Min(2, serials.Length), progress: progress, cancellationToken: _visualCancellation.Token);
            RunSummaryText.Text = $"VISION · {results.Count} appareil(s) traité(s) · {results.Count(r => r.State == "tapped")} tap(s) envoyé(s) · {results.Count(r => r.State == "failed")} échec(s)";
            var latestImage = results.FirstOrDefault(r => File.Exists(r.ImagePath))?.ImagePath;
            if (latestImage is not null)
            {
                var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(latestImage); bitmap.EndInit(); bitmap.Freeze(); CapturePreview.Source = bitmap;
                FooterText.Text = "Dernière capture analysée : " + latestImage;
            }
            StatusText.Text = "Cycle visuel terminé. Une seule capture/analyse par appareil a été exécutée.";
        }
        catch (OperationCanceledException) when (_visualCancellation.IsCancellationRequested) { StatusText.Text = "Cycle visuel annulé."; }
        catch (Exception ex) { StatusText.Text = "Échec de l'automatisation visuelle : " + ex.Message; _diagnostics.Write(DiagnosticLevel.Error, "visual-automation", ex.Message, ex); }
        finally
        {
            _visualCancellation.Dispose(); _visualCancellation = null; CancelMultiWorkflowButton.IsEnabled = false; UpdateSelectionDisplay();
        }
    }

    private async void RunVisualMonitor_Click(object sender, RoutedEventArgs e)
    {
        var selected = InstancesGrid.SelectedItems.Cast<LdPlayerDashboardItem>().ToArray();
        var vision = _visionService;
        if (vision is null || selected.Length == 0 || selected.Any(x => !x.AndroidStarted || string.IsNullOrWhiteSpace(x.AdbSerial)))
        { StatusText.Text = "Sélectionnez des appareils démarrés et un runtime vision connecté."; return; }
        var serials = selected.Select(x => x.AdbSerial!).ToArray();
        if (serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serials.Length)
        { StatusText.Text = "Serials ADB dupliqués : surveillance refusée."; return; }
        if (_yoloModelPath is null || !File.Exists(_yoloModelPath)) { StatusText.Text = "Sélectionnez un modèle YOLO local valide."; return; }
        if (!double.TryParse(ConfidenceText.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var confidence) || confidence is < 0 or > 1)
        { StatusText.Text = "La confiance doit être comprise entre 0 et 1."; return; }
        if (!int.TryParse(MonitorIntervalText.Text, out var interval) || !int.TryParse(MonitorMaxActionsText.Text, out var maxActions) ||
            !int.TryParse(MonitorStableText.Text, out var stable) || !int.TryParse(MonitorCooldownText.Text, out var cooldown))
        { StatusText.Text = "Paramètres de surveillance invalides."; return; }
        var allowTap = AllowVisualTapCheckBox.IsChecked == true;
        var policy = new OkScript.Application.Vision.VisualAutomationPolicy(interval, stable, cooldown, maxActions, allowTap, Math.Min(2, serials.Length));
        try { policy.Validate(); } catch (Exception ex) { StatusText.Text = "Politique invalide : " + ex.Message; return; }
        _visualCancellation = new CancellationTokenSource();
        RunVisualAutomationButton.IsEnabled = false; RunVisualMonitorButton.IsEnabled = false; RunMultiWorkflowButton.IsEnabled = false;
        CancelMultiWorkflowButton.IsEnabled = true; CancelSelectedDeviceButton.IsEnabled = true; _runItems.Clear();
        _visualDeviceCancellations.Clear();
        foreach (var serial in serials)
        {
            _runItems.Add(new DeviceRunProgressItem(serial, "surveillance", "queued", "En attente"));
            _visualDeviceCancellations[serial] = new CancellationTokenSource();
        }
        try
        {
            var monitor = new VisualAutomationMonitor(_capture, vision, new AdbInputService(_manager), new AdbDisplayMetricsService(_manager));
            var progress = new InlineProgress<VisualMonitorEvent>(value => Dispatcher.BeginInvoke(new Action(() =>
            {
                var row = _runItems.FirstOrDefault(x => x.DeviceSerial.Equals(value.DeviceSerial, StringComparison.OrdinalIgnoreCase));
                if (row is null) { row = new DeviceRunProgressItem(value.DeviceSerial, "surveillance", value.State, value.Detail); _runItems.Add(row); }
                row.StepId = $"cycle {value.Cycle}"; row.State = value.State;
                row.Detail = value.DetectionLabel is null ? value.Detail : $"{value.DetectionLabel} · {value.Confidence:P1} · ({value.TapX},{value.TapY}) · {value.Detail}";
                _diagnostics.Write(value.State == "tapped" ? DiagnosticLevel.Warning : value.State == "failed" ? DiagnosticLevel.Error : DiagnosticLevel.Information,
                    "visual-monitor", $"device={value.DeviceSerial}; cycle={value.Cycle}; state={value.State}; actions={value.Actions}; class={value.DetectionLabel}; confidence={value.Confidence}; x={value.TapX}; y={value.TapY}");
            })));
            StatusText.Text = allowTap ? "Surveillance continue active : actions bornées et temporisées." : "Surveillance continue en aperçu : aucun tap autorisé.";
            var deviceTokens = _visualDeviceCancellations.ToDictionary(kv => kv.Key, kv => kv.Value.Token, StringComparer.OrdinalIgnoreCase);
            var results = await monitor.RunAsync(serials, _yoloModelPath, TargetLabelText.Text.Trim(), confidence, policy, progress, _visualCancellation.Token, deviceTokens);
            RunSummaryText.Text = $"SURVEILLANCE · {results.Count(x => x.State == "tapped")} tap(s) · {results.Select(x => x.DeviceSerial).Distinct().Count()} appareil(s)";
        }
        catch (OperationCanceledException) when (_visualCancellation.IsCancellationRequested) { StatusText.Text = "Surveillance continue arrêtée."; }
        catch (Exception ex) { StatusText.Text = "Erreur de surveillance : " + ex.Message; _diagnostics.Write(DiagnosticLevel.Error, "visual-monitor", ex.Message, ex); }
        finally
        {
            _visualCancellation.Dispose(); _visualCancellation = null;
            foreach (var cts in _visualDeviceCancellations.Values) cts.Dispose();
            _visualDeviceCancellations.Clear();
            CancelMultiWorkflowButton.IsEnabled = false; CancelSelectedDeviceButton.IsEnabled = false; UpdateSelectionDisplay();
        }
    }

    private async void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (InstancesGrid.SelectedItem is not LdPlayerDashboardItem item || string.IsNullOrWhiteSpace(item.AdbSerial)) return;
        CaptureButton.IsEnabled = false;
        try
        {
            var path = await _capture.CaptureAsync(item.AdbSerial);
            if (!File.Exists(path)) throw new FileNotFoundException("Le service de capture n'a pas produit de fichier.", path);
            var bitmap = new BitmapImage();
            bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.UriSource = new Uri(path); bitmap.EndInit(); bitmap.Freeze();
            CapturePreview.Source = bitmap;
            FooterText.Text = $"Capture de {item.Title} · {DateTime.Now:HH:mm:ss} · {path}";
            StatusText.Text = "Capture réussie.";
        }
        catch (Exception ex) { StatusText.Text = "Capture impossible : " + ex.Message; }
        finally { CaptureButton.IsEnabled = true; }
    }
}

internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}

public sealed class DeviceRunProgressItem : System.ComponentModel.INotifyPropertyChanged
{
    private string _stepId; private string _state; private string _detail;
    public DeviceRunProgressItem(string deviceSerial, string stepId, string state, string detail)
    { DeviceSerial = deviceSerial; _stepId = stepId; _state = state; _detail = detail; }
    public string DeviceSerial { get; }
    public string StepId { get => _stepId; set { _stepId = value; Changed(nameof(StepId)); } }
    public string State { get => _state; set { _state = value; Changed(nameof(State)); } }
    public string Detail { get => _detail; set { _detail = value; Changed(nameof(Detail)); } }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
}

public sealed class LdPlayerDashboardItem
{
    public LdPlayerDashboardItem(LdPlayerInstance instance) => Instance = instance;
    public LdPlayerInstance Instance { get; }
    public int Index => Instance.Index;
    public string Title => Instance.Title;
    public int ProcessId => Instance.ProcessId;
    public string? AdbSerial => Instance.AdbSerial;
    public string? WindowBounds => Instance.WindowBounds;
    public bool AndroidStarted => Instance.AndroidStarted;
    public string AndroidStatus => Instance.AndroidStarted ? "Démarré" : "Arrêté";
}
