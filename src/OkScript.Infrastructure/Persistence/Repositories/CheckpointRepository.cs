using Microsoft.Data.Sqlite;
using OkScript.Application.Persistence;
using static OkScript.Infrastructure.Persistence.Repositories.PersistenceHelpers;

namespace OkScript.Infrastructure.Persistence.Repositories;

public sealed class CheckpointRepository(SqliteConnectionFactory factory) : ICheckpointRepository
{
    private const string SelectColumns = """
        CheckpointId, ExecutionId, DeviceSerial, NodeId, VariablesJson, LoopCountersJson,
        CompletedNodesJson, ExecutionState, StateHash, CreatedAt
        """;

    private readonly SqliteConnectionFactory _factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public async Task SaveAsync(CheckpointRecord checkpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        RequireText(checkpoint.CheckpointId, nameof(checkpoint.CheckpointId));
        RequireText(checkpoint.ExecutionId, nameof(checkpoint.ExecutionId));
        RequireText(checkpoint.DeviceSerial, nameof(checkpoint.DeviceSerial));
        RequireText(checkpoint.ExecutionState, nameof(checkpoint.ExecutionState));
        RequireText(checkpoint.StateHash, nameof(checkpoint.StateHash));
        ArgumentNullException.ThrowIfNull(checkpoint.VariablesJson);
        ArgumentNullException.ThrowIfNull(checkpoint.LoopCountersJson);
        ArgumentNullException.ThrowIfNull(checkpoint.CompletedNodesJson);

        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Checkpoints (
                CheckpointId, ExecutionId, DeviceSerial, NodeId, VariablesJson, LoopCountersJson,
                CompletedNodesJson, ExecutionState, StateHash, CreatedAt)
            VALUES (
                $checkpointId, $executionId, $deviceSerial, $nodeId, $variablesJson, $loopCountersJson,
                $completedNodesJson, $executionState, $stateHash, $createdAt)
            ON CONFLICT(CheckpointId) DO UPDATE SET
                NodeId = excluded.NodeId,
                VariablesJson = excluded.VariablesJson,
                LoopCountersJson = excluded.LoopCountersJson,
                CompletedNodesJson = excluded.CompletedNodesJson,
                ExecutionState = excluded.ExecutionState,
                StateHash = excluded.StateHash,
                CreatedAt = excluded.CreatedAt;
            """;
        command.Parameters.AddWithValue("$checkpointId", checkpoint.CheckpointId);
        command.Parameters.AddWithValue("$executionId", checkpoint.ExecutionId);
        command.Parameters.AddWithValue("$deviceSerial", checkpoint.DeviceSerial);
        command.Parameters.AddWithValue("$nodeId", DbValue(checkpoint.NodeId));
        command.Parameters.AddWithValue("$variablesJson", checkpoint.VariablesJson);
        command.Parameters.AddWithValue("$loopCountersJson", checkpoint.LoopCountersJson);
        command.Parameters.AddWithValue("$completedNodesJson", checkpoint.CompletedNodesJson);
        command.Parameters.AddWithValue("$executionState", checkpoint.ExecutionState);
        command.Parameters.AddWithValue("$stateHash", checkpoint.StateHash);
        command.Parameters.AddWithValue("$createdAt", DbValue(checkpoint.CreatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<CheckpointRecord?> GetLatestAsync(string executionId, string deviceSerial, CancellationToken cancellationToken = default)
    {
        RequireText(executionId, nameof(executionId));
        RequireText(deviceSerial, nameof(deviceSerial));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Checkpoints
            WHERE ExecutionId = $executionId AND DeviceSerial = $deviceSerial
            ORDER BY CreatedAt DESC, rowid DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$executionId", executionId);
        command.Parameters.AddWithValue("$deviceSerial", deviceSerial);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<CheckpointRecord>> ListByExecutionAsync(string executionId, CancellationToken cancellationToken = default)
    {
        RequireText(executionId, nameof(executionId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Checkpoints
            WHERE ExecutionId = $executionId
            ORDER BY CreatedAt, rowid;
            """;
        command.Parameters.AddWithValue("$executionId", executionId);
        var results = new List<CheckpointRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(Map(reader));
        return results;
    }

    private static CheckpointRecord Map(SqliteDataReader reader) => new()
    {
        CheckpointId = reader.GetString(0),
        ExecutionId = reader.GetString(1),
        DeviceSerial = reader.GetString(2),
        NodeId = GetNullableString(reader, 3),
        VariablesJson = reader.GetString(4),
        LoopCountersJson = reader.GetString(5),
        CompletedNodesJson = reader.GetString(6),
        ExecutionState = reader.GetString(7),
        StateHash = reader.GetString(8),
        CreatedAt = GetDate(reader, 9)
    };
}
