using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OkScript.Application.Workflows;

namespace OkScript.App;

public partial class WorkflowEditorWindow : Window
{
    private readonly ObservableCollection<WorkflowStepRow> _rows = new();
    private string? _currentPath;
    public string? SavedWorkflowPath { get; private set; }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public WorkflowEditorWindow(string? initialPath = null)
    {
        InitializeComponent();
        StepsGrid.ItemsSource = _rows;
        if (!string.IsNullOrWhiteSpace(initialPath) && File.Exists(initialPath))
            LoadFile(initialPath);
        else
            AddStep(new WorkflowStep { Id = "step_1", Worker = "ldplayer-adb", DeviceSerial = "*", Action = "tap", X = 100, Y = 100 });
    }

    private void AddAdbStep_Click(object sender, RoutedEventArgs e)
    {
        var action = (string)((Button)sender).Tag;
        AddStep(new WorkflowStep
        {
            Id = $"step_{_rows.Count + 1}", Worker = "ldplayer-adb", DeviceSerial = "*",
            Action = action, X = action == "tap" ? 100 : null, Y = action == "tap" ? 100 : null,
            X2 = action == "swipe" ? 200 : null, Y2 = action == "swipe" ? 200 : null,
            KeyCode = action == "keyevent" ? 4 : null
        });
    }

