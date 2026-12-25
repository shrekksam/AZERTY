using OkScript.Application.Persistence;
using static OkScript.Infrastructure.Persistence.Repositories.PersistenceHelpers;

namespace OkScript.Infrastructure.Persistence.Repositories;

public sealed class ExecutionEventRepository(SqliteConnectionFactory factory) : IExecutionEventRepository
{
    private readonly SqliteConnectionFactory _factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public async Task AppendAsync(ExecutionEventRecord entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        RequireText(entry.EventId, nameof(entry.EventId));
        RequireText(entry.ExecutionId, nameof(entry.ExecutionId));
        RequireText(entry.DeviceSerial, nameof(entry.DeviceSerial));
        RequireText(entry.EventType, nameof(entry.EventType));

        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ExecutionEvents (EventId, ExecutionId, DeviceSerial, NodeId, EventType, PayloadJson, CreatedAt)
            VALUES ($eventId, $executionId, $deviceSerial, $nodeId, $eventType, $payloadJson, $createdAt);
            """;
        command.Parameters.AddWithValue("$eventId", entry.EventId);
        command.Parameters.AddWithValue("$executionId", entry.ExecutionId);
        command.Parameters.AddWithValue("$deviceSerial", entry.DeviceSerial);
        command.Parameters.AddWithValue("$nodeId", DbValue(entry.NodeId));
        command.Parameters.AddWithValue("$eventType", entry.EventType);
        command.Parameters.AddWithValue("$payloadJson", DbValue(entry.PayloadJson));
        command.Parameters.AddWithValue("$createdAt", DbValue(entry.CreatedAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ExecutionEventRecord>> GetByExecutionAsync(string executionId, CancellationToken cancellationToken = default)
    {
        RequireText(executionId, nameof(executionId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EventId, ExecutionId, DeviceSerial, NodeId, EventType, PayloadJson, CreatedAt
            FROM ExecutionEvents WHERE ExecutionId = $executionId
            ORDER BY CreatedAt, rowid;
            """;
        command.Parameters.AddWithValue("$executionId", executionId);
        var results = new List<ExecutionEventRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new ExecutionEventRecord
            {
                EventId = reader.GetString(0),
                ExecutionId = reader.GetString(1),
                DeviceSerial = reader.GetString(2),
                NodeId = GetNullableString(reader, 3),
                EventType = reader.GetString(4),
                PayloadJson = GetNullableString(reader, 5),
                CreatedAt = GetDate(reader, 6)
            });
        }
        return results;
    }
}
