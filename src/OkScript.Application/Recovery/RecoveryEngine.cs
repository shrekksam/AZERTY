using System.Text.Json;
using OkScript.Application.Persistence;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;

namespace OkScript.Application.Recovery;

/// <summary>
/// Startup analysis of interrupted executions. It loads non-terminal executions, lists actions
/// with unresolved results, validates the latest checkpoint per execution and device serial,
/// and proposes Resume / Restart / Verify / Examine. It never executes or replays an action.
/// </summary>
public sealed class RecoveryEngine
{
    private static readonly HashSet<string> TerminalStates = new(StringComparer.OrdinalIgnoreCase)
    {
        "succeeded", "completed", "failed", "cancelled", "canceled", "aborted", "error"
    };

    private readonly IExecutionRepository _executions;
    private readonly ICheckpointRepository _checkpoints;
    private readonly IActionJournalRepository _journal;

    public RecoveryEngine(
        IExecutionRepository executions,
        ICheckpointRepository checkpoints,
        IActionJournalRepository journal)
    {
        _executions = executions ?? throw new ArgumentNullException(nameof(executions));
        _checkpoints = checkpoints ?? throw new ArgumentNullException(nameof(checkpoints));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    }

    /// <summary>Analyzes all interrupted executions (running, waiting or interrupted), oldest first.</summary>
    public async Task<IReadOnlyList<RecoveryPlan>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var interrupted = await _executions.GetInterruptedAsync(cancellationToken).ConfigureAwait(false);
        var plans = new List<RecoveryPlan>(interrupted.Count);
        foreach (var execution in interrupted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            plans.Add(await BuildPlanAsync(execution, cancellationToken).ConfigureAwait(false));
        }
        return plans;
    }

    public async Task<RecoveryPlan> InspectAsync(string executionId, CancellationToken cancellationToken = default)
    {
        RequireText(executionId, nameof(executionId));
        var execution = await _executions.GetAsync(executionId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Execution '{executionId}' introuvable.");
        return await BuildPlanAsync(execution, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RecoveryPlan> BuildPlanAsync(ExecutionRecord execution, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(execution);
        RequireText(execution.ExecutionId, nameof(execution.ExecutionId));
        RequireText(execution.DeviceSerial, nameof(execution.DeviceSerial));

        if (IsTerminal(execution.State))
            return BasePlan(execution, RecoveryProposal.Examine, $"Execution deja terminee ({execution.State}).");

        var unresolved = await _journal.GetUnresolvedAsync(execution.ExecutionId, cancellationToken).ConfigureAwait(false);
        if (unresolved.Count > 0)
        {
            var ids = unresolved.Select(a => a.ActionId).Distinct(StringComparer.Ordinal).ToArray();
            var states = string.Join(", ", unresolved.Select(a => a.ActionState).Distinct().OrderBy(s => s.ToString()));
            return BasePlan(execution, RecoveryProposal.Verify,
                $"{ids.Length} action(s) au resultat non confirme ({states}) : verification obligatoire avant toute reprise ; aucune action n'est rejouee.",
                actionsToVerify: ids);
        }

        var checkpoint = await _checkpoints.GetLatestAsync(execution.ExecutionId, execution.DeviceSerial, cancellationToken).ConfigureAwait(false);
        if (checkpoint is null)
            return BasePlan(execution, RecoveryProposal.Restart,
                "Aucun checkpoint pour cette execution et cet appareil : redemarrage depuis le debut propose.");

        if (!TryReadCheckpoint(checkpoint, out var parsed, out var error))
            return BasePlan(execution, RecoveryProposal.Examine,
                $"Checkpoint '{checkpoint.CheckpointId}' invalide : {error}",
                checkpointId: checkpoint.CheckpointId);

        return BasePlan(execution, RecoveryProposal.Resume,
            $"Checkpoint valide '{checkpoint.CheckpointId}' : reprise au noeud '{parsed.ResumeNodeId ?? "<entree>"}'.",
            checkpointId: checkpoint.CheckpointId,
            resumeNodeId: parsed.ResumeNodeId,
            stateHash: checkpoint.StateHash,
            variables: parsed.Variables,
            loopCounters: parsed.LoopCounters,
            completedNodes: parsed.CompletedNodes);
    }

    /// <summary>Builds a restored context for an execution that is allowed to resume.</summary>
    public async Task<WorkflowExecutionContext> CreateResumeContextAsync(string executionId, CancellationToken cancellationToken = default)
    {
        var plan = await InspectAsync(executionId, cancellationToken).ConfigureAwait(false);
        return CreateResumeContext(plan, cancellationToken);
    }

    /// <summary>
    /// Restores variables, loop counters and completed nodes from the plan.
    /// Throws when the plan is Verify, Restart or Examine: unresolved actions are never replayed.
    /// </summary>
    public WorkflowExecutionContext CreateResumeContext(RecoveryPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Proposal != RecoveryProposal.Resume)
            throw new InvalidOperationException($"Reprise refusee ({plan.Proposal}) : {plan.Reason}");

        var context = new WorkflowExecutionContext
        {
            ExecutionId = plan.ExecutionId,
            DeviceSerial = plan.DeviceSerial,
            Variables = new WorkflowVariableStore(plan.Variables),
            CancellationToken = cancellationToken,
            CurrentNodeId = plan.ResumeNodeId,
            State = WorkflowExecutionState.Interrupted
        };
        foreach (var pair in plan.LoopCounters)
            context.LoopCounters[pair.Key] = pair.Value;
        context.CompletedNodes.AddRange(plan.CompletedNodes);
        return context;
    }

    private static RecoveryPlan BasePlan(
        ExecutionRecord execution,
        RecoveryProposal proposal,
        string reason,
        string? checkpointId = null,
        string? resumeNodeId = null,
        string? stateHash = null,
        IReadOnlyDictionary<string, object?>? variables = null,
        IReadOnlyDictionary<string, int>? loopCounters = null,
        IReadOnlyList<string>? completedNodes = null,
        IReadOnlyList<string>? actionsToVerify = null) => new()
    {
        ExecutionId = execution.ExecutionId,
        WorkflowId = execution.WorkflowId,
        WorkflowVersion = execution.WorkflowVersion,
        DeviceSerial = execution.DeviceSerial,
        ExecutionState = execution.State,
        CurrentNodeId = execution.CurrentNodeId,
        Proposal = proposal,
        Reason = reason,
        CheckpointId = checkpointId,
        ResumeNodeId = resumeNodeId,
        CheckpointStateHash = stateHash,
        Variables = variables ?? new Dictionary<string, object?>(),
        LoopCounters = loopCounters ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
        CompletedNodes = completedNodes ?? [],
        ActionsToVerify = actionsToVerify ?? []
    };

    private static bool IsTerminal(string? state) =>
        !string.IsNullOrWhiteSpace(state) && TerminalStates.Contains(state.Trim());

    private static void RequireText(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException($"{name} est obligatoire.", name);
    }

    private sealed record ParsedCheckpoint(
        string? ResumeNodeId,
        IReadOnlyDictionary<string, object?> Variables,
        IReadOnlyDictionary<string, int> LoopCounters,
        IReadOnlyList<string> CompletedNodes);

    private static bool TryReadCheckpoint(CheckpointRecord checkpoint, out ParsedCheckpoint parsed, out string error)
    {
        parsed = null!;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(checkpoint.StateHash))
        {
            error = "empreinte d'etat vide.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(checkpoint.ExecutionState))
        {
            error = "etat d'execution vide.";
            return false;
        }
        if (!TryReadVariables(checkpoint.VariablesJson, out var variables, out error)) return false;
        if (!TryReadLoopCounters(checkpoint.LoopCountersJson, out var loopCounters, out error)) return false;
        if (!TryReadCompletedNodes(checkpoint.CompletedNodesJson, out var completedNodes, out error)) return false;

        var nodeId = string.IsNullOrWhiteSpace(checkpoint.NodeId) ? null : checkpoint.NodeId.Trim();
        parsed = new ParsedCheckpoint(nodeId, variables, loopCounters, completedNodes);
        return true;
    }

    private static bool TryReadVariables(string? json, out IReadOnlyDictionary<string, object?> variables, out string error)
    {
        variables = new Dictionary<string, object?>();
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "variables JSON vides.";
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "variables JSON doivent etre un objet.";
                return false;
            }
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                result[property.Name] = ConvertJsonValue(property.Value);
            variables = result;
            return true;
        }
        catch (JsonException)
        {
            error = "variables JSON illisibles.";
            return false;
        }
    }

    private static bool TryReadLoopCounters(string? json, out IReadOnlyDictionary<string, int> counters, out string error)
    {
        counters = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "compteurs de boucle JSON vides.";
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "compteurs de boucle JSON doivent etre un objet.";
                return false;
            }
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var count) || count < 0)
                {
                    error = $"compteur de boucle '{property.Name}' invalide.";
                    return false;
                }
                result[property.Name] = count;
            }
            counters = result;
            return true;
        }
        catch (JsonException)
        {
            error = "compteurs de boucle JSON illisibles.";
            return false;
        }
    }

    private static bool TryReadCompletedNodes(string? json, out IReadOnlyList<string> nodes, out string error)
    {
        nodes = [];
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "noeuds completes JSON vides.";
            return false;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                error = "noeuds completes JSON doivent etre un tableau.";
                return false;
            }
            var result = new List<string>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
                {
                    error = "noeuds completes JSON contient une valeur non textuelle ou vide.";
                    return false;
                }
                result.Add(item.GetString()!.Trim());
            }
            nodes = result;
            return true;
        }
        catch (JsonException)
        {
            error = "noeuds completes JSON illisibles.";
            return false;
        }
    }

    private static object? ConvertJsonValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number when element.TryGetInt32(out var integer) => integer,
        JsonValueKind.Number when element.TryGetInt64(out var longValue) => longValue,
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.Array => element.EnumerateArray().Select(ConvertJsonValue).ToList(),
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => ConvertJsonValue(p.Value), StringComparer.Ordinal),
        _ => element.GetRawText()
    };
}
