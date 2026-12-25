using Microsoft.Data.Sqlite;

namespace OkScript.Infrastructure.Persistence;

/// <summary>
/// Creates SQLite connections against one database file. The default location is a
/// user-data directory, never the application installation folder.
/// </summary>
public sealed class SqliteConnectionFactory
{
    public SqliteConnectionFactory() : this(GetDefaultDatabasePath())
    {
    }

    public SqliteConnectionFactory(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("Le chemin de la base SQLite est obligatoire.", nameof(databasePath));
        DatabasePath = Path.GetFullPath(databasePath);
    }

    public string DatabasePath { get; }

    public static string GetDefaultDatabasePath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
            throw new InvalidOperationException("Le repertoire de donnees utilisateur est introuvable.");
        return Path.Combine(root, "OkScriptHybrid", "data", "okscript.db");
    }

    public SqliteConnection CreateConnection()
    {
        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false
        };
        return new SqliteConnection(builder.ToString());
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = CreateConnection();
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
