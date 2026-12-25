using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using OkScript.App.ViewModels;

namespace OkScript.App.Views;

public partial class WorkflowGraphEditor : Window
{
    private readonly WorkflowGraphEditorViewModel _viewModel;
    private WorkflowNodeViewModel? _dragNode;
    private Point _dragOffset;

    public WorkflowGraphEditor(string? workflowPath = null)
    {
        InitializeComponent();
        _viewModel = new WorkflowGraphEditorViewModel();
        DataContext = _viewModel;
        Closed += (_, _) => _viewModel.Dispose();
        if (!string.IsNullOrWhiteSpace(workflowPath))
            _viewModel.LoadFile(workflowPath);
    }

    public WorkflowGraphEditorViewModel ViewModel => _viewModel;

    private void AddBlock_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string type })
        {
            try { _viewModel.AddNode(type); }
            catch { /* message déjà positionné dans le view model */ }
        }
    }

    private void DeleteNode_Click(object sender, RoutedEventArgs e) => _viewModel.DeleteSelectedNode();

    private void Connect_Click(object sender, RoutedEventArgs e) => _viewModel.ConnectSelected();

    private void Disconnect_Click(object sender, RoutedEventArgs e) => _viewModel.DisconnectSelected();

    private void ApplyNode_Click(object sender, RoutedEventArgs e) => _viewModel.ApplySelectedNode();

    private async void Validate_Click(object sender, RoutedEventArgs e) => await _viewModel.ValidateAsync();

    private void ResetStates_Click(object sender, RoutedEventArgs e) => _viewModel.ResetStates();

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Workflow JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) _viewModel.LoadFile(dialog.FileName);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Workflow JSON (*.json)|*.json", AddExtension = true, DefaultExt = ".json", FileName = "workflow.json" };
        if (dialog.ShowDialog(this) == true) _viewModel.SaveFile(dialog.FileName);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Node_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: WorkflowNodeViewModel node } element) return;
        _viewModel.SelectedNode = node;
        var position = e.GetPosition(CanvasArea);
        _dragOffset = new Point(position.X - node.X, position.Y - node.Y);
        _dragNode = node;
        element.CaptureMouse();
        e.Handled = true;
    }

    private void Node_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragNode is null || e.LeftButton != MouseButtonState.Pressed) return;
        var position = e.GetPosition(CanvasArea);
        _dragNode.X = Math.Max(0, Math.Round(position.X - _dragOffset.X));
        _dragNode.Y = Math.Max(0, Math.Round(position.Y - _dragOffset.Y));
        _viewModel.NodeMoved(_dragNode);
    }

    private void Node_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element) element.ReleaseMouseCapture();
        _dragNode = null;
    }
}
