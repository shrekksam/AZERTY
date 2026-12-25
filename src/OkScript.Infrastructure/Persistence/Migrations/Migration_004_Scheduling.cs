namespace OkScript.Infrastructure.Persistence.Migrations;

public sealed class Migration_004_Scheduling : IDatabaseMigration
{
    public int Version => DatabaseSchemaVersion.Scheduling;
    public string Name => "Scheduling";

    public string Sql => """
        CREATE TABLE IF NOT EXISTS Schedules (
            ScheduleId TEXT PRIMARY KEY,
            Name TEXT NOT NULL,
            WorkflowPath TEXT NOT NULL,
            TriggerType TEXT NOT NULL,
            TriggerConfigJson TEXT NOT NULL,
            Priority INTEGER NOT NULL DEFAULT 50,
            DependsOnJson TEXT NOT NULL DEFAULT '[]',
            DeviceSerial TEXT,
            Enabled INTEGER NOT NULL DEFAULT 1,
            NextRunAt TEXT,
            LastRunAt TEXT,
            LastStatus TEXT,
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS IX_Schedules_Name
        ON Schedules(Name COLLATE NOCASE);

        CREATE TABLE IF NOT EXISTS Jobs (
            JobId TEXT PRIMARY KEY,
            ScheduleId TEXT,
            WorkflowPath TEXT NOT NULL,
            WorkflowName TEXT,
            DeviceSerial TEXT,
            Priority INTEGER NOT NULL DEFAULT 50,
            Status TEXT NOT NULL,
            ScheduledFor TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            StartedAt TEXT,
            FinishedAt TEXT,
            Error TEXT,
            ExecutionId TEXT
        );

        CREATE INDEX IF NOT EXISTS IX_Jobs_Status
        ON Jobs(Status, Priority DESC, ScheduledFor);

        CREATE INDEX IF NOT EXISTS IX_Jobs_Schedule
        ON Jobs(ScheduleId, Status);
        """;
}
