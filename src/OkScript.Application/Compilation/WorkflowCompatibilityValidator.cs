using System.Text.Json;
using OkScript.Application.Conditions;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Compilation;

/// <summary>Checks compatibility of imported graph nodes with the historic v1.6 workers.</summary>
public sealed class WorkflowCompatibilityValidator
{
    public static readonly IReadOnlyList<string> HistoricWorkers =
        ["okscript-task", "vision-analyze", "ldplayer-adb"];

    private static readonly string[] AdbActions = ["tap", "swipe", "keyevent", "capture"];

    public static bool IsHistoricWorker(string? type) =>
        !string.IsNullOrWhiteSpace(type) && HistoricWorkers.Contains(type.Trim(), StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<WorkflowValidationIssue> Validate(WorkflowGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var issues = new List<WorkflowValidationIssue>();

        if (graph.Metadata is { } metadata && metadata.MaxParallelism is < 1 or > 8)
            issues.Add(new("MAX_PARALLELISM", $"max_parallelism doit etre compris entre 1 et 8 (recu {metadata.MaxParallelism})."));

        foreach (var node in graph.Nodes)
        {
            if (node.Configuration.ValueKind != JsonValueKind.Object) continue;
            var config = node.Configuration;
            var type = node.Type.Trim().ToLowerInvariant();

            var timeout = ConditionDefinitionReader.GetInt(config, "timeout_seconds", "timeoutSeconds");
            if (timeout is not null && timeout is < 1 or > 86400)
                issues.Add(new("TIMEOUT_INVALID", $"Noeud '{node.Id}' : timeout_seconds invalide.", node.Id));
            var retries = ConditionDefinitionReader.GetInt(config, "retries");
            if (retries is not null && retries is < 0 or > 5)
                issues.Add(new("RETRIES_INVALID", $"Noeud '{node.Id}' : retries doit etre compris entre 0 et 5.", node.Id));

            switch (type)
            {
                case "ldplayer-adb":
                {
                    var serial = ConditionDefinitionReader.GetString(config, "device_serial", "deviceSerial");
                    if (string.IsNullOrWhiteSpace(serial))
                        issues.Add(new("ADB_SERIAL_REQUIRED", $"Noeud '{node.Id}' : device_serial obligatoire.", node.Id));
                    var action = ConditionDefinitionReader.GetString(config, "action");
                    if (string.IsNullOrWhiteSpace(action) || !AdbActions.Contains(action.Trim(), StringComparer.OrdinalIgnoreCase))
                    {
                        issues.Add(new("ADB_ACTION_INVALID", $"Noeud '{node.Id}' : action ADB invalide.", node.Id));
                        break;
                    }
                    switch (action.Trim().ToLowerInvariant())
                    {
                        case "tap":
                            if (!ValidCoordinate(ConditionDefinitionReader.GetInt(config, "x")) ||
                                !ValidCoordinate(ConditionDefinitionReader.GetInt(config, "y")))
                                issues.Add(new("ADB_COORDINATES", $"Noeud '{node.Id}' : coordonnees tap invalides.", node.Id));
                            break;
                        case "swipe":
                        {
                            var duration = ConditionDefinitionReader.GetInt(config, "duration_ms", "durationMs") ?? 300;
                            if (!ValidCoordinate(ConditionDefinitionReader.GetInt(config, "x")) ||
                                !ValidCoordinate(ConditionDefinitionReader.GetInt(config, "y")) ||
                                !ValidCoordinate(ConditionDefinitionReader.GetInt(config, "x2")) ||
                                !ValidCoordinate(ConditionDefinitionReader.GetInt(config, "y2")) ||
                                duration is < 1 or > 60000)
                                issues.Add(new("ADB_COORDINATES", $"Noeud '{node.Id}' : parametres swipe invalides.", node.Id));
                            break;
                        }
                        case "keyevent":
                        {
                            var keyCode = ConditionDefinitionReader.GetInt(config, "key_code", "keyCode");
                            if (keyCode is null or < 0 or > 1000)
                                issues.Add(new("ADB_KEYCODE", $"Noeud '{node.Id}' : key_code invalide.", node.Id));
                            break;
                        }
                    }
                    break;
                }
                case "okscript-task":
                case "vision-analyze":
                {
                    var file = ConditionDefinitionReader.GetString(config, "file");
                    if (string.IsNullOrWhiteSpace(file))
                        issues.Add(new("FILE_REQUIRED", $"Noeud '{node.Id}' : fichier obligatoire.", node.Id));
                    break;
                }
                default:
                    break;
            }
        }

        return issues;
    }

    private static bool ValidCoordinate(int? value) => value is >= 0 and <= 100000;
}
