using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OkScript.ControlApi.Configuration;
using OkScript.ControlApi.Contracts;

namespace OkScript.ControlApi.Authentication;

/// <summary>
/// API key authentication: the key travels in one configured header and is compared in constant time
/// against SHA-256 hashes of the configured keys. The presented key is never logged.
/// </summary>
public sealed class ApiAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ApiSecurityOptions _security;

    public ApiAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ApiSecurityOptions security)
        : base(options, logger, encoder)
    {
        _security = security ?? throw new ArgumentNullException(nameof(security));
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(_security.HeaderName, out var values) || values.Count != 1)
            return Task.FromResult(AuthenticateResult.Fail("Cle API absente."));
        var presented = values[0];
        if (string.IsNullOrWhiteSpace(presented))
            return Task.FromResult(AuthenticateResult.Fail("Cle API vide."));

        var presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(presented.Trim()));
        ApiKeyDefinition? matched = null;
        foreach (var candidate in _security.ApiKeys)
        {
            var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(candidate.Key));
            if (CryptographicOperations.FixedTimeEquals(presentedHash, expectedHash)) matched = candidate;
        }
        if (matched is null)
            return Task.FromResult(AuthenticateResult.Fail("Cle API invalide."));

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, matched.Name),
            new(ClaimTypes.Name, matched.Name)
        };
        foreach (var scope in matched.Scopes)
            claims.Add(new Claim(ApiAuthorizationPolicy.ScopeClaimType, scope));
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.ContentType = "application/json; charset=utf-8";
        return Response.WriteAsync(JsonSerializer.Serialize(
            new ApiErrorDto("unauthorized", "Authentification requise : fournissez une cle API valide."), JsonOptions));
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        Response.ContentType = "application/json; charset=utf-8";
        return Response.WriteAsync(JsonSerializer.Serialize(
            new ApiErrorDto("forbidden", "Autorisation insuffisante pour cette operation."), JsonOptions));
    }
}
