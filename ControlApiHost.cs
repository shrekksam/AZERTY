using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OkScript.Application.Devices;
using OkScript.Application.Persistence;
using OkScript.Application.Recovery;
using OkScript.Application.Scheduling;
using OkScript.Application.Workflows;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Configuration;
using OkScript.ControlApi.Endpoints;
using OkScript.ControlApi.Middleware;
using OkScript.ControlApi.Services;
using OkScript.Infrastructure.LdPlayer;
using OkScript.Infrastructure.Persistence;
using OkScript.Infrastructure.Persistence.Repositories;

namespace OkScript.ControlApi;

/// <summary>Composition root of the control API. Tests can override services through the configure callback.</summary>
public static class ControlApiHost
{
    public static WebApplication Create(
        ControlApiOptions options,
        ApiSecurityOptions security,
        Action<IServiceCollection>? configureServices = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(security);
        options.Validate();
        security.Validate();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ControlApiHost).Assembly.GetName().Name,
            EnvironmentName = Environments.Production,
            Args = []
        });
        builder.WebHost.UseUrls($"http://{options.Host}:{options.Port}");

        var services = builder.Services;
        services.AddSingleton(options);
        services.AddSingleton(security);
        services.AddAuthentication(ApiAuthorizationPolicy.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, ApiAuthenticationHandler>(ApiAuthorizationPolicy.SchemeName, _ => { });
        services.AddApiAuthorization();

        var factory = new SqliteConnectionFactory(options.ResolveDatabasePath());
        services.AddSingleton(factory);
        services.AddSingleton<IPersistenceInitializer>(_ => new DatabaseInitializer(factory));
        services.AddSingleton(_ => new ExecutionRepository(factory));
        services.AddSingleton<IExecutionRepository>(provider => provider.GetRequiredService<ExecutionRepository>());
        services.AddSingleton<IExecutionHistoryRepository>(provider => provider.GetRequiredService<ExecutionRepository>());
        services.AddSingleton<IExecutionEventRepository>(_ => new ExecutionEventRepository(factory));
        services.AddSingleton<ICheckpointRepository>(_ => new CheckpointRepository(factory));
        services.AddSingleton<IActionJournalRepository>(_ => new ActionJournalRepository(factory));
        services.AddSingleton<IScheduleRepository>(_ => new ScheduleRepository(factory));
        services.AddSingleton(provider => new RecoveryEngine(
            provider.GetRequiredService<IExecutionRepository>(),
            provider.GetRequiredService<ICheckpointRepository>(),
            provider.GetRequiredService<IActionJournalRepository>()));

        services.AddSingleton<DeviceExecutionLockManager>();
        services.AddSingleton<DeviceCancellationRegistry>();
        services.AddSingleton<DeviceExecutionContextFactory>();
        services.AddSingleton(_ => new LdPlayerManager());
        services.AddSingleton(_ => new AdbBinaryCaptureService());
        services.AddSingleton<ISchedulerDeviceInventory, LdPlayerDeviceInventory>();
        services.AddSingleton<IWorkflowExecutionEngine>(provider => new McpWorkflowEngine(
            options.ResolveProjectDirectory(),
            provider.GetRequiredService<LdPlayerManager>(),
            provider.GetRequiredService<AdbBinaryCaptureService>()));
        services.AddSingleton<IControlApiService, ControlApiService>();
        services.AddHostedService<PersistenceStartupService>();

        configureServices?.Invoke(services);

        var app = builder.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseMiddleware<RequestAuditMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHealthEndpoints();
        app.MapDeviceEndpoints();
        app.MapWorkflowEndpoints();
        app.MapExecutionEndpoints();
        app.MapSchedulerEndpoints();
        return app;
    }
}

/// <summary>Applies the versioned SQLite migrations once when the host starts.</summary>
internal sealed class PersistenceStartupService : IHostedService
{
    private readonly IPersistenceInitializer _initializer;

    public PersistenceStartupService(IPersistenceInitializer initializer) =>
        _initializer = initializer ?? throw new ArgumentNullException(nameof(initializer));

    public Task StartAsync(CancellationToken cancellationToken) => _initializer.InitializeAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
