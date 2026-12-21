using System.Security.Claims;
using Contabot.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;

namespace Contabot.Web.Services;

/// <summary>
/// Configuración del acceso con un proveedor OpenID Connect (Authentik, Keycloak, Authelia, Google…). Vacía = desactivado:
/// sin proveedor configurado no se registra nada y el formulario de entrada no cambia.
/// </summary>
public sealed record OidcSettings(
    string Authority, string ClientId, string ClientSecret, string DisplayName, bool RequireHttpsMetadata)
{
    public const string DefaultDisplayName = "OpenID Connect";

    public bool Enabled => Authority.Length > 0 && ClientId.Length > 0;

    public static OidcSettings From(IConfiguration configuration)
    {
        var section = configuration.GetSection("Oidc");
        return new OidcSettings(
            (section["Authority"] ?? string.Empty).Trim(),
            (section["ClientId"] ?? string.Empty).Trim(),
            section["ClientSecret"] ?? string.Empty,
            string.IsNullOrWhiteSpace(section["DisplayName"]) ? DefaultDisplayName : section["DisplayName"]!.Trim(),
            section.GetValue("RequireHttpsMetadata", true));
    }
}

public enum OidcOutcome
{
    Succeeded,
    NoEmail,
    EmailNotVerified,
    UnknownUser,
    LockedOut,
}

/// <summary>
/// Qué hacer con la identidad que devuelve el proveedor. Contabot es una instancia de hogar con usuarios creados por
/// quien la administra, así que el proveedor solo sirve para <b>entrar</b> con un correo que ya existe: nunca crea cuentas
/// ni cambia roles, y un correo que el proveedor no ha verificado no basta.
/// </summary>
public static class OidcLogin
{
    public const string Scheme = "oidc";
    public const string StartPath = "/acceso/oidc";
    public const string ReturnPath = "/acceso/oidc/retorno";

    public static string? EmailOf(ClaimsPrincipal principal) =>
        (principal.FindFirst("email") ?? principal.FindFirst(ClaimTypes.Email))?.Value?.Trim() is { Length: > 0 } email ? email : null;

    /// <summary>Solo se rechaza el correo marcado explícitamente como no verificado (algunos proveedores omiten la afirmación).</summary>
    public static bool IsVerified(ClaimsPrincipal principal) =>
        !bool.TryParse(principal.FindFirst("email_verified")?.Value, out var verified) || verified;

    public static async Task<(OidcOutcome Outcome, ApplicationUser? User)> ResolveAsync(
        ClaimsPrincipal principal, UserManager<ApplicationUser> users)
    {
        if (EmailOf(principal) is not { } email) return (OidcOutcome.NoEmail, null);
        if (!IsVerified(principal)) return (OidcOutcome.EmailNotVerified, null);
        if (await users.FindByEmailAsync(email) is not { } user) return (OidcOutcome.UnknownUser, null);
        if (await users.IsLockedOutAsync(user)) return (OidcOutcome.LockedOut, null);
        return (OidcOutcome.Succeeded, user);
    }
}
