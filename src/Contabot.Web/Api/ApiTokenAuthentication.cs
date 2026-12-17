using System.Security.Claims;
using System.Text.Encodings.Web;
using Contabot.Application.Abstractions;
using Contabot.Application.Security;
using Contabot.Domain.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Contabot.Web.Api;

public static class ApiAuth
{
    public const string Scheme = "ApiToken";
    public const string ScopeClaim = "scope";
    public const string TokenIdClaim = "token_id";

    /// <summary>Cualquier token válido, sin exigir un permiso concreto.</summary>
    public const string AnyTokenPolicy = "api:any";

    public static string PolicyFor(ApiScope scope) => $"api:{ApiScopeNames.Of(scope)}";
}

/// <summary>
/// Autenticación de integraciones: <c>Authorization: Bearer ctb_…</c>. Es un esquema aparte del de cookies:
/// un token no abre la interfaz y una cookie no abre la API.
/// </summary>
public sealed class ApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string BearerPrefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var authenticate = Context.RequestServices
            .GetRequiredService<ICommandHandler<AuthenticateApiTokenCommand, AuthenticatedToken>>();
        var result = await authenticate.HandleAsync(new AuthenticateApiTokenCommand(
            header[BearerPrefix.Length..].Trim(), Context.Connection.RemoteIpAddress?.ToString()));

        if (result.IsFailure) return AuthenticateResult.Fail("Token no válido.");

        var token = result.Value;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, token.OwnerId),
            new(ApiAuth.TokenIdClaim, token.TokenId.Value.ToString()),
            new(ClaimTypes.Name, token.Name),
        };
        claims.AddRange(token.Scopes.Values.Select(s => new Claim(ApiAuth.ScopeClaim, ApiScopeNames.Of(s))));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }
}
