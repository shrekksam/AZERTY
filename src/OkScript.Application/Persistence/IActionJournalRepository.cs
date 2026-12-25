namespace OkScript.Application.Persistence;

/// <summary>Persistence contract for the tactile action journal.</summary>
public interface IActionJournalRepository
{
    /// <summary>Appends one action. Required fields: ActionId, ExecutionId, DeviceSerial, NodeId, ActionType.</summary>
    Task AppendAsync(ActionJournalEntry entry, CancellationToken cancellationToken = default);

    Task<ActionJournalEntry?> GetAsync(string actionId, CancellationToken cancellationToken = default);

    /// <summary>Updates the state of an existing action. Throws <see cref="KeyNotFoundException"/> when the action does not exist.</summary>
    Task UpdateStateAsync(string actionId, ActionState state, CancellationToken cancellationToken = default);

    /// <summary>Returns actions of one execution that are Prepared, Submitted or Unknown (not proven resolved), oldest first.</summary>
    Task<IReadOnlyList<ActionJournalEntry>> GetUnresolvedAsync(string executionId, CancellationToken cancellationToken = default);

    /// <summary>Returns all actions of one execution, oldest first.</summary>
    Task<IReadOnlyList<ActionJournalEntry>> GetByExecutionAsync(string executionId, CancellationToken cancellationToken = default);
}
