using OkScript.Infrastructure.Security;

namespace OkScript.Infrastructure.Python;

public sealed record PythonOutputLine(DateTimeOffset Timestamp, string Stream, string Text);

/// <summary>Centralizes Python stdout and stderr in a bounded, secret-masked buffer.</summary>
public sealed class PythonOutputCollector
{
    public const string StdoutStream = "stdout";
    public const string StderrStream = "stderr";
    public const string StderrPrefix = "[stderr] ";

    private readonly object _gate = new();
    private readonly Queue<PythonOutputLine> _lines = new();
    private readonly ISensitiveDataRedactor _redactor;
    private readonly Func<DateTimeOffset> _clock;
    private long _totalCount;

    public PythonOutputCollector(int capacity = 500, ISensitiveDataRedactor? redactor = null, Func<DateTimeOffset>? clock = null)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), "La capacite doit etre au moins 1.");
        Capacity = capacity;
        _redactor = redactor ?? new SensitiveDataRedactor();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public int Capacity { get; }
    public long TotalCount { get { lock (_gate) return _totalCount; } }
    public event EventHandler<PythonOutputLine>? LineCollected;

    /// <summary>Appends a raw launcher line; the <c>[stderr] </c> prefix marks the stderr stream.</summary>
    public void Append(string? rawLine)
    {
        if (string.IsNullOrEmpty(rawLine)) return;
        var isError = rawLine.StartsWith(StderrPrefix, StringComparison.Ordinal);
        var text = isError ? rawLine[StderrPrefix.Length..] : rawLine;
        AppendLine(isError ? StderrStream : StdoutStream, text);
    }

    public void AppendStdout(string? line) => AppendLine(StdoutStream, line);
    public void AppendStderr(string? line) => AppendLine(StderrStream, line);

    private void AppendLine(string stream, string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var line = new PythonOutputLine(_clock(), stream, _redactor.Redact(text));
        lock (_gate)
        {
            _lines.Enqueue(line);
            while (_lines.Count > Capacity) _lines.Dequeue();
            _totalCount++;
        }
        LineCollected?.Invoke(this, line);
    }

    public IReadOnlyList<PythonOutputLine> Snapshot()
    {
        lock (_gate) return _lines.ToArray();
    }

    public void Clear()
    {
        lock (_gate) _lines.Clear();
    }
}
