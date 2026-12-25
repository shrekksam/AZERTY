namespace OkScript.Infrastructure.Persistence;

public static class DatabaseSchemaVersion
{
    public const int Empty = 0;
    public const int InitialSchema = 1;
    public const int ActionJournal = 2;
    public const int Checkpoints = 3;
    public const int Current = 3;

    public static readonly IReadOnlyList<int> All = [InitialSchema, ActionJournal, Checkpoints];
}
