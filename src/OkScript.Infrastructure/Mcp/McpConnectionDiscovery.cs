using System.Text.Json;
using System.Text.RegularExpressions;

namespace OkScript.Infrastructure.Mcp;

/// <summary>One connection file found under <c>logs/mcp/connections/&lt;pid&gt;-&lt;port&gt;.json</c>.</summary>
public sealed record McpConnectionCandidate(
    int ProcessId,
    int Port,
    string FilePath,
    DateTimeOffset ModifiedAt,
    McpConnectionInfo Info);

/// <summary>
/// Dynamic MCP discovery: the port comes from the connection file name <c>&lt;pid&gt;-&lt;port&gt;.json</c>,
/// and the file must carry a loopback HTTP URL with that same port, a Bearer token and the current project.
/// </summary>
public sealed class McpConnectionDiscovery
{
    public const string DefaultRelativeDirectory = "logs/mcp/connections";

    private static readonly Regex FileNamePattern = new(
        @"^(?<pid>\d+)-(?<port>\d+)\.json$", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly string _projectDirectory;
    private readonly string _relativeDirectory;

    public McpConnectionDiscovery(string projectDirectory, string relativeDirectory = DefaultRelativeDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            throw new ArgumentException("Le repertoire du projet est obligatoire.", nameof(projectDirectory));
        if (string.IsNullOrWhiteSpace(relativeDirectory))
            throw new ArgumentException("Le repertoire relatif de connexion est obligatoire.", nameof(relativeDirectory));
        _projectDirectory = Path.GetFullPath(projectDirectory);
        _relativeDirectory = relativeDirectory;
    }

    public string ConnectionDirectory => Path.GetFullPath(Path.Combine(_projectDirectory, _relativeDirectory));

    /// <summary>Lists valid connection files, newest first.</summary>
    public IReadOnlyList<McpConnectionCandidate> Discover()
    {
        var directory = ConnectionDirectory;
        if (!Directory.Exists(directory)) return [];

        var candidates = new List<McpConnectionCandidate>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            var match = FileNamePattern.Match(Path.GetFileName(file));
            if (!match.Success) continue;
            if (!int.TryParse(match.Groups["pid"].Value, out var pid)) continue;
            if (!int.TryParse(match.Groups["port"].Value, out var port)) continue;
            if (pid <= 0 || port is < 1 or > 65535) continue;

            var info = TryRead(file);
            if (info is null) continue;
            if (!Uri.TryCreate(info.Url, UriKind.Absolute, out var uri) || uri.Port != port) continue;

            candidates.Add(new McpConnectionCandidate(pid, port, file, File.GetLastWriteTimeUtc(file), info));
        }

        return candidates
            .OrderByDescending(candidate => candidate.ModifiedAt)
            .ThenByDescending(candidate => candidate.ProcessId)
            .ToArray();
    }

    public McpConnectionCandidate? DiscoverLatest() => Discover().FirstOrDefault();

    public McpConnectionInfo? ReadLatest() => DiscoverLatest()?.Info;

    public Task<McpConnectionInfo?> ReadLatestAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ReadLatest());
    }

    private McpConnectionInfo? TryRead(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var info = JsonSerializer.Deserialize<McpConnectionInfo>(stream, JsonOptions);
            if (info is null) return null;
            if (string.IsNullOrWhiteSpace(info.Url) || string.IsNullOrWhiteSpace(info.Token)) return null;
            if (!Uri.TryCreate(info.Url, UriKind.Absolute, out var uri)) return null;
            if (uri.Scheme != Uri.UriSchemeHttp) return null;
            if (!(uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                  || (System.Net.IPAddress.TryParse(uri.DnsSafeHost, out var ip) && System.Net.IPAddress.IsLoopback(ip))))
                return null;
            if (string.IsNullOrWhiteSpace(info.ProjectDirectory)) return null;

            var expected = _projectDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var actual = Path.GetFullPath(info.ProjectDirectory).TrimEnd(Path.DirectorySeparatorChar);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return string.Equals(expected, actual, comparison) ? info : null;
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
    }
}
