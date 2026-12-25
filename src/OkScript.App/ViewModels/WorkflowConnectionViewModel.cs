using System.ComponentModel;
using OkScript.Application.Editing;

namespace OkScript.App.ViewModels;

/// <summary>Presents one connection as a line between source and target node ports.</summary>
public sealed class WorkflowConnectionViewModel : INotifyPropertyChanged, IDisposable
{
    private const double NodeWidth = 170;
    private const double InputOffsetY = 30;
    private const double OutputOffsetY = 66;
    private const double PortRowHeight = 18;

    private readonly WorkflowNodeViewModel? _source;
    private readonly WorkflowNodeViewModel? _target;

    public WorkflowConnectionViewModel(GraphEditorConnection connection, Func<string, WorkflowNodeViewModel?> findNode)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(findNode);
        Model = connection;
        SourceNodeId = connection.SourceNodeId;
        SourcePort = connection.SourcePort;
        TargetNodeId = connection.TargetNodeId;
        TargetPort = connection.TargetPort;
        _source = findNode(connection.SourceNodeId);
        _target = findNode(connection.TargetNodeId);
        if (_source is not null) _source.PropertyChanged += OnNodeChanged;
        if (_target is not null) _target.PropertyChanged += OnNodeChanged;
    }

    public GraphEditorConnection Model { get; }
    public string SourceNodeId { get; }
    public string SourcePort { get; }
    public string TargetNodeId { get; }
    public string TargetPort { get; }

    public double StartX => _source is null ? 0 : _source.X + NodeWidth;
    public double StartY
    {
        get
        {
            if (_source is null) return 0;
            var index = Math.Max(0, IndexOfPort(_source.OutputPorts, SourcePort));
            return _source.Y + OutputOffsetY + index * PortRowHeight;
        }
    }
    public double EndX => _target is null ? 0 : _target.X;
    public double EndY => _target is null ? 0 : _target.Y + InputOffsetY;

    public override string ToString() => $"{SourceNodeId}.{SourcePort} -> {TargetNodeId}.{TargetPort}";

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Dispose()
    {
        if (_source is not null) _source.PropertyChanged -= OnNodeChanged;
        if (_target is not null) _target.PropertyChanged -= OnNodeChanged;
    }

    private static int IndexOfPort(IReadOnlyList<string> ports, string port)
    {
        for (var i = 0; i < ports.Count; i++)
            if (ports[i].Equals(port, StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }

    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(WorkflowNodeViewModel.X) or nameof(WorkflowNodeViewModel.Y))) return;
        Raise(nameof(StartX));
        Raise(nameof(StartY));
        Raise(nameof(EndX));
        Raise(nameof(EndY));
    }

    private void Raise(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
