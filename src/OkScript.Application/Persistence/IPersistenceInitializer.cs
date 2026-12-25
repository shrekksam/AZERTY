namespace OkScript.Application.Persistence;

public sealed record DatabaseInitializationResult(
    string DatabasePath,
    int PreviousVersion,
    int CurrentVersion,
    IReadOnlyList<int> AppliedVersions,
    int LatestSupportedVersion);

/// <summary>Persistence contract for database initialization and versioned migrations.</summary>
public interface IPersistenceInitializer
{
    /// <summary>Applies pending migrations without overwriting existing data and reports the resulting version.</summary>
    Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken = default);
}
