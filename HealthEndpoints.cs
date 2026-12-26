using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Services;

namespace OkScript.ControlApi.Endpoints;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/health", async (IControlApiService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetHealthAsync(cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(ApiAuthorizationPolicy.HealthRead)
            .WithName("GetHealth");
        return app;
    }
}
