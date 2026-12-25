using Microsoft.Data.Sqlite;
using static OkScript.Infrastructure.Persistence.Repositories.PersistenceHelpers;

namespace OkScript.Infrastructure.Persistence.Repositories;

public sealed class ActionJournalRepository(SqliteConnectionFactory factory)
{
    private readonly SqliteConnectionFactory _factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public async Task AppendAsync(ActionJournalEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RequireText(entry.ActionId, nameof(entry.ActionId));
        RequireText(entry.ExecutionId, nameof(entry.ExecutionId));
        RequireText(entry.DeviceSerial, nameof(entry.DeviceSerial));
        RequireText(entry.NodeId, nameof(entry.NodeId));
        RequireText(entry.ActionType, nameof(entry.ActionType));

        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ActionJournal (
                ActionId, ExecutionId, DeviceSerial, NodeId, ActionType, ActionState,
                RequestJson, ResultJson, PreparedAt, SubmittedAt, ConfirmedAt, ErrorMessage)
            VALUES (
                $actionId, $executionId, $deviceSerial, $nodeId, $actionType, $actionState,
                $requestJson, $resultJson, $preparedAt, $submittedAt, $confirmedAt, $errorMessage);
            """;
        command.Parameters.AddWithValue("$actionId", entry.ActionId);
        command.Parameters.AddWithValue("$executionId", entry.ExecutionId);
        command.Parameters.AddWithValue("$deviceSerial", entry.DeviceSerial);
        command.Parameters.AddWithValue("$nodeId", entry.NodeId);
        command.Parameters.AddWithValue("$actionType", entry.ActionType);
        command.Parameters.AddWithValue("$actionState", entry.ActionState.ToString());
        command.Parameters.AddWithValue("$requestJson", DbValue(entry.RequestJson));
        command.Parameters.AddWithValue("$resultJson", DbValue(entry.ResultJson));
        command.Parameters.AddWithValue("$preparedAt", DbValue(entry.PreparedAt));
        command.Parameters.AddWithValue("$submittedAt", DbValue(entry.SubmittedAt));
        command.Parameters.AddWithValue("$confirmedAt", DbValue(entry.ConfirmedAt));
        command.Parameters.AddWithValue("$errorMessage", DbValue(entry.ErrorMessage));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateStateAsync(string actionId, ActionState state, CancellationToken cancellationToken = default)
    {
        RequireText(actionId, nameof(actionId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = state == ActionState.Confirmed
            ? "UPDATE ActionJournal SET ActionState = $state, ConfirmedAt = $confirmedAt WHERE ActionId = $actionId;"
            : "UPDATE ActionJournal SET ActionState = $state WHERE ActionId = $actionId;";
        command.Parameters.AddWithValue("$state", state.ToString());
        command.Parameters.AddWithValue("$actionId", actionId);
        if (state == ActionState.Confirmed)
            command.Parameters.AddWithValue("$confirmedAt", DbValue(DateTimeOffset.UtcNow));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ActionJournalEntry>> GetUnresolvedAsync(string executionId, CancellationToken cancellationToken = default)
    {
        RequireText(executionId, nameof(executionId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ActionId, ExecutionId, DeviceSerial, NodeId, ActionType, ActionState,
                   RequestJson, ResultJson, PreparedAt, SubmittedAt, ConfirmedAt, ErrorMessage
            FROM ActionJournal
            WHERE ExecutionId = $executionId AND ActionState IN ('Prepared', 'Submitted', 'Unknown')
            ORDER BY PreparedAt, ActionId;
            """;
        command.Parameters.AddWithValue("$executionId", executionId);
        var results = new List<ActionJournalEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var stateText = reader.GetString(5);
            if (!Enum.TryParse<ActionState>(stateText, ignoreCase: true, out var state))
                state = ActionState.Unknown;
            results.Add(new ActionJournalEntry
            {
                ActionId = reader.GetString(0),
                ExecutionId = reader.GetString(1),
                DeviceSerial = reader.GetString(2),
                NodeId = reader.GetString(3),
                ActionType = reader.GetString(4),
                ActionState = state,
                RequestJson = GetNullableString(reader, 6),
                ResultJson = GetNullableString(reader, 7),
                PreparedAt = GetDate(reader, 8),
                SubmittedAt = GetNullableDate(reader, 9),
                ConfirmedAt = GetNullableDate(reader, 10),
                ErrorMessage = GetNullableString(reader, 11)
            });
        }
        return results;
    }
}
