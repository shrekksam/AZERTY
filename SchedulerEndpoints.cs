using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Contracts;
using OkScript.ControlApi.Services;

namespace OkScript.ControlApi.Endpoints;

public static class SchedulerEndpoints
{
    public static IEndpointRouteBuilder MapSchedulerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/schedules", async (IControlApiService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetSchedulesAsync(cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(ApiAuthorizationPolicy.SchedulesRead)
            .WithName("GetSchedules");

        app.MapPost("/api/v1/schedules", async (
                CreateScheduleRequest request, IControlApiService service, CancellationToken cancellationToken) =>
            {
                var schedule = await service.CreateScheduleAsync(request, cancellationToken).ConfigureAwait(false);
                return Results.Created($"/api/v1/schedules/{schedule.ScheduleId}", schedule);
            })
            .RequireAuthorization(ApiAuthorizationPolicy.SchedulesWrite)
            .WithName("CreateSchedule");

        return app;
    }
}
