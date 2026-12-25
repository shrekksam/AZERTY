using Microsoft.Data.Sqlite;
using OkScript.Application.Persistence;
using static OkScript.Infrastructure.Persistence.Repositories.PersistenceHelpers;

namespace OkScript.Infrastructure.Persistence.Repositories;

public sealed class ExecutionRepository(SqliteConnectionFactory factory) : IExecutionRepository
{
    private const string SelectColumns = """
        ExecutionId, WorkflowId, WorkflowVersion, DeviceSerial, State, CurrentNodeId,
        StartedAt, FinishedAt, ErrorCode, ErrorMessage, CreatedAt, UpdatedAt
        """;

    private readonly SqliteConnectionFactory _factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public async Task SaveAsync(ExecutionRecord execution, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(execution);
        RequireText(execution.ExecutionId, nameof(execution.ExecutionId));
        RequireText(execution.WorkflowId, nameof(execution.WorkflowId));
        RequireText(execution.DeviceSerial, nameof(execution.DeviceSerial));
        RequireText(execution.State, nameof(execution.State));

        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Executions (
                ExecutionId, WorkflowId, WorkflowVersion, DeviceSerial, State, CurrentNodeId,
                StartedAt, FinishedAt, ErrorCode, ErrorMessage, CreatedAt, UpdatedAt)
            VALUES (
                $executionId, $workflowId, $workflowVersion, $deviceSerial, $state, $currentNodeId,
                $startedAt, $finishedAt, $errorCode, $errorMessage, $createdAt, $updatedAt)
            ON CONFLICT(ExecutionId) DO UPDATE SET
                WorkflowId = excluded.WorkflowId,
                WorkflowVersion = excluded.WorkflowVersion,
                DeviceSerial = excluded.DeviceSerial,
                State = excluded.State,
                CurrentNodeId = excluded.CurrentNodeId,
                StartedAt = excluded.StartedAt,
                FinishedAt = excluded.FinishedAt,
                ErrorCode = excluded.ErrorCode,
                ErrorMessage = excluded.ErrorMessage,
                UpdatedAt = excluded.UpdatedAt;
            """;
        command.Parameters.AddWithValue("$executionId", execution.ExecutionId);
        command.Parameters.AddWithValue("$workflowId", execution.WorkflowId);
        command.Parameters.AddWithValue("$workflowVersion", execution.WorkflowVersion);
        command.Parameters.AddWithValue("$deviceSerial", execution.DeviceSerial);
        command.Parameters.AddWithValue("$state", execution.State);
        command.Parameters.AddWithValue("$currentNodeId", DbValue(execution.CurrentNodeId));
        command.Parameters.AddWithValue("$startedAt", DbValue(execution.StartedAt));
        command.Parameters.AddWithValue("$finishedAt", DbValue(execution.FinishedAt));
        command.Parameters.AddWithValue("$errorCode", DbValue(execution.ErrorCode));
        command.Parameters.AddWithValue("$errorMessage", DbValue(execution.ErrorMessage));
        command.Parameters.AddWithValue("$createdAt", DbValue(execution.CreatedAt));
        command.Parameters.AddWithValue("$updatedAt", DbValue(execution.UpdatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ExecutionRecord?> GetAsync(string executionId, CancellationToken cancellationToken = default)
    {
        RequireText(executionId, nameof(executionId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Executions WHERE ExecutionId = $executionId;";
        command.Parameters.AddWithValue("$executionId", executionId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<ExecutionRecord>> GetInterruptedAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Executions
            WHERE lower(State) IN ('running', 'waiting', 'interrupted')
            ORDER BY CreatedAt, ExecutionId;
            """;
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ExecutionRecord>> GetByDeviceAsync(string deviceSerial, CancellationToken cancellationToken = default)
    {
        RequireText(deviceSerial, nameof(deviceSerial));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Executions
            WHERE DeviceSerial = $deviceSerial
            ORDER BY CreatedAt DESC, ExecutionId;
            """;
        command.Parameters.AddWithValue("$deviceSerial", deviceSerial);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ExecutionRecord>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var results = new List<ExecutionRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(Map(reader));
        return results;
    }

    private static ExecutionRecord Map(SqliteDataReader reader) => new()
    {
        ExecutionId = reader.GetString(0),
        WorkflowId = reader.GetString(1),
        WorkflowVersion = reader.GetInt32(2),
        DeviceSerial = reader.GetString(3),
        State = reader.GetString(4),
        CurrentNodeId = GetNullableString(reader, 5),
        StartedAt = GetNullableDate(reader, 6),
        FinishedAt = GetNullableDate(reader, 7),
        ErrorCode = GetNullableString(reader, 8),
        ErrorMessage = GetNullableString(reader, 9),
        CreatedAt = GetDate(reader, 10),
        UpdatedAt = GetDate(reader, 11)
    };
}
