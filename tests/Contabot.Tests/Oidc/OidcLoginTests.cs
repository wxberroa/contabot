using System.Security.Claims;
using Contabot.Infrastructure.Identity;
using Contabot.Tests.Integration;
using Contabot.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Tests.Oidc;

public sealed class OidcSettingsTests
{
    private static OidcSettings Read(params (string, string?)[] values) =>
        OidcSettings.From(new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Item1, v.Item2))).Build());

    [Fact]
    public void Sin_configuracion_el_acceso_esta_desactivado()
    {
        var settings = Read();
        Assert.False(settings.Enabled);
        Assert.Equal(OidcSettings.DefaultDisplayName, settings.DisplayName);
        Assert.True(settings.RequireHttpsMetadata);
    }

    [Fact]
    public void Hace_falta_proveedor_e_id_de_cliente_y_se_recortan_los_espacios()
    {
        Assert.False(Read(("Oidc:Authority", "https://sso.example.com")).Enabled);
        Assert.False(Read(("Oidc:ClientId", "contabot")).Enabled);

        var settings = Read(("Oidc:Authority", " https://sso.example.com "), ("Oidc:ClientId", " contabot "), ("Oidc:DisplayName", " Authentik "), ("Oidc:RequireHttpsMetadata", "false"));
        Assert.True(settings.Enabled);
        Assert.Equal("https://sso.example.com", settings.Authority);
        Assert.Equal("contabot", settings.ClientId);
        Assert.Equal("Authentik", settings.DisplayName);
        Assert.False(settings.RequireHttpsMetadata);
    }
}

public sealed class OidcClaimsTests
{
    private static ClaimsPrincipal Of(params (string, string)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Item1, c.Item2)), "oidc"));

    [Fact]
    public void El_correo_sale_de_la_afirmacion_email_o_de_la_clasica()
    {
        Assert.Equal("ana@example.com", OidcLogin.EmailOf(Of(("email", " ana@example.com "))));
        Assert.Equal("bea@example.com", OidcLogin.EmailOf(Of((ClaimTypes.Email, "bea@example.com"))));
        Assert.Null(OidcLogin.EmailOf(Of(("email", " "))));
        Assert.Null(OidcLogin.EmailOf(Of()));
    }

    [Fact]
    public void Solo_se_rechaza_un_correo_marcado_como_no_verificado()
    {
        Assert.True(OidcLogin.IsVerified(Of()));
        Assert.True(OidcLogin.IsVerified(Of(("email_verified", "true"))));
        Assert.True(OidcLogin.IsVerified(Of(("email_verified", "raro"))));
        Assert.False(OidcLogin.IsVerified(Of(("email_verified", "false"))));
    }
}

public sealed class OidcResolveTests(ApiHost host) : IClassFixture<ApiHost>
{
    private static ClaimsPrincipal Of(params (string, string)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Item1, c.Item2)), "oidc"));

    [RequiresDatabaseFact]
    public async Task Solo_entra_quien_ya_tiene_usuario_con_un_correo_verificado_y_sin_bloqueo()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var (ok, user) = await OidcLogin.ResolveAsync(Of(("email", "API@example.com")), users);
        Assert.Equal(OidcOutcome.Succeeded, ok);
        Assert.Equal("api@example.com", user!.Email, ignoreCase: true);

        Assert.Equal(OidcOutcome.NoEmail, (await OidcLogin.ResolveAsync(Of(), users)).Outcome);
        Assert.Equal(OidcOutcome.EmailNotVerified, (await OidcLogin.ResolveAsync(Of(("email", "api@example.com"), ("email_verified", "false")), users)).Outcome);
        Assert.Equal(OidcOutcome.UnknownUser, (await OidcLogin.ResolveAsync(Of(("email", "intruso@example.com")), users)).Outcome);

        await users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(10));
        Assert.Equal(OidcOutcome.LockedOut, (await OidcLogin.ResolveAsync(Of(("email", "api@example.com")), users)).Outcome);
        await users.SetLockoutEndDateAsync(user, null);
    }
}
