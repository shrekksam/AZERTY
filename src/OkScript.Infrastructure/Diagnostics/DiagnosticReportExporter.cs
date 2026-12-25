using System.Text;
using System.Text.Json;

namespace OkScript.Infrastructure.Diagnostics;

public sealed class DiagnosticReportExporter(DiagnosticLogger logger)
{
    public async Task ExportAsync(string destinationPath, RuntimeHealthSnapshot? health = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        var report = new { generatedAt = DateTimeOffset.UtcNow, health, entries = logger.ReadRecent(500) };
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var fullPath = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await File.WriteAllTextAsync(fullPath, json, new UTF8Encoding(false), cancellationToken);
    }
}
