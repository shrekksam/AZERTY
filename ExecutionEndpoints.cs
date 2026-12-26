using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Contracts;
using OkScript.ControlApi.Services;

namespace OkScript.ControlApi.Endpoints;

public static class ExecutionEndpoints
{
    public static IEndpointRouteBuilder MapExecutionEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/executions", async (
                StartExecutionRequest request, IControlApiService service, CancellationToken cancellationToken) =>
            {
                var execution = await service.StartExecutionAsync(request, cancellationToken).ConfigureAwait(false);
                return Results.Created($"/api/v1/executions/{execution.ExecutionId}", execution);
            })
            .RequireAuthorization(ApiAuthorizationPolicy.ExecutionsWrite)
            .WithName("StartExecution");

        app.MapGet("/api/v1/executions/{id}", async (
                string id, IControlApiService service, CancellationToken cancellationToken) =>
            {
                var execution = await service.GetExecutionAsync(id, cancellationToken).ConfigureAwait(false);
                return execution is null
                    ? Results.NotFound(new ApiErrorDto("not_found", $"Execution '{id}' introuvable."))
                    : Results.Ok(execution);
            })
            .RequireAuthorization(ApiAuthorizationPolicy.ExecutionsRead)
            .WithName("GetExecution");

        app.MapPost("/api/v1/executions/{id}/cancel", async (
                string id, IControlApiService service, CancellationToken cancellationToken) =>
            {
                await service.CancelExecutionAsync(id, cancellationToken).ConfigureAwait(false);
                var execution = await service.GetExecutionAsync(id, cancellationToken).ConfigureAwait(false);
                return Results.Accepted($"/api/v1/executions/{id}", execution);
            })
            .RequireAuthorization(ApiAuthorizationPolicy.ExecutionsWrite)
            .WithName("CancelExecution");

        app.MapPost("/api/v1/executions/{id}/resume", async (
                string id, IControlApiService service, CancellationToken cancellationToken) =>
            {
                var execution = await service.ResumeExecutionAsync(id, cancellationToken).ConfigureAwait(false);
                return Results.Accepted($"/api/v1/executions/{id}", execution);
            })
            .RequireAuthorization(ApiAuthorizationPolicy.ExecutionsWrite)
            .WithName("ResumeExecution");

        app.MapGet("/api/v1/history", async (
                string? device, int? limit, IControlApiService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetHistoryAsync(device, limit, cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(ApiAuthorizationPolicy.HistoryRead)
            .WithName("GetHistory");

        return app;
    }
}
