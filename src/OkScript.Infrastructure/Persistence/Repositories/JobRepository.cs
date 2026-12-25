using Microsoft.Data.Sqlite;
using OkScript.Application.Scheduling;
using static OkScript.Infrastructure.Persistence.Repositories.PersistenceHelpers;

namespace OkScript.Infrastructure.Persistence.Repositories;

public sealed class JobRepository(SqliteConnectionFactory factory) : IJobRepository
{
    private const string SelectColumns = """
        JobId, ScheduleId, WorkflowPath, WorkflowName, DeviceSerial, Priority, Status,
        ScheduledFor, CreatedAt, StartedAt, FinishedAt, Error, ExecutionId
        """;

    private readonly SqliteConnectionFactory _factory = factory ?? throw new ArgumentNullException(nameof(factory));

    public async Task InsertAsync(ScheduledJob job, CancellationToken cancellationToken = default)
    {
        Validate(job);
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Jobs (
                JobId, ScheduleId, WorkflowPath, WorkflowName, DeviceSerial, Priority, Status,
                ScheduledFor, CreatedAt, StartedAt, FinishedAt, Error, ExecutionId)
            VALUES (
                $id, $sched, $path, $name, $device, $priority, $status,
                $scheduled, $created, $started, $finished, $error, $exec);
            """;
        Bind(command, job);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(ScheduledJob job, CancellationToken cancellationToken = default)
    {
        Validate(job);
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Jobs SET
                ScheduleId = $sched, WorkflowPath = $path, WorkflowName = $name, DeviceSerial = $device,
                Priority = $priority, Status = $status, ScheduledFor = $scheduled, StartedAt = $started,
                FinishedAt = $finished, Error = $error, ExecutionId = $exec
            WHERE JobId = $id;
            """;
        Bind(command, job);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected == 0)
            throw new KeyNotFoundException($"Job '{job.JobId}' introuvable.");
    }

    public async Task<ScheduledJob?> GetByIdAsync(string jobId, CancellationToken cancellationToken = default)
    {
        RequireText(jobId, nameof(jobId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Jobs WHERE JobId = $id;";
        command.Parameters.AddWithValue("$id", jobId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<ScheduledJob>> GetByStatusAsync(string status, CancellationToken cancellationToken = default)
    {
        RequireText(status, nameof(status));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Jobs
            WHERE lower(Status) = lower($status)
            ORDER BY Priority DESC, ScheduledFor, JobId;
            """;
        command.Parameters.AddWithValue("$status", status.Trim());
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ScheduledJob>> GetActiveForScheduleAsync(string scheduleId, CancellationToken cancellationToken = default)
    {
        RequireText(scheduleId, nameof(scheduleId));
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Jobs
            WHERE ScheduleId = $sched AND lower(Status) IN ('pending', 'blocked', 'running')
            ORDER BY Priority DESC, ScheduledFor, JobId;
            """;
        command.Parameters.AddWithValue("$sched", scheduleId);
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ScheduledJob>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM Jobs ORDER BY CreatedAt DESC, JobId;";
        return await ReadListAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<ScheduledJob>> ReadListAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        var results = new List<ScheduledJob>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            results.Add(Map(reader));
        return results;
    }

    private static void Validate(ScheduledJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        RequireText(job.JobId, nameof(job.JobId));
        RequireText(job.WorkflowPath, nameof(job.WorkflowPath));
        RequireText(job.Status, nameof(job.Status));
    }

    private static void Bind(SqliteCommand command, ScheduledJob job)
    {
        command.Parameters.AddWithValue("$id", job.JobId);
        command.Parameters.AddWithValue("$sched", DbValue(job.ScheduleId));
        command.Parameters.AddWithValue("$path", job.WorkflowPath);
        command.Parameters.AddWithValue("$name", DbValue(job.WorkflowName));
        command.Parameters.AddWithValue("$device", DbValue(job.DeviceSerial));
        command.Parameters.AddWithValue("$priority", job.Priority);
        command.Parameters.AddWithValue("$status", job.Status);
        command.Parameters.AddWithValue("$scheduled", DbValue(job.ScheduledFor));
        command.Parameters.AddWithValue("$created", DbValue(job.CreatedAt));
        command.Parameters.AddWithValue("$started", DbValue(job.StartedAt));
        command.Parameters.AddWithValue("$finished", DbValue(job.FinishedAt));
        command.Parameters.AddWithValue("$error", DbValue(job.Error));
        command.Parameters.AddWithValue("$exec", DbValue(job.ExecutionId));
    }

    private static ScheduledJob Map(SqliteDataReader reader) => new()
    {
        JobId = reader.GetString(0),
        ScheduleId = GetNullableString(reader, 1),
        WorkflowPath = reader.GetString(2),
        WorkflowName = GetNullableString(reader, 3),
        DeviceSerial = GetNullableString(reader, 4),
        Priority = reader.GetInt32(5),
        Status = reader.GetString(6),
        ScheduledFor = GetDate(reader, 7),
        CreatedAt = GetDate(reader, 8),
        StartedAt = GetNullableDate(reader, 9),
        FinishedAt = GetNullableDate(reader, 10),
        Error = GetNullableString(reader, 11),
        ExecutionId = GetNullableString(reader, 12)
    };
}
