using System.Text.Json;

namespace OkScript.Infrastructure.Serialization;

/// <summary>Detects the schema version of a workflow JSON document without trusting content.</summary>
public static class WorkflowSchemaVersionReader
{
    public const int LegacyVersion = 1;
    public const int CurrentVersion = 2;

    public static bool IsWorkflowDocument(JsonElement document)
    {
        if (document.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in document.EnumerateObject())
        {
            if (property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Equals("nodes", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Equals("steps", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static int ReadVersion(JsonElement document)
    {
        if (document.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Un document de workflow doit etre un objet JSON.");
        foreach (var property in document.EnumerateObject())
        {
            if (!property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase)) continue;
            if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var version))
                throw new InvalidDataException("schemaVersion doit etre un entier.");
            if (version is < LegacyVersion or > CurrentVersion)
                throw new NotSupportedException($"Version de schema de workflow non supportee : {version}.");
            return version;
        }
        if (IsWorkflowDocument(document))
            return LegacyVersion;
        throw new InvalidDataException("Document JSON non reconnu comme workflow (ni 'steps' ni 'nodes' ni 'schemaVersion').");
    }

    public static int ReadVersion(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Document JSON vide.");
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        return ReadVersion(document.RootElement);
    }

    public static async Task<int> ReadVersionAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new FileNotFoundException("Fichier workflow introuvable.", path);
        var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        return ReadVersion(json);
    }
}
