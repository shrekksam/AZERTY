namespace OkScript.Application.Recovery;

/// <summary>Operator proposals produced by the recovery analysis. Nothing is executed automatically.</summary>
public enum RecoveryProposal
{
    /// <summary>Valid checkpoint, no unresolved action: resume from the last checkpoint.</summary>
    Resume,
    /// <summary>No usable checkpoint and no unresolved action: restart from the beginning.</summary>
    Restart,
    /// <summary>At least one action has an unresolved result (Prepared, Submitted, Unknown): verify it before any resume.</summary>
    Verify,
    /// <summary>Execution already finished or state is inconsistent (for example a corrupt checkpoint): manual examination.</summary>
    Examine
}

/// <summary>Recovery analysis for one execution. Unresolved actions are listed, never replayed.</summary>
public sealed record RecoveryPlan
{
    public required string ExecutionId { get; init; }
    public required string WorkflowId { get; init; }
    public int WorkflowVersion { get; init; }
    public required string DeviceSerial { get; init; }
    public required string ExecutionState { get; init; }
    public string? CurrentNodeId { get; init; }
    public required RecoveryProposal Proposal { get; init; }
    public required string Reason { get; init; }
    public string? CheckpointId { get; init; }
    /// <summary>Node to execute when resuming; null means the graph entry.</summary>
    public string? ResumeNodeId { get; init; }
    public string? CheckpointStateHash { get; init; }
    public IReadOnlyDictionary<string, object?> Variables { get; init; } = new Dictionary<string, object?>();
    public IReadOnlyDictionary<string, int> LoopCounters { get; init; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> CompletedNodes { get; init; } = [];
    /// <summary>Actions whose result is not proven; they must be verified and are never replayed by the engine.</summary>
    public IReadOnlyList<string> ActionsToVerify { get; init; } = [];

    public bool CanResume => Proposal == RecoveryProposal.Resume;
    public bool RequiresActionVerification => Proposal == RecoveryProposal.Verify;
}
