using System.Text.Json;
using Microsoft.Data.Sqlite;
using OkScript.Application.Scheduling;
using static OkScript.Infrastructure.Persistence.Repositories.PersistenceHelpers;

namespace OkScript.Infrastructure.Persistence.Repositories;

public sealed class ScheduleRepository(SqliteConnectionFactory factory) : IScheduleRepository
{
    private const string SelectColumns = """
        ScheduleId, Name, WorkflowPath, TriggerType, TriggerConfigJson, Priority, DependsOnJson,
        DeviceSerial, Enabled, NextRunAt, LastRunAt, LastStatus, CreatedAt, UpdatedAt
        """;

    private readonly SqliteConnectionFactory _factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public async Task InsertAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default)
    {
        Validate(schedule);
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Schedules (
                ScheduleId, Name, WorkflowPath, TriggerType, TriggerConfigJson, Priority, DependsOnJson,
                DeviceSerial, Enabled, NextRunAt, LastRunAt, LastStatus, CreatedAt, UpdatedAt)
            VALUES (
                $id, $name, $path, $trigger, $config, $priority, $deps,
                $device, $enabled, $next, $last, $lastStatus, $created, $updated);
            """;
        Bind(command, schedule);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(ScheduleDefinition schedule, CancellationToken cancellationToken = default)
    {
        Validate(schedule);
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Schedules SET
                Name = $name, WorkflowPath = $path, TriggerType = $trigger, TriggerConfigJson = $config,
                Priority = $priority, DependsOnJson = $deps, DeviceSerial = $device, Enabled = $enabled,
                NextRunAt = $next, LastRunAt = $last, LastStatus = $lastStatus, UpdatedAt = $updated
            WHERE ScheduleId = $id;
            """;
        Bind(command, schedule);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected == 0)
            throw new KeyNotFoundException($"Horaire '{schedule.ScheduleId}' introuvable.");
    }

    public async Task<bool> DeleteAsync(string scheduleId, CancellationToken cancellationToken = default)
    {
        RequireText(scheduleId, nameof(scheduleId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Schedules WHERE ScheduleId = $id;";
        command.Parameters.AddWithValue("$id", scheduleId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
    }

    public async Task<ScheduleDefinition?> GetByIdAsync(string scheduleId, CancellationToken cancellationToken = default)
    {
        RequireText(scheduleId, nameof(scheduleId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Schedules WHERE ScheduleId = $id;";
        command.Parameters.AddWithValue("$id", scheduleId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<ScheduleDefinition?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        RequireText(name, nameof(name));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Schedules WHERE Name = $name COLLATE NOCASE;";
        command.Parameters.AddWithValue("$name", name);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<ScheduleDefinition>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Schedules ORDER BY Name COLLATE NOCASE, ScheduleId;";
        var results = new List<ScheduleDefinition>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(Map(reader));
        return results;
    }

    private static void Validate(ScheduleDefinition schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        RequireText(schedule.ScheduleId, nameof(schedule.ScheduleId));
        RequireText(schedule.Name, nameof(schedule.Name));
        RequireText(schedule.WorkflowPath, nameof(schedule.WorkflowPath));
        RequireText(schedule.TriggerType, nameof(schedule.TriggerType));
        if (schedule.TriggerConfigJson is null)
            throw new ArgumentException("TriggerConfigJson est obligatoire.", nameof(schedule.TriggerConfigJson));
    }

    private static void Bind(SqliteCommand command, ScheduleDefinition schedule)
    {
        command.Parameters.AddWithValue("$id", schedule.ScheduleId);
        command.Parameters.AddWithValue("$name", schedule.Name);
        command.Parameters.AddWithValue("$path", schedule.WorkflowPath);
        command.Parameters.AddWithValue("$trigger", schedule.TriggerType);
        command.Parameters.AddWithValue("$config", schedule.TriggerConfigJson);
        command.Parameters.AddWithValue("$priority", schedule.Priority);
        command.Parameters.AddWithValue("$deps", JsonSerializer.Serialize(schedule.DependsOn ?? []));
        command.Parameters.AddWithValue("$device", DbValue(schedule.DeviceSerial));
        command.Parameters.AddWithValue("$enabled", schedule.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$next", DbValue(schedule.NextRunAt));
        command.Parameters.AddWithValue("$last", DbValue(schedule.LastRunAt));
        command.Parameters.AddWithValue("$lastStatus", DbValue(schedule.LastStatus));
        command.Parameters.AddWithValue("$created", DbValue(schedule.CreatedAt));
        command.Parameters.AddWithValue("$updated", DbValue(schedule.UpdatedAt));
    }

    private static ScheduleDefinition Map(SqliteDataReader reader)
    {
        var dependsOnJson = reader.GetString(6);
        string[] dependsOn;
        try
        {
            dependsOn = JsonSerializer.Deserialize<string[]>(dependsOnJson) ?? [];
        }
        catch (JsonException)
        {
            dependsOn = [];
        }
        return new ScheduleDefinition
        {
            ScheduleId = reader.GetString(0),
            Name = reader.GetString(1),
            WorkflowPath = reader.GetString(2),
            TriggerType = reader.GetString(3),
            TriggerConfigJson = reader.GetString(4),
            Priority = reader.GetInt32(5),
            DependsOn = dependsOn,
            DeviceSerial = GetNullableString(reader, 7),
            Enabled = reader.GetInt64(8) != 0,
            NextRunAt = GetNullableDate(reader, 9),
            LastRunAt = GetNullableDate(reader, 10),
            LastStatus = GetNullableString(reader, 11),
            CreatedAt = GetDate(reader, 12),
            UpdatedAt = GetDate(reader, 13)
        };
    }
}
