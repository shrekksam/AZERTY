using System.Text.Json;

namespace OkScript.Infrastructure;

public sealed class McpConnectionInfoReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<McpConnectionInfo?> ReadLatestAsync(
        string projectDirectory,
        string relativeDirectory,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.GetFullPath(Path.Combine(projectDirectory, relativeDirectory));
        if (!Directory.Exists(directory))
            return null;

        foreach (var file in Directory.EnumerateFiles(directory, "*.json")
                     .OrderByDescending(File.GetLastWriteTimeUtc))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await using var stream = File.OpenRead(file);
                var info = await JsonSerializer.DeserializeAsync<McpConnectionInfo>(
                    stream, JsonOptions, cancellationToken);

                if (info is null ||
                    string.IsNullOrWhiteSpace(info.Url) ||
                    string.IsNullOrWhiteSpace(info.Token) ||
                    !Uri.TryCreate(info.Url, UriKind.Absolute, out var uri) ||
                    uri.Scheme != Uri.UriSchemeHttp ||
                    !(uri.Host == "127.0.0.1" || uri.Host == "localhost"))
                    continue;

                var expectedProject = Path.GetFullPath(projectDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar);
                var actualProject = Path.GetFullPath(info.ProjectDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar);

                if (!string.Equals(expectedProject, actualProject,
                        OperatingSystem.IsWindows()
                            ? StringComparison.OrdinalIgnoreCase
                            : StringComparison.Ordinal))
                    continue;

                return info;
            }
            catch (IOException) { }
            catch (JsonException) { }
            catch (UnauthorizedAccessException) { }
        }

        return null;
    }
}
