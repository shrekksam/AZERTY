using OkScript.Infrastructure.Diagnostics;

namespace OkScript.App.Services;

/// <summary>Exports the diagnostic report (recent log entries and last health snapshot).</summary>
public sealed class DiagnosticExportService(DiagnosticLogger logger, IWorkerHealthMonitor health) : IDiagnosticExportService
{
    private readonly DiagnosticLogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly IWorkerHealthMonitor _health = health ?? throw new ArgumentNullException(nameof(health));

    public Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default) =>
        new DiagnosticReportExporter(_logger).ExportAsync(
            destinationPath, _health.CaptureSnapshot() as RuntimeHealthSnapshot, cancellationToken);
}
