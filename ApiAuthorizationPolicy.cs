using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace OkScript.ControlApi.Authentication;

/// <summary>Explicit scopes required by each endpoint family; policy names are the scope names.</summary>
public static class ApiAuthorizationPolicy
{
    public const string SchemeName = "ApiKey";
    public const string ScopeClaimType = "scope";

    public const string HealthRead = "health.read";
    public const string DevicesRead = "devices.read";
    public const string WorkflowsRead = "workflows.read";
    public const string ExecutionsRead = "executions.read";
    public const string ExecutionsWrite = "executions.write";
    public const string HistoryRead = "history.read";
    public const string SchedulesRead = "schedules.read";
    public const string SchedulesWrite = "schedules.write";

    public static readonly IReadOnlyList<string> AllScopes =
    [
        HealthRead,
        DevicesRead,
        WorkflowsRead,
        ExecutionsRead,
        ExecutionsWrite,
        HistoryRead,
        SchedulesRead,
        SchedulesWrite
    ];

    public static bool IsKnownScope(string? scope) =>
        !string.IsNullOrWhiteSpace(scope) && AllScopes.Contains(scope.Trim(), StringComparer.Ordinal);

    public static IServiceCollection AddApiAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            foreach (var scope in AllScopes)
            {
                options.AddPolicy(scope, policy => policy
                    .AddAuthenticationSchemes(SchemeName)
                    .RequireAuthenticatedUser()
                    .RequireClaim(ScopeClaimType, scope));
            }
        });
        return services;
    }
}
