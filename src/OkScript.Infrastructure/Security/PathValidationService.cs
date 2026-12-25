namespace OkScript.Infrastructure.Security;

/// <summary>
/// Validates that a path is a fully qualified path inside one of the explicitly allowed
/// directories. Directory traversal ("..", relative paths, sibling prefixes) is refused.
/// </summary>
public sealed class PathValidationService
{
    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
    private static readonly StringComparison Comparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly IReadOnlyList<string> _allowedRoots;

    public PathValidationService(IEnumerable<string> allowedRoots)
    {
        ArgumentNullException.ThrowIfNull(allowedRoots);
        _allowedRoots = allowedRoots
            .Where(root => !string.IsNullOrWhiteSpace(root))
            .Select(NormalizeRoot)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (_allowedRoots.Count == 0)
            throw new ArgumentException("Au moins un répertoire autorisé est requis.", nameof(allowedRoots));
    }

    public IReadOnlyList<string> AllowedRoots => _allowedRoots;

    public bool IsAllowed(string? path) => TryResolve(path, out _);

    /// <summary>Returns the normalized full path, or throws UnauthorizedAccessException.</summary>
    public string EnsureAllowed(string? path)
    {
        if (!TryResolve(path, out var fullPath))
            throw new UnauthorizedAccessException("Chemin refusé : hors des répertoires autorisés ou traversée de répertoire détectée.");
        return fullPath;
    }

    private bool TryResolve(string? path, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;
        var candidate = path.Trim().Trim('"');
        if (candidate.Length == 0 || candidate.Contains('\0')) return false;
        if (!Path.IsPathFullyQualified(candidate)) return false;

        string normalized;
        try { normalized = Path.GetFullPath(candidate); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }

        foreach (var root in _allowedRoots)
        {
            var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (normalized.Equals(root, Comparison) || normalized.StartsWith(prefix, Comparison))
            {
                fullPath = normalized;
                return true;
            }
        }
        return false;
    }

    private static string NormalizeRoot(string root)
    {
        var full = Path.GetFullPath(root.Trim().Trim('"'));
        var trimmed = full.TrimEnd(Separators);
        // A drive root such as "C:\" keeps its separator so prefix comparison works.
        return trimmed.Length == 0 || trimmed.EndsWith(':') ? trimmed + Path.DirectorySeparatorChar : trimmed;
    }
}
