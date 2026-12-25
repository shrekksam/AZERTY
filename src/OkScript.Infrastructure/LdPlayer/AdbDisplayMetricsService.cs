using System.Text.RegularExpressions;

namespace OkScript.Infrastructure.LdPlayer;

public sealed record AdbDisplayMetrics(int Width, int Height);

/// <summary>Reads physical Android display size for one explicit ADB serial.</summary>
public sealed class AdbDisplayMetricsService(LdPlayerManager manager)
{
    private readonly LdPlayerManager _manager = manager ?? throw new ArgumentNullException(nameof(manager));
    private static readonly Regex SizePattern = new(@"(?:Physical|Override) size:\s*(\d+)x(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public async Task<AdbDisplayMetrics> GetAsync(string serial, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serial)) throw new ArgumentException("Serial ADB obligatoire.", nameof(serial));
        var result = await _manager.ExecuteAdbAsync(serial, ["shell", "wm", "size"], cancellationToken).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException("Lecture de résolution ADB impossible : " + result.StandardError);
        var matches = SizePattern.Matches(result.StandardOutput);
        if (matches.Count == 0) throw new InvalidDataException("Résolution Android non reconnue dans wm size.");
        var match = matches[^1];
        return new AdbDisplayMetrics(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
    }
}
