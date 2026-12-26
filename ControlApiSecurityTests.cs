using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Configuration;
using OkScript.ControlApi.Contracts;
using OkScript.ControlApi.Middleware;
using Xunit;

namespace OkScript.ControlApi.Tests;

public sealed class ControlApiSecurityTests
{
    private const string Key = "super-secret-api-key-0123456789";

    [Fact]
    public void Security_options_require_at_least_one_valid_key()
    {
        Assert.Throws<ArgumentException>(() => new ApiSecurityOptions().Validate());
        Assert.Throws<ArgumentException>(() => new ApiSecurityOptions
        {
            ApiKeys = [new ApiKeyDefinition("operator", "short", ApiAuthorizationPolicy.AllScopes)]
        }.Validate());
        Assert.Throws<ArgumentException>(() => new ApiSecurityOptions
        {
            ApiKeys = [new ApiKeyDefinition("operator", Key, ["unknown.scope"])]
        }.Validate());
        new ApiSecurityOptions
        {
            ApiKeys = [new ApiKeyDefinition("operator", Key, ApiAuthorizationPolicy.AllScopes)]
        }.Validate();
    }

    [Fact]
    public void Options_reject_non_loopback_host_without_allow_remote()
    {
        var options = new ControlApiOptions { Host = "0.0.0.0", ProjectDirectory = Path.GetTempPath() };
        Assert.Throws<ArgumentException>(() => options.Validate());
        var allowed = options with { AllowRemote = true };
        allowed.Validate();
    }

    [Fact]
    public async Task Request_audit_middleware_rejects_remote_client_by_default()
    {
        var nextCalled = false;
        var middleware = new RequestAuditMiddleware(
            _ => { nextCalled = true; return Task.CompletedTask; },
            new ControlApiOptions { ProjectDirectory = Path.GetTempPath() },
            new ListLogger<RequestAuditMiddleware>());
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body).ReadToEndAsync();
        Assert.Contains("remote_forbidden", body);
    }

    [Fact]
    public async Task Request_audit_middleware_logs_audit_line_without_api_key()
    {
        var logger = new ListLogger<RequestAuditMiddleware>();
        var middleware = new RequestAuditMiddleware(
            context => { context.Response.StatusCode = StatusCodes.Status200OK; return Task.CompletedTask; },
            new ControlApiOptions { ProjectDirectory = Path.GetTempPath() },
            logger);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Method = "GET";
        context.Request.Path = "/api/v1/health";
        context.Request.Headers["X-API-Key"] = Key;

        await middleware.InvokeAsync(context);

        Assert.Single(logger.Messages);
        Assert.Contains("audit GET /api/v1/health 200", logger.Messages[0]);
        Assert.DoesNotContain(Key, logger.Messages[0]);
    }

    [Fact]
    public async Task Exception_middleware_maps_api_errors_and_hides_unexpected_details()
    {
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new ApiException(StatusCodes.Status409Conflict, "device_busy", "Appareil occupe."),
            new ListLogger<ExceptionHandlingMiddleware>());
        var conflict = NewContext();
        await middleware.InvokeAsync(conflict);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.Response.StatusCode);
        Assert.Contains("device_busy", await ReadBodyAsync(conflict));

        var failing = new ExceptionHandlingMiddleware(
            _ => throw new InvalidOperationException("secret interne " + Key),
            new ListLogger<ExceptionHandlingMiddleware>());
        var context = NewContext();
        await failing.InvokeAsync(context);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        var body = await ReadBodyAsync(context);
        Assert.Contains("internal_error", body);
        Assert.DoesNotContain("secret interne", body);
        Assert.DoesNotContain(Key, body);
    }

    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body, Encoding.UTF8).ReadToEndAsync();
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
