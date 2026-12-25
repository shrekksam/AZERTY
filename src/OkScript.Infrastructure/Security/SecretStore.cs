using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OkScript.Infrastructure.Security;

/// <summary>
/// Local secret store: every value is protected by <see cref="ISecretProtector"/> before it is
/// written to disk and the file never contains plaintext secrets.
/// </summary>
public sealed class SecretStore
{
    private static readonly Regex NamePattern = new("^[A-Za-z0-9_.-]{1,128}$", RegexOptions.Compiled);
    private readonly string _filePath;
    private readonly ISecretProtector _protector;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, string> _entries = new(StringComparer.Ordinal);
    private bool _loaded;

    public SecretStore(string filePath, ISecretProtector protector)
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Le chemin du coffre est obligatoire.", nameof(filePath));
        _filePath = Path.GetFullPath(filePath);
        _protector = protector ?? throw new ArgumentNullException(nameof(protector));
    }

    public string FilePath => _filePath;

    public static string GetDefaultFilePath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OkScriptHybrid", "secrets", "secrets.dat");

    public async Task SetAsync(string name, string secret, CancellationToken cancellationToken = default)
    {
        ValidateName(name);
        if (string.IsNullOrEmpty(secret)) throw new ArgumentException("Le secret est vide.", nameof(secret));
        var protectedBytes = _protector.Protect(Encoding.UTF8.GetBytes(secret));
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            _entries[name] = Convert.ToBase64String(protectedBytes);
            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Returns the plaintext secret, or null when absent or unreadable (tampered or other context).</summary>
    public async Task<string?> TryGetAsync(string name, CancellationToken cancellationToken = default)
    {
        ValidateName(name);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (!_entries.TryGetValue(name, out var protectedText)) return null;
            try { return Encoding.UTF8.GetString(_protector.Unprotect(Convert.FromBase64String(protectedText))); }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException) { return null; }
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> RemoveAsync(string name, CancellationToken cancellationToken = default)
    {
        ValidateName(name);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (!_entries.Remove(name)) return false;
            await SaveAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            return _entries.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray();
        }
        finally { _gate.Release(); }
    }

    private static void ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !NamePattern.IsMatch(name))
            throw new ArgumentException("Nom de secret invalide (lettres, chiffres, '_', '-', '.' ; 1 à 128 caractères).", nameof(name));
    }

    private async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        if (_loaded) return;
        if (File.Exists(_filePath))
        {
            var json = await File.ReadAllTextAsync(_filePath, cancellationToken).ConfigureAwait(false);
            StoredSecrets? stored;
            try { stored = JsonSerializer.Deserialize<StoredSecrets>(json); }
            catch (JsonException) { throw new InvalidDataException("Coffre de secrets illisible.", new JsonException("JSON invalide.")); }
            if (stored is null || stored.Version != 1 || stored.Entries is null)
                throw new InvalidDataException("Coffre de secrets illisible ou version non supportée.");
            _entries.Clear();
            foreach (var pair in stored.Entries) _entries[pair.Key] = pair.Value;
        }
        _loaded = true;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new StoredSecrets { Version = 1, Entries = new Dictionary<string, string>(_entries, StringComparer.Ordinal) });
        var temporary = _filePath + ".tmp";
        await File.WriteAllBytesAsync(temporary, payload, cancellationToken).ConfigureAwait(false);
        File.Move(temporary, _filePath, overwrite: true);
    }

    private sealed class StoredSecrets
    {
        public int Version { get; set; }
        public Dictionary<string, string>? Entries { get; set; }
    }
}
