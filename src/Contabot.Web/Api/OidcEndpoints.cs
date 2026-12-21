using Contabot.Application.Abstractions;
using Contabot.Infrastructure.Identity;
using Contabot.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace Contabot.Web.Api;

/// <summary>Entrada con un proveedor OpenID Connect: <c>/acceso/oidc</c> envía al proveedor y <c>/acceso/oidc/retorno</c> abre la sesión.</summary>
public static class OidcEndpoints
{
    public static IEndpointRouteBuilder MapContabotOidc(this IEndpointRouteBuilder app)
    {
        app.MapGet(OidcLogin.StartPath, (string? returnUrl) =>
            Results.Challenge(new AuthenticationProperties
            {
                RedirectUri = $"{OidcLogin.ReturnPath}?returnUrl={Uri.EscapeDataString(LocalRedirect.OrHome(returnUrl))}",
            }, [OidcLogin.Scheme])).AllowAnonymous();

        app.MapGet(OidcLogin.ReturnPath, async (
                HttpContext http, string? returnUrl, SignInManager<ApplicationUser> signIn, ILogger<OidcSettings> log) =>
            {
                var external = await http.AuthenticateAsync(IdentityConstants.ExternalScheme);
                await http.SignOutAsync(IdentityConstants.ExternalScheme);   // la cookie temporal no se queda
                if (!external.Succeeded || external.Principal is null) return Results.LocalRedirect("/login?error=oidc");

                var (outcome, user) = await OidcLogin.ResolveAsync(external.Principal, signIn.UserManager);
                if (outcome != OidcOutcome.Succeeded)
                {
                    log.LogWarning("Acceso con OpenID Connect rechazado: {Outcome}", outcome);
                    return Results.LocalRedirect($"/login?error=oidc-{outcome.ToString().ToLowerInvariant()}");
                }

                await signIn.SignInAsync(user!, isPersistent: true);
                if (Languages.IsSupported(user!.Language)) LanguageCookie.Set(http, user.Language!);
                return Results.LocalRedirect(LocalRedirect.OrHome(returnUrl));
            }).AllowAnonymous();

        return app;
    }
}
