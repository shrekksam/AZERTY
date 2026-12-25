namespace OkScript.Infrastructure.Persistence.Migrations;

public sealed class Migration_002_ActionJournal : IDatabaseMigration
{
    public int Version => DatabaseSchemaVersion.ActionJournal;
    public string Name => "ActionJournal";

    public string Sql => """
        CREATE TABLE IF NOT EXISTS ActionJournal (
            ActionId TEXT PRIMARY KEY,
            ExecutionId TEXT NOT NULL,
            DeviceSerial TEXT NOT NULL,
            NodeId TEXT NOT NULL,
            ActionType TEXT NOT NULL,
            ActionState TEXT NOT NULL,
            RequestJson TEXT,
            ResultJson TEXT,
            PreparedAt TEXT NOT NULL,
            SubmittedAt TEXT,
            ConfirmedAt TEXT,
            ErrorMessage TEXT,
            FOREIGN KEY (ExecutionId) REFERENCES Executions(ExecutionId)
        );

        CREATE INDEX IF NOT EXISTS IX_ActionJournal_Execution
        ON ActionJournal(ExecutionId);

        CREATE INDEX IF NOT EXISTS IX_ActionJournal_Device
        ON ActionJournal(DeviceSerial);

        CREATE INDEX IF NOT EXISTS IX_ActionJournal_State
        ON ActionJournal(ActionState);
        """;
}
