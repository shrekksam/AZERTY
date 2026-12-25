using System.Windows;
using System.Windows.Threading;
using OkScript.App.ViewModels;

namespace OkScript.App.Views;

/// <summary>
/// Thin view of the main window: it only forwards user events to <see cref="MainWindowViewModel"/>
/// and copies the view-model state to the controls. No business logic or infrastructure access here.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly DispatcherTimer _healthTimer;
    private bool _closed;

    public MainWindow()
    {
        InitializeComponent();
        var composition = App.ActiveComposition ?? throw new InvalidOperationException("Composition applicative indisponible.");
        _viewModel = composition.CreateMainWindowViewModel();
        _viewModel.StateChanged += OnViewModelStateChanged;
        _viewModel.OutputAppended += OnOutputAppended;
        _healthTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _healthTimer.Tick += (_, _) => RefreshHealth();
        _healthTimer.Start();
        Loaded += (_, _) =>
        {
            ApplyState();
            RefreshHealth();
        };
    }

    private void OnViewModelStateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ApplyState));
            return;
        }
        ApplyState();
    }

    private void OnOutputAppended(object? sender, string line)
    {
        if (_closed) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => AppendOutput(line)));
            return;
        }
        AppendOutput(line);
    }

    private void AppendOutput(string line)
    {
        if (_closed) return;
        OutputTextBox.AppendText(line);
        OutputTextBox.ScrollToEnd();
    }

    private void ApplyState()
    {
        if (_closed) return;
        RuntimeStatusText.Text = _viewModel.RuntimeStatus;
        RuntimeDetailsText.Text = _viewModel.RuntimeDetails;
        CheckConnectionButton.IsEnabled = _viewModel.CanConnect;
        if (!string.Equals(WorkflowPathTextBox.Text, _viewModel.WorkflowPath, StringComparison.Ordinal))
            WorkflowPathTextBox.Text = _viewModel.WorkflowPath;
        RunStateText.Text = _viewModel.RunState;
        RunPhaseText.Text = _viewModel.RunPhase;
        StopTaskButton.IsEnabled = _viewModel.StopEnabled;
        RunWorkflowButton.IsEnabled = _viewModel.RunWorkflowEnabled;
        CancelWorkflowButton.IsEnabled = _viewModel.CancelWorkflowEnabled;
        RefreshDevicesButton.IsEnabled = _viewModel.RefreshDevicesEnabled;
        CaptureButton.IsEnabled = _viewModel.CaptureEnabled;
        DetectLdPlayerButton.IsEnabled = _viewModel.DetectLdPlayerEnabled;
        CaptureLdPlayerButton.IsEnabled = _viewModel.CaptureLdPlayerEnabled;
        if (!ReferenceEquals(DevicesListBox.ItemsSource, _viewModel.Devices))
            DevicesListBox.ItemsSource = _viewModel.Devices;
        if (!ReferenceEquals(LdPlayerListBox.ItemsSource, _viewModel.LdPlayers))
            LdPlayerListBox.ItemsSource = _viewModel.LdPlayers;
        HealthStatusText.Text = _viewModel.HealthText;
    }

    private void RefreshHealth()
    {
        if (_closed) return;
        _viewModel.UpdateHealth();
        HealthStatusText.Text = _viewModel.HealthText;
    }

    private async void CheckConnection_Click(object sender, RoutedEventArgs e) => await _viewModel.ConnectAsync();

    private async void ListTasks_Click(object sender, RoutedEventArgs e) => await _viewModel.ListTasksAsync();

    private async void RunTask_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.TaskPath = TaskPathTextBox.Text;
        await _viewModel.RunTaskAsync();
    }

    private async void StopTask_Click(object sender, RoutedEventArgs e) => await _viewModel.StopTaskAsync();

    private void SelectWorkflow_Click(object sender, RoutedEventArgs e) => _viewModel.SelectWorkflowFile();

    private void OpenGraphEditor_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.WorkflowPath = WorkflowPathTextBox.Text;
        _viewModel.OpenGraphEditor();
    }

    private void OpenScheduler_Click(object sender, RoutedEventArgs e) => _viewModel.OpenScheduler();

    private async void RunWorkflow_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.WorkflowPath = WorkflowPathTextBox.Text;
        await _viewModel.RunWorkflowAsync();
    }

    private void CancelWorkflow_Click(object sender, RoutedEventArgs e) => _viewModel.CancelWorkflow();

    private async void RefreshDevices_Click(object sender, RoutedEventArgs e) => await _viewModel.RefreshDevicesAsync();

    private void OpenLdPlayerDashboard_Click(object sender, RoutedEventArgs e) => _viewModel.OpenDashboard();

    private async void DetectLdPlayer_Click(object sender, RoutedEventArgs e) => await _viewModel.DetectLdPlayerAsync();

    private void ArrangeLdPlayer_Click(object sender, RoutedEventArgs e)
    {
        var area = SystemParameters.WorkArea;
        _viewModel.ArrangeLdPlayer((int)area.Width, (int)area.Height, 2, (int)area.Left, (int)area.Top);
    }

    private async void CaptureLdPlayer_Click(object sender, RoutedEventArgs e) =>
        await _viewModel.CaptureLdPlayerAsync(LdPlayerListBox.SelectedIndex);

    private async void CaptureTarget_Click(object sender, RoutedEventArgs e) => await _viewModel.CaptureTargetAsync();

    private async void ExportDiagnostics_Click(object sender, RoutedEventArgs e) => await _viewModel.ExportDiagnosticsAsync();

    protected override async void OnClosed(EventArgs e)
    {
        _closed = true;
        _healthTimer.Stop();
        _viewModel.StateChanged -= OnViewModelStateChanged;
        _viewModel.OutputAppended -= OnOutputAppended;
        try { await _viewModel.DisposeAsync(); }
        catch { /* central stop releases remaining services */ }
        base.OnClosed(e);
    }
}
