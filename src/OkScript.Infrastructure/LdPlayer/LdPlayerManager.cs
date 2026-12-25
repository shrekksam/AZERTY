using System.Globalization;

namespace OkScript.Infrastructure.LdPlayer;

/// <summary>Inventory and window mapping based on the official LDPlayer ldconsole list2 output.</summary>
public sealed class LdPlayerManager
{
    private readonly LdPlayerOptions _options;
    private readonly LdPlayerWindowService _windows;
    public LdPlayerManager(LdPlayerOptions? options = null, LdPlayerWindowService? windows = null)
    { _options = options ?? new LdPlayerOptions(); _windows = windows ?? new LdPlayerWindowService(); }

    public async Task<IReadOnlyList<LdPlayerInstance>> DetectAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("La détection des fenêtres LDPlayer nécessite Windows.");
        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.ProcessTimeoutSeconds, 2, 120));
        var result = await ExternalProcessRunner.RunAsync(_options.ResolveConsole(), ["list2"], timeout, cancellationToken);
        if (!result.Success) throw new InvalidOperationException("ldconsole list2 a échoué : " + SafeError(result.StandardError));
        var rows = ParseList2(result.StandardOutput);
        var mapped = new List<LdPlayerInstance>(rows.Count);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? serial = null;
            if (row.AndroidStarted)
            {
                try
                {
                    var adb = await ExternalProcessRunner.RunAsync(_options.ResolveConsole(),
                        ["adb", "--index", row.Index.ToString(CultureInfo.InvariantCulture), "--command", "get-serialno"], timeout, cancellationToken);
                    if (adb.Success) serial = adb.StandardOutput.Trim().Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                    if (serial is not null && (serial.Equals("unknown", StringComparison.OrdinalIgnoreCase) || serial.Contains("error", StringComparison.OrdinalIgnoreCase))) serial = null;
                }
                catch (Exception ex) when (ex is TimeoutException or InvalidOperationException) { }
            }
            mapped.Add(row with { AdbSerial = serial, WindowBounds = _windows.GetBounds(row.WindowHandle) });
        }
        return mapped;
    }

    public IReadOnlyList<LdPlayerInstance> ParseList2(string output)
    {
        var result = new List<LdPlayerInstance>();
        foreach (var line in output.Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split(',');
            if (fields.Length < 7 || !int.TryParse(fields[0], out var index)) continue;
            var title = fields[1];
            var top = ParseHandle(fields[2]); var bind = ParseHandle(fields[3]);
            var started = fields[4] is "1" or "true" or "True";
            int.TryParse(fields[5], out var pid); int.TryParse(fields[6], out var vboxPid);
            result.Add(new LdPlayerInstance(index, title, top, bind, started, pid, vboxPid));
        }
        return result;
    }

    public int ArrangeGrid(IReadOnlyList<LdPlayerInstance> instances, int workAreaWidth, int workAreaHeight, int columns = 2, int originX = 0, int originY = 0)
    {
        if (workAreaWidth <= 0 || workAreaHeight <= 0) throw new ArgumentOutOfRangeException(nameof(workAreaWidth));
        if (columns is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(columns));
        var active = instances.Where(x => x.WindowHandle != 0 && x.AndroidStarted).ToArray();
        if (active.Length == 0) return 0;
        var rows = (int)Math.Ceiling(active.Length / (double)columns);
        var cellWidth = Math.Max(320, workAreaWidth / columns);
        var cellHeight = Math.Max(240, workAreaHeight / rows);
        var arranged = 0;
        for (var i = 0; i < active.Length; i++)
        {
            var x = originX + (i % columns) * cellWidth;
            var y = originY + (i / columns) * cellHeight;
            if (_windows.Arrange(active[i], x, y, cellWidth, cellHeight)) arranged++;
        }
        return arranged;
    }

    public async Task<AdbCommandResult> ExecuteAdbAsync(string serial, IEnumerable<string> arguments, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serial)) throw new ArgumentException("Identifiant ADB requis.", nameof(serial));
        var args = new List<string> { "-s", serial }; args.AddRange(arguments);
        return await ExternalProcessRunner.RunAsync(_options.ResolveAdb(), args,
            TimeSpan.FromSeconds(Math.Clamp(_options.ProcessTimeoutSeconds, 2, 120)), cancellationToken);
    }

    private static long ParseHandle(string value)
    {
        value = value.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && long.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)) return hex;
        if (long.TryParse(value, out var dec)) return dec;
        return 0;
    }
    private static string SafeError(string value) => string.IsNullOrWhiteSpace(value) ? "aucun détail fourni" : value.Trim();
}
