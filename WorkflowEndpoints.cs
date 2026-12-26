using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Services;

namespace OkScript.ControlApi.Endpoints;

public static class WorkflowEndpoints
{
    public static IEndpointRouteBuilder MapWorkflowEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/workflows", async (IControlApiService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetWorkflowsAsync(cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(ApiAuthorizationPolicy.WorkflowsRead)
            .WithName("GetWorkflows");
        return app;
    }
}
