using OkScript.Infrastructure.Diagnostics;

namespace OkScript.App.Services;

/// <summary>Adapter from the diagnostic logger to the view-model log contract.</summary>
public sealed class AppLog : IAppLog
{
    private readonly DiagnosticLogger _logger;

    public AppLog(DiagnosticLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _logger.EntryWritten += (_, entry) =>
            EntryWritten?.Invoke(this, new AppLogEntry(Map(entry.Level), entry.Source, entry.Message));
    }

    public event EventHandler<AppLogEntry>? EntryWritten;

    public void Write(AppLogLevel level, string source, string message, Exception? exception = null) =>
        _logger.Write(Map(level), source, message, exception);

    private static DiagnosticLevel Map(AppLogLevel level) => level switch
    {
        AppLogLevel.Error => DiagnosticLevel.Error,
        AppLogLevel.Warning => DiagnosticLevel.Warning,
        _ => DiagnosticLevel.Information
    };

    private static AppLogLevel Map(DiagnosticLevel level) => level switch
    {
        DiagnosticLevel.Error or DiagnosticLevel.Critical => AppLogLevel.Error,
        DiagnosticLevel.Warning => AppLogLevel.Warning,
        _ => AppLogLevel.Information
    };
}
