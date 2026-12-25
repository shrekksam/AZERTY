using System.Text.Json;
using OkScript.Infrastructure.Security;

namespace OkScript.Infrastructure.Diagnostics;

public enum DiagnosticLevel { Trace, Information, Warning, Error, Critical }
public sealed record DiagnosticEntry(DateTimeOffset Timestamp, DiagnosticLevel Level, string Source, string Message, int? ProcessId = null, string? ExceptionType = null);

/// <summary>Append-only JSONL logger with bounded file size and centralized secret redaction.</summary>
public sealed class DiagnosticLogger
{
    private readonly string _directory;
    private readonly long _maxBytes;
    private readonly ISensitiveDataRedactor _redactor;
    private readonly object _gate = new();
    private readonly JsonSerializerOptions _json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public DiagnosticLogger(string directory, long maxBytes = 5 * 1024 * 1024, ISensitiveDataRedactor? redactor = null)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Log directory is required.", nameof(directory));
        if (maxBytes < 64 * 1024) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        _directory = Path.GetFullPath(directory); _maxBytes = maxBytes;
        _redactor = redactor ?? new SensitiveDataRedactor();
        Directory.CreateDirectory(_directory);
    }

    public string CurrentLogPath => Path.Combine(_directory, "diagnostics.jsonl");
    public event EventHandler<DiagnosticEntry>? EntryWritten;

    public void Write(DiagnosticLevel level, string source, string message, Exception? exception = null, int? processId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        var safeMessage = _redactor.Redact(message ?? string.Empty);
        var entry = new DiagnosticEntry(DateTimeOffset.UtcNow, level, source, safeMessage, processId, exception?.GetType().FullName);
        lock (_gate)
        {
            Directory.CreateDirectory(_directory);
            var path = CurrentLogPath;
            if (File.Exists(path) && new FileInfo(path).Length >= _maxBytes)
            {
                var previous = Path.Combine(_directory, "diagnostics.previous.jsonl");
                if (File.Exists(previous)) File.Delete(previous);
                File.Move(path, previous);
            }
            File.AppendAllText(path, JsonSerializer.Serialize(entry, _json) + Environment.NewLine);
        }
        EntryWritten?.Invoke(this, entry);
    }

    public IReadOnlyList<DiagnosticEntry> ReadRecent(int maxEntries = 500)
    {
        if (maxEntries is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        lock (_gate)
        {
            if (!File.Exists(CurrentLogPath)) return Array.Empty<DiagnosticEntry>();
            return File.ReadLines(CurrentLogPath).Reverse().Take(maxEntries)
                .Select(line => { try { return JsonSerializer.Deserialize<DiagnosticEntry>(line, _json); } catch { return null; } })
                .Where(x => x is not null).Cast<DiagnosticEntry>().ToArray();
        }
    }

}
