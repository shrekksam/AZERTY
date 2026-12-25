using System.Windows;
using OkScript.App.Composition;
using OkScript.App.Views;

namespace OkScript.App.Services;

/// <summary>WPF window presenter: creates the application windows and tracks their lifetime.</summary>
public sealed class WpfWindowPresenter : IWindowPresenter
{
    private readonly AppComposition _composition;
    private readonly Dictionary<string, Window> _windows = new(StringComparer.Ordinal);

    public WpfWindowPresenter(AppComposition composition)
        => _composition = composition ?? throw new ArgumentNullException(nameof(composition));

    public bool IsOpen(string windowKey) => _windows.TryGetValue(windowKey, out var window) && window.IsLoaded;

    public void Activate(string windowKey)
    {
        if (!_windows.TryGetValue(windowKey, out var window)) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public void Open(string windowKey, string? argument)
    {
        var owner = System.Windows.Application.Current?.MainWindow;
        var window = windowKey switch
        {
            WindowNavigationService.DashboardKey => (Window)new LdPlayerDashboardWindow(
                _composition.LdPlayer, _composition.LdPlayerCapture, _composition.Diagnostics, _composition.Mcp.Vision),
            WindowNavigationService.WorkflowEditorKey => new WorkflowGraphEditor(argument ?? string.Empty),
            WindowNavigationService.SchedulerKey => new SchedulerWindow(_composition.Scheduler),
            _ => throw new NotSupportedException($"Ecran '{windowKey}' non disponible dans cette version.")
        };

        if (owner is not null && !ReferenceEquals(owner, window)) window.Owner = owner;
        _windows[windowKey] = window;
        window.Closed += (_, _) =>
        {
            if (_windows.TryGetValue(windowKey, out var current) && ReferenceEquals(current, window))
                _windows.Remove(windowKey);
        };
        window.Show();
    }
}
