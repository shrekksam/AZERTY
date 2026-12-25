using Microsoft.Data.Sqlite;
using OkScript.Application.Persistence;
using static OkScript.Infrastructure.Persistence.Repositories.PersistenceHelpers;

namespace OkScript.Infrastructure.Persistence.Repositories;

public sealed class ActionJournalRepository(SqliteConnectionFactory factory) : IActionJournalRepository
{
    private const string SelectColumns = """
        ActionId, ExecutionId, DeviceSerial, NodeId, ActionType, ActionState,
        RequestJson, ResultJson, PreparedAt, SubmittedAt, ConfirmedAt, ErrorMessage
        """;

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

    public async Task<ActionJournalEntry?> GetAsync(string actionId, CancellationToken cancellationToken = default)
    {
        RequireText(actionId, nameof(actionId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM ActionJournal WHERE ActionId = $actionId;";
        command.Parameters.AddWithValue("$actionId", actionId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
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
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected == 0)
            throw new KeyNotFoundException($"Action '{actionId}' introuvable dans le journal.");
    }

    public Task<IReadOnlyList<ActionJournalEntry>> GetUnresolvedAsync(string executionId, CancellationToken cancellationToken = default) =>
        QueryAsync(executionId,
            $"""
            SELECT {SelectColumns}
            FROM ActionJournal
            WHERE ExecutionId = $executionId AND ActionState IN ('Prepared', 'Submitted', 'Unknown')
            ORDER BY PreparedAt, rowid;
            """,
            cancellationToken);

    public Task<IReadOnlyList<ActionJournalEntry>> GetByExecutionAsync(string executionId, CancellationToken cancellationToken = default) =>
        QueryAsync(executionId,
            $"""
            SELECT {SelectColumns}
            FROM ActionJournal
            WHERE ExecutionId = $executionId
            ORDER BY PreparedAt, rowid;
            """,
            cancellationToken);

    private async Task<IReadOnlyList<ActionJournalEntry>> QueryAsync(string executionId, string sql, CancellationToken cancellationToken)
    {
        RequireText(executionId, nameof(executionId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$executionId", executionId);
        var results = new List<ActionJournalEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(Map(reader));
        return results;
    }

    private static ActionJournalEntry Map(SqliteDataReader reader)
    {
        var stateText = reader.GetString(5);
        if (!Enum.TryParse<ActionState>(stateText, ignoreCase: true, out var state))
            state = ActionState.Unknown;
        return new ActionJournalEntry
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
        };
    }
}
