using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using OkScript.App.Scheduling;
using OkScript.Application.Scheduling;
using OkScript.Application.Workflows;

namespace OkScript.App.Views;

public sealed record SchedulerScheduleRow(
    string ScheduleId, string Name, string Trigger, string Priority, string Enabled, string NextRun, string LastStatus, string Workflow);

public sealed record SchedulerJobRow(
    string JobId, string Status, string ScheduleId, string Workflow, string Device, string Priority,
    string ScheduledFor, string Started, string Finished, string ExecutionId, string Error);

public partial class SchedulerWindow : Window
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);
    private readonly SchedulerService _service;
    private readonly DispatcherTimer _timer;
    private int _ticking;
    private IReadOnlyList<ScheduleDefinition> _schedules = [];
    private IReadOnlyList<ScheduledJob> _jobs = [];
    private string? _selectedScheduleId;

    public SchedulerWindow(Func<WorkflowEngine?> workflowEngineProvider)
    {
        _service = new SchedulerService(workflowEngineProvider);
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TickInterval };
        _timer.Tick += async (_, _) => await TickSafeAsync();
        Loaded += SchedulerWindow_Loaded;
        Closed += SchedulerWindow_Closed;
    }

    private async void SchedulerWindow_Loaded(object sender, RoutedEventArgs e)
    {
        AllowRealExecutionCheck.IsChecked = false;
        _service.AllowRealExecution = false;
        try
        {
            await _service.InitializeAsync();
            AppendOutput($"Base : {_service.DatabasePath}");
            AppendOutput("Planificateur initialisé. Mode aperçu : aucune exécution réelle sans autorisation.");
            await RefreshAsync();
            UpdateHeader();
            _timer.Start();
        }
        catch (Exception ex)
        {
            SetStatus("Initialisation impossible : " + ex.Message);
        }
    }

    private void SchedulerWindow_Closed(object? sender, EventArgs e)
    {
        _timer.Stop();
    }

    private async Task TickSafeAsync()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try
        {
            await _service.TickAsync();
            await _service.WhenIdleAsync();
            await RefreshAsync();
            UpdateHeader();
        }
        catch (Exception ex)
        {
            SetStatus("Erreur planificateur : " + ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _ticking, 0);
        }
    }

    private async Task RefreshAsync()
    {
        try
        {
            _schedules = await _service.GetSchedulesAsync();
            _jobs = await _service.GetJobsAsync();
            var selectedId = _selectedScheduleId;
            SchedulesGrid.ItemsSource = _schedules.Select(ToRow).ToList();
            JobsGrid.ItemsSource = _jobs.Select(ToRow).ToList();
            if (selectedId is not null)
            {
                var index = _schedules.ToList().FindIndex(s => s.ScheduleId.Equals(selectedId, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) SchedulesGrid.SelectedIndex = index;
            }
        }
        catch (Exception ex)
        {
            SetStatus("Lecture impossible : " + ex.Message);
        }
    }

    private void UpdateHeader()
    {
        var state = _service.Engine.IsPaused ? "En pause" : "Actif";
        var lastTick = _service.Engine.LastTickAt?.ToLocalTime().ToString("HH:mm:ss") ?? "—";
        var pending = _jobs.Count(j => j.Status.Equals(JobStatus.Pending, StringComparison.OrdinalIgnoreCase));
        var blocked = _jobs.Count(j => j.Status.Equals(JobStatus.Blocked, StringComparison.OrdinalIgnoreCase));
        var running = _jobs.Count(j => j.Status.Equals(JobStatus.Running, StringComparison.OrdinalIgnoreCase));
        SchedulerStateText.Text =
            $"{state} · dernière passe {lastTick} · en attente {pending} · bloqués {blocked} · en cours {running} · base {_service.DatabasePath}";
        PauseResumeButton.Content = _service.Engine.IsPaused ? "Reprendre" : "Pause";
    }

    private static SchedulerScheduleRow ToRow(ScheduleDefinition schedule) => new(
        schedule.ScheduleId,
        schedule.Name,
        ScheduleTrigger.Describe(schedule.TriggerType, schedule.TriggerConfigJson),
        JobPriority.Label(schedule.Priority),
        schedule.Enabled ? "Oui" : "Non",
        schedule.NextRunAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "—",
        schedule.LastStatus ?? "—",
        WorkflowLabel(schedule.WorkflowPath));

    private static SchedulerJobRow ToRow(ScheduledJob job) => new(
        job.JobId,
        job.Status,
        job.ScheduleId ?? "—",
        job.WorkflowName ?? WorkflowLabel(job.WorkflowPath),
        job.DeviceSerial ?? "—",
        JobPriority.Label(job.Priority),
        job.ScheduledFor.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
        job.StartedAt?.ToLocalTime().ToString("HH:mm:ss") ?? "—",
        job.FinishedAt?.ToLocalTime().ToString("HH:mm:ss") ?? "—",
        job.ExecutionId ?? "—",
        job.Error ?? string.Empty);

    private static string WorkflowLabel(string path)
    {
        var name = Path.GetFileName(path);
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }

    // ---- header actions ----------------------------------------------------

    private void AllowRealExecution_Changed(object sender, RoutedEventArgs e)
    {
        if (_service is null) return; // during InitializeComponent
        _service.AllowRealExecution = AllowRealExecutionCheck.IsChecked == true;
        AppendOutput(_service.AllowRealExecution
            ? "Exécution réelle autorisée pour cette fenêtre."
            : "Mode aperçu : exécution réelle désactivée.");
    }

    private void PauseResume_Click(object sender, RoutedEventArgs e)
    {
        if (_service.Engine.IsPaused) _service.Engine.Resume();
        else _service.Engine.Pause();
        AppendOutput(_service.Engine.IsPaused ? "Planificateur mis en pause." : "Planificateur repris.");
        UpdateHeader();
    }

    private async void TickNow_Click(object sender, RoutedEventArgs e)
    {
        await TickSafeAsync();
        AppendOutput("Passe manuelle terminée.");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
        UpdateHeader();
        AppendOutput("Listes actualisées.");
    }

    // ---- schedule form -----------------------------------------------------

    private void NewSchedule_Click(object sender, RoutedEventArgs e)
    {
        _selectedScheduleId = null;
        SchedulesGrid.SelectedIndex = -1;
        ScheduleIdText.IsEnabled = true;
        ScheduleIdText.Text = "sched-" + Guid.NewGuid().ToString("N")[..8];
        NameText.Text = string.Empty;
        WorkflowPathText.Text = string.Empty;
        TriggerTypeCombo.SelectedIndex = 1;
        TriggerConfigText.Text = "{\"interval_minutes\":30}";
        DeviceText.Text = string.Empty;
        DependsOnText.Text = string.Empty;
        PriorityCombo.SelectedIndex = 1;
        EnabledCheck.IsChecked = true;
        SetStatus("Nouvel horaire : complétez les champs puis enregistrez.");
    }

    private void TriggerTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TriggerConfigText is null) return; // fires during InitializeComponent
        TriggerConfigText.Text = SelectedTriggerType() switch
        {
            ScheduleTriggerType.Once => $"{{\"at\":\"{DateTimeOffset.Now.AddHours(1):yyyy-MM-ddTHH:mm:sszzz}\"}}",
            ScheduleTriggerType.Daily => "{\"time\":\"08:30\"}",
            _ => "{\"interval_minutes\":30}"
        };
    }

    private string SelectedTriggerType() =>
        (TriggerTypeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? ScheduleTriggerType.Interval;

    private void SchedulesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SchedulesGrid.SelectedItem is not SchedulerScheduleRow row) return;
        var schedule = _schedules.FirstOrDefault(s => s.ScheduleId.Equals(row.ScheduleId, StringComparison.OrdinalIgnoreCase));
        if (schedule is null) return;
        _selectedScheduleId = schedule.ScheduleId;
        ScheduleIdText.IsEnabled = false;
        ScheduleIdText.Text = schedule.ScheduleId;
        NameText.Text = schedule.Name;
        WorkflowPathText.Text = schedule.WorkflowPath;
        TriggerTypeCombo.SelectedIndex = schedule.TriggerType.Trim().ToLowerInvariant() switch
        {
            ScheduleTriggerType.Once => 0,
            ScheduleTriggerType.Daily => 2,
            _ => 1
        };
        TriggerConfigText.Text = schedule.TriggerConfigJson;
        DeviceText.Text = schedule.DeviceSerial ?? string.Empty;
        DependsOnText.Text = string.Join(", ", schedule.DependsOn);
        PriorityCombo.SelectedIndex = schedule.Priority >= JobPriority.High ? 2 : schedule.Priority <= JobPriority.Low ? 0 : 1;
        EnabledCheck.IsChecked = schedule.Enabled;
    }

    private void BrowseWorkflow_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Workflow JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) WorkflowPathText.Text = dialog.FileName;
    }

    private async void SaveSchedule_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var id = ScheduleIdText.Text.Trim();
            var existing = _schedules.FirstOrDefault(s => s.ScheduleId.Equals(id, StringComparison.OrdinalIgnoreCase));
            var triggerType = SelectedTriggerType();
            var triggerConfig = ScheduleTrigger.ValidateConfig(triggerType, TriggerConfigText.Text.Trim());
            var schedule = new ScheduleDefinition
            {
                ScheduleId = id,
                Name = NameText.Text.Trim(),
                WorkflowPath = WorkflowPathText.Text.Trim().Trim('"'),
                TriggerType = triggerType,
                TriggerConfigJson = triggerConfig,
                Priority = PriorityCombo.SelectedIndex switch { 0 => JobPriority.Low, 2 => JobPriority.High, _ => JobPriority.Normal },
                DependsOn = DependsOnText.Text
                    .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                DeviceSerial = string.IsNullOrWhiteSpace(DeviceText.Text) ? null : DeviceText.Text.Trim(),
                Enabled = EnabledCheck.IsChecked == true,
                NextRunAt = existing is not null &&
                            existing.TriggerType.Equals(triggerType, StringComparison.OrdinalIgnoreCase) &&
                            existing.TriggerConfigJson == triggerConfig &&
                            existing.Enabled == (EnabledCheck.IsChecked == true)
                    ? existing.NextRunAt
                    : null,
                LastRunAt = existing?.LastRunAt,
                LastStatus = existing?.LastStatus,
                CreatedAt = existing?.CreatedAt ?? DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await _service.SaveScheduleAsync(schedule);
            _selectedScheduleId = schedule.ScheduleId;
            SetStatus($"Horaire enregistré : {schedule.ScheduleId} ({schedule.Name}).");
            AppendOutput($"Horaire enregistré : {schedule.ScheduleId} ({schedule.Name}).");
            await RefreshAsync();
            UpdateHeader();
        }
        catch (Exception ex)
        {
            SetStatus("Enregistrement impossible : " + ex.Message);
            AppendOutput("Enregistrement impossible : " + ex.Message);
        }
    }

    private async void DeleteSchedule_Click(object sender, RoutedEventArgs e)
    {
        if (SchedulesGrid.SelectedItem is not SchedulerScheduleRow row)
        {
            SetStatus("Sélectionnez un horaire à supprimer.");
            return;
        }
        if (MessageBox.Show(this, $"Supprimer l'horaire « {row.Name} » ({row.ScheduleId}) ?", "Planificateur",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var deleted = await _service.DeleteScheduleAsync(row.ScheduleId);
            SetStatus(deleted ? $"Horaire supprimé : {row.ScheduleId}." : $"Horaire déjà absent : {row.ScheduleId}.");
            AppendOutput(deleted ? $"Horaire supprimé : {row.ScheduleId}." : $"Horaire déjà absent : {row.ScheduleId}.");
            _selectedScheduleId = null;
            await RefreshAsync();
            UpdateHeader();
        }
        catch (Exception ex)
        {
            SetStatus("Suppression impossible : " + ex.Message);
        }
    }

    // ---- job actions -------------------------------------------------------

    private async void CancelJob_Click(object sender, RoutedEventArgs e)
    {
        if (JobsGrid.SelectedItem is not SchedulerJobRow row)
        {
            SetStatus("Sélectionnez une tâche à annuler.");
            return;
        }
        var accepted = await _service.CancelJobAsync(row.JobId);
        AppendOutput(accepted ? $"Annulation demandée : {row.JobId}." : $"Annulation refusée (tâche déjà terminée ou absente) : {row.JobId}.");
        await _service.WhenIdleAsync();
        await RefreshAsync();
        UpdateHeader();
    }

    private async void RunNow_Click(object sender, RoutedEventArgs e)
    {
        if (JobsGrid.SelectedItem is not SchedulerJobRow row)
        {
            SetStatus("Sélectionnez une tâche en attente.");
            return;
        }
        var accepted = await _service.RunNowAsync(row.JobId);
        AppendOutput(accepted ? $"Tâche avancée à maintenant : {row.JobId}." : $"Exécution immédiate refusée (tâche non en attente) : {row.JobId}.");
        if (accepted) await TickSafeAsync();
        else { await RefreshAsync(); UpdateHeader(); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---- helpers -----------------------------------------------------------

    private void SetStatus(string text) => StatusText.Text = text;

    private void AppendOutput(string text)
    {
        OutputTextBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}{Environment.NewLine}");
        OutputTextBox.ScrollToEnd();
    }
}
