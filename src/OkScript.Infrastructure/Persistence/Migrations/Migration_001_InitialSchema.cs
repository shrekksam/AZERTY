namespace OkScript.Infrastructure.Persistence.Migrations;

public sealed class Migration_001_InitialSchema : IDatabaseMigration
{
    public int Version => DatabaseSchemaVersion.InitialSchema;
    public string Name => "InitialSchema";

    public string Sql => """
        CREATE TABLE IF NOT EXISTS SchemaMigrations (
            Version INTEGER PRIMARY KEY,
            AppliedAt TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS Executions (
            ExecutionId TEXT PRIMARY KEY,
            WorkflowId TEXT NOT NULL,
            WorkflowVersion INTEGER NOT NULL,
            DeviceSerial TEXT NOT NULL,
            State TEXT NOT NULL,
            CurrentNodeId TEXT,
            StartedAt TEXT,
            FinishedAt TEXT,
            ErrorCode TEXT,
            ErrorMessage TEXT,
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_Executions_DeviceSerial
        ON Executions(DeviceSerial);

        CREATE INDEX IF NOT EXISTS IX_Executions_State
        ON Executions(State);

        CREATE INDEX IF NOT EXISTS IX_Executions_CreatedAt
        ON Executions(CreatedAt);

        CREATE TABLE IF NOT EXISTS ExecutionEvents (
            EventId TEXT PRIMARY KEY,
            ExecutionId TEXT NOT NULL,
            DeviceSerial TEXT NOT NULL,
            NodeId TEXT,
            EventType TEXT NOT NULL,
            PayloadJson TEXT,
            CreatedAt TEXT NOT NULL,
            FOREIGN KEY (ExecutionId) REFERENCES Executions(ExecutionId)
        );

        CREATE INDEX IF NOT EXISTS IX_ExecutionEvents_Execution
        ON ExecutionEvents(ExecutionId, CreatedAt);
        """;
}