    private void AddFileStep_Click(object sender, RoutedEventArgs e)
    {
        var worker = (string)((Button)sender).Tag;
        var dialog = new OpenFileDialog
        {
            Filter = worker == "okscript-task" ? "Scripts Python (*.py)|*.py" : "Images (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        AddStep(new WorkflowStep { Id = $"step_{_rows.Count + 1}", Worker = worker, File = dialog.FileName });
    }

    private void AddStep(WorkflowStep step)
    {
        _rows.Add(WorkflowStepRow.From(step, _rows.Count + 1));
        StepsGrid.SelectedIndex = _rows.Count - 1;
        LoadSelectedIntoForm();
    }

    private void StepsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => LoadSelectedIntoForm();

    private void LoadSelectedIntoForm()
    {
        if (StepsGrid.SelectedItem is not WorkflowStepRow row) return;
        StepIdText.Text = row.Id;
        SelectCombo(WorkerCombo, row.Worker);
        SelectCombo(ActionCombo, row.Action ?? "tap");
        SerialText.Text = row.DeviceSerial ?? "*";
        FileText.Text = row.File;
        XText.Text = row.X?.ToString() ?? "";
        YText.Text = row.Y?.ToString() ?? "";
        X2Text.Text = row.X2?.ToString() ?? "";
        Y2Text.Text = row.Y2?.ToString() ?? "";
        KeyCodeText.Text = row.KeyCode?.ToString() ?? "";
        DurationText.Text = row.DurationMs.ToString();
        TimeoutText.Text = row.TimeoutSeconds.ToString();
        RetriesText.Text = row.Retries.ToString();
        ActionCombo.IsEnabled = row.Worker == "ldplayer-adb";
        SerialText.IsEnabled = row.Worker == "ldplayer-adb";
    }

    private static void SelectCombo(ComboBox combo, string value)
    {
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase));
    }

    private void WorkerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ActionCombo is null) return;
        ActionCombo.IsEnabled = (WorkerCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() == "ldplayer-adb";
    }

    private void ApplyStep_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplySelectedStep();
            StatusText.Text = "Propriétés de l'étape mises à jour.";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void ApplySelectedStep()
    {
        if (StepsGrid.SelectedItem is not WorkflowStepRow row)
            throw new InvalidDataException("Sélectionnez une étape.");
        row.Id = Required(StepIdText.Text, "Identifiant");
        row.Worker = Selected(WorkerCombo, "Worker");
        row.Action = row.Worker == "ldplayer-adb" ? Selected(ActionCombo, "Action") : null;
        row.DeviceSerial = row.Worker == "ldplayer-adb" ? Required(SerialText.Text, "Serial ADB") : null;
        row.File = FileText.Text.Trim();
        row.X = OptionalInt(XText.Text); row.Y = OptionalInt(YText.Text);
        row.X2 = OptionalInt(X2Text.Text); row.Y2 = OptionalInt(Y2Text.Text);
        row.KeyCode = OptionalInt(KeyCodeText.Text);
        row.DurationMs = RequiredInt(DurationText.Text, "Durée");
        row.TimeoutSeconds = RequiredInt(TimeoutText.Text, "Timeout");
        row.Retries = RequiredInt(RetriesText.Text, "Retries");
        StepsGrid.Items.Refresh();
    }

    private void BrowseFile_Click(object sender, RoutedEventArgs e)
    {
        var worker = (WorkerCombo.SelectedItem as ComboBoxItem)?.Content?.ToString();
        var dialog = new OpenFileDialog
        {
            Filter = worker == "okscript-task" ? "Scripts Python (*.py)|*.py|Tous les fichiers (*.*)|*.*" :
                "Images (*.png;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.webp|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) FileText.Text = dialog.FileName;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (StepsGrid.SelectedItem is WorkflowStepRow row) _rows.Remove(row);
        Renumber();
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        var index = StepsGrid.SelectedIndex;
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _rows.Count) return;
        _rows.Move(index, target);
        Renumber();
        StepsGrid.SelectedIndex = target;
    }

    private void Renumber()
    {
        for (var i = 0; i < _rows.Count; i++) _rows[i].Number = i + 1;
        StepsGrid.Items.Refresh();
    }

    private void Validate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplySelectedStepIfAny();
            var definition = BuildDefinition();
            WorkflowDefinitionLoader.Validate(definition);
            StatusText.Text = $"Workflow valide : {definition.Steps.Count} étape(s).";
        }
        catch (Exception ex) { StatusText.Text = "Validation : " + ex.Message; }
    }

    private void ApplySelectedStepIfAny()
    {
        if (StepsGrid.SelectedItem is WorkflowStepRow) ApplySelectedStep();
    }

    private WorkflowDefinition BuildDefinition()
    {
        var parallelism = RequiredInt(ParallelismText.Text, "Parallélisme");
        return new WorkflowDefinition
        {
            Name = Required(WorkflowNameText.Text, "Nom du workflow"),
            Description = DescriptionText.Text,
            MaxParallelism = parallelism,
            Steps = _rows.Select(x => x.ToStep()).ToArray()
        };
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Workflow JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) LoadFile(dialog.FileName);
    }

    private void OpenGraphEditor_Click(object sender, RoutedEventArgs e)
    {
        var editor = new OkScript.App.Views.WorkflowGraphEditor(_currentPath) { Owner = this };
        editor.ShowDialog();
    }

    private void LoadFile(string path)
    {
        var definition = WorkflowDefinitionLoader.LoadAsync(path).GetAwaiter().GetResult();
        WorkflowNameText.Text = definition.Name;
        DescriptionText.Text = definition.Description ?? "";
        ParallelismText.Text = definition.MaxParallelism.ToString();
        _rows.Clear();
        foreach (var step in definition.Steps) _rows.Add(WorkflowStepRow.From(step, _rows.Count + 1));
        Renumber();
        _currentPath = path;
        StatusText.Text = $"Workflow chargé : {Path.GetFileName(path)}.";
        if (_rows.Count > 0) StepsGrid.SelectedIndex = 0;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplySelectedStepIfAny();
            var definition = BuildDefinition();
            WorkflowDefinitionLoader.Validate(definition);
            var dialog = new SaveFileDialog
            {
                Filter = "Workflow JSON (*.json)|*.json",
                FileName = Path.GetFileName(_currentPath ?? "workflow.json"),
                AddExtension = true,
                DefaultExt = ".json"
            };
            if (dialog.ShowDialog(this) != true) return;
            var json = JsonSerializer.Serialize(definition, JsonOptions);
            File.WriteAllText(dialog.FileName, json);
            _currentPath = dialog.FileName;
            SavedWorkflowPath = dialog.FileName;
            StatusText.Text = $"Enregistré : {dialog.FileName}";
        }
        catch (Exception ex) { StatusText.Text = "Enregistrement impossible : " + ex.Message; }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private static string Required(string value, string label) =>
        string.IsNullOrWhiteSpace(value) ? throw new InvalidDataException($"{label} obligatoire.") : value.Trim();

    private static int RequiredInt(string value, string label) =>
        int.TryParse(value, out var number) ? number : throw new InvalidDataException($"{label} doit être un entier.");

    private static int? OptionalInt(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : int.TryParse(value, out var number) ? number : throw new InvalidDataException($"Valeur numérique invalide : {value}");

    private static string Selected(ComboBox combo, string label) =>
        (combo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? throw new InvalidDataException($"{label} obligatoire.");

    private sealed class WorkflowStepRow
    {
        public int Number { get; set; }
        public string Id { get; set; } = "";
        public string Worker { get; set; } = "ldplayer-adb";
        public string? Action { get; set; }
        public string? DeviceSerial { get; set; }
        public string File { get; set; } = "";
        public int? X { get; set; }
        public int? Y { get; set; }
        public int? X2 { get; set; }
        public int? Y2 { get; set; }
        public int? KeyCode { get; set; }
        public int DurationMs { get; set; } = 300;
        public int TimeoutSeconds { get; set; } = 900;
        public int Retries { get; set; }
        public string Target => Worker == "ldplayer-adb" ? DeviceSerial ?? "" : File;
        public void RefreshTarget() { }
        public WorkflowStep ToStep() => new()
        {
            Id = Id, Worker = Worker, Action = Action, DeviceSerial = DeviceSerial, File = File,
            X = X, Y = Y, X2 = X2, Y2 = Y2, KeyCode = KeyCode,
            DurationMs = DurationMs, TimeoutSeconds = TimeoutSeconds, Retries = Retries
        };
        public static WorkflowStepRow From(WorkflowStep step, int number) => new()
        {
            Number = number, Id = step.Id, Worker = step.Worker, Action = step.Action,
            DeviceSerial = step.DeviceSerial, File = step.File, X = step.X, Y = step.Y,
            X2 = step.X2, Y2 = step.Y2, KeyCode = step.KeyCode,
            DurationMs = step.DurationMs, TimeoutSeconds = step.TimeoutSeconds, Retries = step.Retries
        };
    }
}
