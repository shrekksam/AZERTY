using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Services;

namespace OkScript.ControlApi.Endpoints;

public static class DeviceEndpoints
{
    public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/devices", async (IControlApiService service, CancellationToken cancellationToken) =>
                Results.Ok(await service.GetDevicesAsync(cancellationToken).ConfigureAwait(false)))
            .RequireAuthorization(ApiAuthorizationPolicy.DevicesRead)
            .WithName("GetDevices");
        return app;
    }
}
