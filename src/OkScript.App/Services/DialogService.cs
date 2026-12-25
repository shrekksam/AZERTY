using System.Windows;
using Microsoft.Win32;

namespace OkScript.App.Services;

/// <summary>WPF implementation of the dialogs used by the main window view model.</summary>
public sealed class DialogService : IDialogService
{
    public string? PickWorkflowFile()
    {
        var dialog = new OpenFileDialog { Filter = "Workflow JSON (*.json)|*.json", CheckFileExists = true };
        return dialog.ShowDialog(System.Windows.Application.Current?.MainWindow) == true ? dialog.FileName : null;
    }

    public string? PickDiagnosticReportPath()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Rapport JSON (*.json)|*.json",
            FileName = $"okscript-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        return dialog.ShowDialog(System.Windows.Application.Current?.MainWindow) == true ? dialog.FileName : null;
    }

    public bool Confirm(string message, string title) =>
        MessageBox.Show(System.Windows.Application.Current?.MainWindow, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
            == MessageBoxResult.Yes;
}
