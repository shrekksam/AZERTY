using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using OkScript.Application.Editing;
using OkScript.Application.Execution;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.App.ViewModels;

public sealed record BlockPaletteItem(string Label, string Type);

/// <summary>WPF-facing view model. All graph logic lives in WorkflowGraphEditorModel (Application).</summary>
public sealed class WorkflowGraphEditorViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly WorkflowGraphEditorModel _model = new();
    private WorkflowNodeViewModel? _selectedNode;
    private WorkflowConnectionViewModel? _selectedConnection;
    private string _workflowName = "Nouveau workflow";
    private string _description = string.Empty;
    private string _maxParallelismText = "1";
    private string _editId = "-";
    private string _editName = string.Empty;
    private string _editX = "0";
    private string _editY = "0";
    private string _editConfigurationJson = "{}";
    private string _editState = "idle";
    private string _sourcePort = WorkflowPort.Out;
    private string _targetNodeId = string.Empty;
    private string _statusMessage = "Mode aperçu : l'éditeur ne lance aucune commande ADB ni Python.";
    private string _validationSummary = "Aucune validation exécutée.";
    private double _zoom = 1.0;

    public ObservableCollection<WorkflowNodeViewModel> Nodes { get; } = [];
    public ObservableCollection<WorkflowConnectionViewModel> Connections { get; } = [];
    public ObservableCollection<string> SourcePorts { get; } = [];
    public ObservableCollection<string> ValidationIssues { get; } = [];
    public IReadOnlyList<BlockPaletteItem> Palette { get; } =
    [
        new("Début", WorkflowNodeType.Start),
        new("Fin", WorkflowNodeType.End),
        new("ADB", WorkflowNodeType.AdbAction),
        new("Tâche", WorkflowNodeType.OkScriptTask),
        new("Vision", WorkflowNodeType.VisionAnalyze),
        new("IF", WorkflowNodeType.If),
        new("LOOP", WorkflowNodeType.Loop),
        new("WAIT", WorkflowNodeType.Wait),
        new("VERIFY", WorkflowNodeType.Verify)
    ];

    public string WorkflowName
    {
        get => _workflowName;
        set { if (_workflowName == value) return; _workflowName = value ?? string.Empty; Raise(nameof(WorkflowName)); }
    }
    public string Description
    {
        get => _description;
        set { if (_description == value) return; _description = value ?? string.Empty; Raise(nameof(Description)); }
    }
    public string MaxParallelismText
    {
        get => _maxParallelismText;
        set { if (_maxParallelismText == value) return; _maxParallelismText = value ?? string.Empty; Raise(nameof(MaxParallelismText)); }
    }
    public double Zoom
    {
        get => _zoom;
        set
        {
            var clamped = Math.Clamp(value, 0.4, 2.0);
            if (Math.Abs(_zoom - clamped) < 0.001) return;
            _zoom = clamped;
            Raise(nameof(Zoom));
        }
    }
    public string StatusMessage
    {
        get => _statusMessage;
        set { if (_statusMessage == value) return; _statusMessage = value ?? string.Empty; Raise(nameof(StatusMessage)); }
    }
    public string ValidationSummary
    {
        get => _validationSummary;
        set { if (_validationSummary == value) return; _validationSummary = value ?? string.Empty; Raise(nameof(ValidationSummary)); }
    }
    public string EditId
    {
        get => _editId;
        private set { if (_editId == value) return; _editId = value; Raise(nameof(EditId)); }
    }
    public string EditName
    {
        get => _editName;
        set { if (_editName == value) return; _editName = value ?? string.Empty; Raise(nameof(EditName)); }
    }
    public string EditX
    {
        get => _editX;
        set { if (_editX == value) return; _editX = value ?? string.Empty; Raise(nameof(EditX)); }
    }
    public string EditY
    {
        get => _editY;
        set { if (_editY == value) return; _editY = value ?? string.Empty; Raise(nameof(EditY)); }
    }
    public string EditConfigurationJson
    {
        get => _editConfigurationJson;
        set { if (_editConfigurationJson == value) return; _editConfigurationJson = value ?? string.Empty; Raise(nameof(EditConfigurationJson)); }
    }
    public string EditState
    {
        get => _editState;
        private set { if (_editState == value) return; _editState = value; Raise(nameof(EditState)); }
    }
    public string SourcePort
    {
        get => _sourcePort;
        set { if (_sourcePort == value) return; _sourcePort = value ?? string.Empty; Raise(nameof(SourcePort)); }
    }
    public string TargetNodeId
    {
        get => _targetNodeId;
        set { if (_targetNodeId == value) return; _targetNodeId = value ?? string.Empty; Raise(nameof(TargetNodeId)); }
    }

    public WorkflowNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (ReferenceEquals(_selectedNode, value)) return;
            _selectedNode = value;
            Raise(nameof(SelectedNode));
            LoadFormFromSelectedNode();
        }
    }

    public WorkflowConnectionViewModel? SelectedConnection
    {
        get => _selectedConnection;
        set { if (ReferenceEquals(_selectedConnection, value)) return; _selectedConnection = value; Raise(nameof(SelectedConnection)); }
    }

    public WorkflowNodeViewModel AddNode(string type)
    {
        try
        {
            var x = 60 + Nodes.Count % 4 * 230;
            var y = 60 + Nodes.Count / 4 * 150;
            var node = _model.AddNode(type, x, y);
            var viewModel = new WorkflowNodeViewModel(node);
            Nodes.Add(viewModel);
            SelectedNode = viewModel;
            StatusMessage = $"Bloc '{type}' ajouté : {node.Id}.";
            return viewModel;
        }
        catch (Exception ex)
        {
            StatusMessage = "Ajout impossible : " + ex.Message;
            throw;
        }
    }

    public void DeleteSelectedNode()
    {
        var node = SelectedNode;
        if (node is null)
        {
            StatusMessage = "Sélectionnez un noeud à supprimer.";
            return;
        }
        if (!_model.RemoveNode(node.Id))
        {
            StatusMessage = "Noeud introuvable.";
            return;
        }
        Nodes.Remove(node);
        var removed = Connections.Where(c =>
            c.SourceNodeId.Equals(node.Id, StringComparison.OrdinalIgnoreCase) ||
            c.TargetNodeId.Equals(node.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var connection in removed)
        {
            Connections.Remove(connection);
            connection.Dispose();
        }
        SelectedNode = null;
        if (SelectedConnection is not null && removed.Contains(SelectedConnection)) SelectedConnection = null;
        StatusMessage = $"Noeud '{node.Id}' supprimé.";
    }

    public void NodeMoved(WorkflowNodeViewModel node)
    {
        try
        {
            _model.MoveNode(node.Id, node.X, node.Y);
        }
        catch (Exception ex)
        {
            StatusMessage = "Déplacement impossible : " + ex.Message;
        }
    }

    public void ApplySelectedNode()
    {
        var node = SelectedNode;
        if (node is null)
        {
            StatusMessage = "Sélectionnez un noeud.";
            return;
        }
        try
        {
            if (!double.TryParse(EditX, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(EditY, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                throw new InvalidDataException("X et Y doivent être des nombres.");
            var updated = _model.UpdateNode(node.Id, EditName, x, y, EditConfigurationJson);
            node.Apply(updated);
            EditState = updated.State;
            StatusMessage = "Propriétés appliquées.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Application impossible : " + ex.Message;
        }
    }

    public void ConnectSelected()
    {
        var source = SelectedNode;
        if (source is null)
        {
            StatusMessage = "Sélectionnez le noeud source.";
            return;
        }
        if (string.IsNullOrWhiteSpace(TargetNodeId))
        {
            StatusMessage = "Choisissez le noeud cible.";
            return;
        }
        try
        {
            var connection = _model.Connect(source.Id, SourcePort, TargetNodeId, WorkflowPort.In);
            var viewModel = new WorkflowConnectionViewModel(connection, FindNode);
            Connections.Add(viewModel);
            SelectedConnection = viewModel;
            StatusMessage = $"Connexion créée : {connection.SourceNodeId}.{connection.SourcePort} -> {connection.TargetNodeId}.{connection.TargetPort}.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Connexion impossible : " + ex.Message;
        }
    }

    public void DisconnectSelected()
    {
        var connection = SelectedConnection;
        if (connection is null)
        {
            StatusMessage = "Sélectionnez une connexion.";
            return;
        }
        _model.Disconnect(connection.Model);
        Connections.Remove(connection);
        connection.Dispose();
        SelectedConnection = null;
        StatusMessage = "Connexion supprimée.";
    }

    public async Task ValidateAsync()
    {
        SyncHeaderToModel();
        try
        {
            var issues = await _model.ValidateAsync().ConfigureAwait(true);
            ValidationIssues.Clear();
            foreach (var issue in issues)
                ValidationIssues.Add($"{issue.Code} : {issue.Message}");
            ValidationSummary = issues.Count == 0 ? "Graphe valide." : $"{issues.Count} problème(s) détecté(s).";
            StatusMessage = ValidationSummary;
        }
        catch (Exception ex)
        {
            ValidationSummary = "Validation impossible.";
            StatusMessage = "Validation impossible : " + ex.Message;
        }
    }

    public string ToJson()
    {
        SyncHeaderToModel();
        return _model.ToJson();
    }

    public bool LoadFromJson(string json)
    {
        try
        {
            _model.LoadFromJson(json);
            SyncFromModel();
            StatusMessage = "Workflow chargé.";
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = "Chargement impossible : " + ex.Message;
            return false;
        }
    }

    public bool LoadFile(string path)
    {
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException("Fichier workflow introuvable.", path);
            return LoadFromJson(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            StatusMessage = "Ouverture impossible : " + ex.Message;
            return false;
        }
    }

    public bool SaveFile(string path)
    {
        try
        {
            if (SelectedNode is not null) ApplySelectedNode();
            var json = ToJson();
            File.WriteAllText(path, json);
            StatusMessage = "Workflow enregistré : " + path;
            return true;
        }
        catch (Exception ex)
        {
            StatusMessage = "Enregistrement impossible : " + ex.Message;
            return false;
        }
    }

    public void ApplyExecutionResult(WorkflowExecutionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        _model.ApplyExecutionResult(result);
        foreach (var node in Nodes)
        {
            var modelNode = _model.Nodes.FirstOrDefault(n => n.Id.Equals(node.Id, StringComparison.OrdinalIgnoreCase));
            if (modelNode is not null) node.State = modelNode.State;
        }
        StatusMessage = result.Success
            ? "Exécution réussie : noeud final coloré en vert."
            : $"Exécution en échec ({result.ErrorCode ?? "ERREUR"}) : {result.Message}";
    }

    public void ResetStates()
    {
        _model.ResetStates();
        foreach (var node in Nodes) node.State = "idle";
        StatusMessage = "États d'exécution réinitialisés.";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Dispose()
    {
        foreach (var connection in Connections) connection.Dispose();
        Connections.Clear();
    }

    private WorkflowNodeViewModel? FindNode(string id) =>
        Nodes.FirstOrDefault(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private void SyncHeaderToModel()
    {
        _model.WorkflowName = WorkflowName;
        _model.Description = Description;
        if (!int.TryParse(MaxParallelismText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parallelism) ||
            parallelism is < 1 or > 8)
            throw new InvalidDataException("max_parallelism doit être un entier entre 1 et 8.");
        _model.MaxParallelism = parallelism;
    }

    private void SyncFromModel()
    {
        foreach (var connection in Connections) connection.Dispose();
        Connections.Clear();
        Nodes.Clear();
        SelectedNode = null;
        SelectedConnection = null;

        WorkflowName = _model.WorkflowName;
        Description = _model.Description;
        MaxParallelismText = _model.MaxParallelism.ToString(CultureInfo.InvariantCulture);
        foreach (var node in _model.Nodes)
            Nodes.Add(new WorkflowNodeViewModel(node));
        foreach (var connection in _model.Connections)
            Connections.Add(new WorkflowConnectionViewModel(connection, FindNode));
        SourcePorts.Clear();
        ValidationIssues.Clear();
        ValidationSummary = "Aucune validation exécutée.";
        Raise(nameof(Nodes));
        Raise(nameof(Connections));
    }

    private void LoadFormFromSelectedNode()
    {
        if (SelectedNode is null)
        {
            EditId = "-";
            EditName = string.Empty;
            EditX = "0";
            EditY = "0";
            EditConfigurationJson = "{}";
            EditState = "idle";
            SourcePorts.Clear();
            return;
        }
        EditId = SelectedNode.Id;
        EditName = SelectedNode.Name;
        EditX = SelectedNode.X.ToString("0.#", CultureInfo.InvariantCulture);
        EditY = SelectedNode.Y.ToString("0.#", CultureInfo.InvariantCulture);
        EditConfigurationJson = SelectedNode.ConfigurationJson;
        EditState = SelectedNode.State;
        SourcePorts.Clear();
        foreach (var port in SelectedNode.OutputPorts) SourcePorts.Add(port);
        SourcePort = SourcePorts.FirstOrDefault() ?? WorkflowPort.Out;
        if (string.IsNullOrWhiteSpace(TargetNodeId) || TargetNodeId.Equals(SelectedNode.Id, StringComparison.OrdinalIgnoreCase))
            TargetNodeId = Nodes.FirstOrDefault(n => !n.Id.Equals(SelectedNode.Id, StringComparison.OrdinalIgnoreCase))?.Id ?? string.Empty;
    }

    private void Raise(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
