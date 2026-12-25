using System.Globalization;
using Microsoft.Data.Sqlite;
using OkScript.Infrastructure.Persistence.Migrations;

namespace OkScript.Infrastructure.Persistence;

public interface IDatabaseMigration
{
    int Version { get; }
    string Name { get; }
    string Sql { get; }
}

/// <summary>Applies pending SQLite migrations one transaction per version. Never drops existing data.</summary>
public sealed class DatabaseMigrationRunner
{
    private const string SchemaMigrationsTable = "SchemaMigrations";
    private readonly SqliteConnectionFactory _factory;
    private readonly IReadOnlyList<IDatabaseMigration> _migrations;

    public DatabaseMigrationRunner(SqliteConnectionFactory factory, IEnumerable<IDatabaseMigration>? migrations = null)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        var list = (migrations ?? DefaultMigrations()).OrderBy(m => m.Version).ToList();
        if (list.Count == 0) throw new ArgumentException("Au moins une migration est requise.", nameof(migrations));
        if (list.Any(m => m is null)) throw new ArgumentException("Migration nulle.", nameof(migrations));
        if (list.Any(m => m.Version <= 0)) throw new ArgumentException("Version de migration invalide.", nameof(migrations));
        if (list.GroupBy(m => m.Version).Any(g => g.Count() > 1))
            throw new ArgumentException("Version de migration dupliquee.", nameof(migrations));
        if (list.Any(m => string.IsNullOrWhiteSpace(m.Sql)))
            throw new ArgumentException("SQL de migration vide.", nameof(migrations));
        _migrations = list;
    }

    public static IReadOnlyList<IDatabaseMigration> DefaultMigrations() =>
    [
        new Migration_001_InitialSchema(),
        new Migration_002_ActionJournal(),
        new Migration_003_Checkpoints(),
        new Migration_004_Scheduling()
    ];

    public int LatestVersion => _migrations.Max(m => m.Version);

    public async Task<int> GetCurrentVersionAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        if (!await TableExistsAsync(connection, SchemaMigrationsTable, cancellationToken).ConfigureAwait(false))
            return DatabaseSchemaVersion.Empty;
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COALESCE(MAX(Version), 0) FROM {SchemaMigrationsTable};";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    public async Task<IReadOnlyList<int>> ApplyPendingAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var bootstrap = connection.CreateCommand())
        {
            bootstrap.CommandText = $"""
                CREATE TABLE IF NOT EXISTS {SchemaMigrationsTable} (
                    Version INTEGER PRIMARY KEY,
                    AppliedAt TEXT NOT NULL
                );
                """;
            await bootstrap.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var applied = await GetAppliedVersionsAsync(connection, cancellationToken).ConfigureAwait(false);
        var current = applied.Count == 0 ? DatabaseSchemaVersion.Empty : applied.Max();
        if (current > LatestVersion)
            throw new InvalidOperationException(
                $"La base SQLite (version {current}) est plus recente que cette application (version {LatestVersion}); aucune migration n'est appliquee.");

        var newlyApplied = new List<int>();
        foreach (var migration in _migrations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (applied.Contains(migration.Version)) continue;

            // BEGIN IMMEDIATE serializes concurrent migrators (for example two application instances
            // opening the same database). The version is re-checked inside the write transaction.
            using var transaction = connection.BeginTransaction(deferred: false);
            try
            {
                if (await IsAppliedAsync(connection, transaction, migration.Version, cancellationToken).ConfigureAwait(false))
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    applied.Add(migration.Version);
                    continue;
                }
                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = migration.Sql;
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = $"INSERT INTO {SchemaMigrationsTable} (Version, AppliedAt) VALUES ($version, $appliedAt);";
                    insert.Parameters.AddWithValue("$version", migration.Version);
                    insert.Parameters.AddWithValue("$appliedAt", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                applied.Add(migration.Version);
                newlyApplied.Add(migration.Version);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }

        return newlyApplied;
    }

    private static async Task<bool> IsAppliedAsync(SqliteConnection connection, SqliteTransaction transaction, int version, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT COUNT(*) FROM {SchemaMigrationsTable} WHERE Version = $version;";
        command.Parameters.AddWithValue("$version", version);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<HashSet<int>> GetAppliedVersionsAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var versions = new HashSet<int>();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Version FROM {SchemaMigrationsTable} ORDER BY Version;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            versions.Add(reader.GetInt32(0));
        return versions;
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string tableName, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", tableName);
        var count = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return count > 0;
    }
}
