namespace OkScript.Infrastructure.Persistence.Migrations;

public sealed class Migration_003_Checkpoints : IDatabaseMigration
{
    public int Version => DatabaseSchemaVersion.Checkpoints;
    public string Name => "Checkpoints";

    public string Sql => """
        CREATE TABLE IF NOT EXISTS Checkpoints (
            CheckpointId TEXT PRIMARY KEY,
            ExecutionId TEXT NOT NULL,
            DeviceSerial TEXT NOT NULL,
            NodeId TEXT,
            VariablesJson TEXT NOT NULL,
            LoopCountersJson TEXT NOT NULL,
            CompletedNodesJson TEXT NOT NULL,
            ExecutionState TEXT NOT NULL,
            StateHash TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            FOREIGN KEY (ExecutionId) REFERENCES Executions(ExecutionId)
        );

        CREATE INDEX IF NOT EXISTS IX_Checkpoints_Execution
        ON Checkpoints(ExecutionId, CreatedAt);

        CREATE INDEX IF NOT EXISTS IX_Checkpoints_Device
        ON Checkpoints(DeviceSerial);
        """;
}
