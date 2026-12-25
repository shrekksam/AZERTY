using System.ComponentModel;
using OkScript.Application.Editing;
using OkScript.Domain.Workflows;

namespace OkScript.App.ViewModels;

public sealed class WorkflowNodeViewModel : INotifyPropertyChanged
{
    private string _name;
    private string _configurationJson;
    private string _state;
    private double _x;
    private double _y;

    public WorkflowNodeViewModel(GraphEditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Id = node.Id;
        Type = node.Type;
        _name = node.Name;
        _configurationJson = node.ConfigurationJson;
        _state = node.State;
        _x = node.X;
        _y = node.Y;
    }

    public string Id { get; }
    public string Type { get; }
    public string DisplayTitle => string.IsNullOrWhiteSpace(Name) ? Id : Name;
    public IReadOnlyList<string> OutputPorts => WorkflowGraphEditorModel.OutputPortsFor(Type);

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value ?? string.Empty;
            Raise(nameof(Name));
            Raise(nameof(DisplayTitle));
        }
    }

    public string ConfigurationJson
    {
        get => _configurationJson;
        set
        {
            if (_configurationJson == value) return;
            _configurationJson = value ?? "{}";
            Raise(nameof(ConfigurationJson));
        }
    }

    public string State
    {
        get => _state;
        set
        {
            if (_state == value) return;
            _state = value ?? "idle";
            Raise(nameof(State));
        }
    }

    public double X
    {
        get => _x;
        set
        {
            if (Math.Abs(_x - value) < 0.01) return;
            _x = value;
            Raise(nameof(X));
        }
    }

    public double Y
    {
        get => _y;
        set
        {
            if (Math.Abs(_y - value) < 0.01) return;
            _y = value;
            Raise(nameof(Y));
        }
    }

    public void Apply(GraphEditorNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        Name = node.Name;
        ConfigurationJson = node.ConfigurationJson;
        State = node.State;
        X = node.X;
        Y = node.Y;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
