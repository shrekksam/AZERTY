namespace OkScript.Infrastructure.Persistence;

public sealed record DatabaseInitializationResult(
    string DatabasePath,
    int PreviousVersion,
    int CurrentVersion,
    IReadOnlyList<int> AppliedVersions,
    int LatestSupportedVersion);

/// <summary>Initializes the local SQLite database without overwriting existing data.</summary>
public sealed class DatabaseInitializer
{
    private readonly SqliteConnectionFactory _factory;
    private readonly DatabaseMigrationRunner _runner;

    public DatabaseInitializer(SqliteConnectionFactory factory, DatabaseMigrationRunner? runner = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _runner = runner ?? new DatabaseMigrationRunner(factory);
    }

    public async Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken = default)
    {
        var previousVersion = await _runner.GetCurrentVersionAsync(cancellationToken).ConfigureAwait(false);
        var applied = await _runner.ApplyPendingAsync(cancellationToken).ConfigureAwait(false);
        var currentVersion = await _runner.GetCurrentVersionAsync(cancellationToken).ConfigureAwait(false);
        return new DatabaseInitializationResult(
            _factory.DatabasePath, previousVersion, currentVersion, applied, _runner.LatestVersion);
    }
}
