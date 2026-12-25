using System.Text.Json;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Workflows;

public static class WorkflowDefinitionLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static async Task<WorkflowDefinition> LoadAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("Le chemin du workflow doit être absolu.", nameof(path));
        await using var stream = File.OpenRead(path);
        var definition = await JsonSerializer.DeserializeAsync<WorkflowDefinition>(stream, Options, ct)
            ?? throw new InvalidDataException("Définition de workflow vide.");
        Validate(definition);
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        foreach (var step in definition.Steps)
        {
            var file = Path.IsPathFullyQualified(step.File) ? step.File : Path.GetFullPath(Path.Combine(folder, step.File));
            if (step.Worker.Equals("ldplayer-adb", StringComparison.OrdinalIgnoreCase)) continue;
            var validExtension = step.Worker.Equals("okscript-task", StringComparison.OrdinalIgnoreCase)
                ? file.EndsWith(".py", StringComparison.OrdinalIgnoreCase)
                : IsImageFile(file);
            if (!validExtension || !File.Exists(file))
                throw new InvalidDataException($"Étape '{step.Id}' : fichier absent ou extension invalide pour le worker '{step.Worker}' : {file}");
            step.File = file;
        }
        return definition;
    }

    public static void Validate(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (string.IsNullOrWhiteSpace(definition.Name)) throw new InvalidDataException("Le workflow doit avoir un nom.");
        if (definition.MaxParallelism is < 1 or > 8)
            throw new InvalidDataException("max_parallelism doit être compris entre 1 et 8.");
        if (definition.Steps is null || definition.Steps.Count == 0)
            throw new InvalidDataException("Le workflow doit contenir au moins une étape.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in definition.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id) || !ids.Add(step.Id))
                throw new InvalidDataException($"Identifiant d'étape vide ou dupliqué : '{step.Id}'.");
            if (!step.Worker.Equals("ldplayer-adb", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(step.File))
                throw new InvalidDataException($"Étape '{step.Id}' : fichier manquant.");
            if (step.Worker.Equals("ldplayer-adb", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(step.DeviceSerial)) throw new InvalidDataException($"Étape '{step.Id}' : device_serial obligatoire.");
                if (step.Action is null || !new[] { "tap", "swipe", "keyevent", "capture" }.Contains(step.Action, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Étape '{step.Id}' : action ADB invalide.");
                if (step.Action.Equals("tap", StringComparison.OrdinalIgnoreCase) && (step.X is null or < 0 or > 100000 || step.Y is null or < 0 or > 100000))
                    throw new InvalidDataException($"Étape '{step.Id}' : coordonnées tap invalides.");
                if (step.Action.Equals("swipe", StringComparison.OrdinalIgnoreCase) && (step.X is null or < 0 or > 100000 || step.Y is null or < 0 or > 100000 || step.X2 is null or < 0 or > 100000 || step.Y2 is null or < 0 or > 100000 || step.DurationMs is < 1 or > 60000))
                    throw new InvalidDataException($"Étape '{step.Id}' : paramètres swipe invalides.");
                if (step.Action.Equals("keyevent", StringComparison.OrdinalIgnoreCase) && (step.KeyCode is null or < 0 or > 1000))
                    throw new InvalidDataException($"Étape '{step.Id}' : key_code invalide.");
            }
            if (string.IsNullOrWhiteSpace(step.Worker)
                || (!step.Worker.Equals("okscript-task", StringComparison.OrdinalIgnoreCase)
                    && !step.Worker.Equals("vision-analyze", StringComparison.OrdinalIgnoreCase)
                    && !step.Worker.Equals("ldplayer-adb", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"Worker non pris en charge : '{step.Worker}'.");
            if (step.TimeoutSeconds is < 1 or > 86400) throw new InvalidDataException($"Timeout invalide pour '{step.Id}'.");
            if (step.Retries is < 0 or > 5) throw new InvalidDataException($"Nombre de tentatives invalide pour '{step.Id}'.");
        }
    }

    /// <summary>Loads a v1.6 sequential workflow and projects it onto the shared graph model.</summary>
    public static async Task<WorkflowGraph> LoadGraphAsync(string path, CancellationToken ct = default)
    {
        var definition = await LoadAsync(path, ct).ConfigureAwait(false);
        return ToGraph(definition, Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>Projects a v1.6 sequential workflow to a schema-1 graph with linear connections.</summary>
    public static WorkflowGraph ToGraph(WorkflowDefinition definition, string? graphId = null)
    {
        Validate(definition);
        var id = string.IsNullOrWhiteSpace(graphId) ? ToSlug(definition.Name) : graphId!.Trim();
        var nodes = definition.Steps
            .Select(step => WorkflowNode.Create(step.Id, step.Worker.Trim().ToLowerInvariant(), step.Id, step))
            .ToArray();
        var connections = new List<WorkflowConnection>();
        for (var i = 0; i < nodes.Length - 1; i++)
            connections.Add(new WorkflowConnection(nodes[i].Id, WorkflowPort.Out, nodes[i + 1].Id, WorkflowPort.In));
        var graph = new WorkflowGraph(1, id, definition.Name, nodes, connections)
        {
            Metadata = new WorkflowGraphMetadata(definition.Description, MaxParallelism: definition.MaxParallelism)
        };
        new WorkflowGraphValidator().EnsureValid(graph);
        return graph;
    }

    private static string ToSlug(string value)
    {
        var chars = value.Trim().Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Length == 0 ? "workflow" : slug;
    }

    private static bool IsImageFile(string path) =>
        new[] { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".tif", ".tiff" }
            .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}
