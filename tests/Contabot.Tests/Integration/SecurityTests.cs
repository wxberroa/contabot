using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Application.Security;
using Contabot.Domain.Security;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Contabot.Tests.Integration;

/// <summary>Seguridad sobre PostgreSQL real: alta del primer usuario, cierre del registro y política de contraseñas.</summary>
public sealed class SecurityTests : IAsyncLifetime
{
    private readonly string _database = $"contabot_sec_{Guid.NewGuid():N}";
    private readonly TestClock _clock = new();
    private ServiceProvider _root = null!;
    private string _server = string.Empty;

    public async Task InitializeAsync()
    {
        _server = Environment.GetEnvironmentVariable(RequiresDatabaseFactAttribute.Variable) ?? string.Empty;
        if (_server.Length == 0) return;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddApplication();
        services.AddInfrastructureIdentity($"{_server};Database={_database}");
        _root = services.BuildServiceProvider();

        await using var scope = _root.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_server.Length == 0) return;
        await _root.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection($"{_server};Database=postgres");
        await admin.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", admin);
        await cmd.ExecuteNonQueryAsync();
    }

    [RequiresDatabaseFact]
    public async Task El_primer_usuario_se_crea_y_el_registro_queda_cerrado()
    {
        await using var scope = _root.CreateAsyncScope();
        var setup = scope.ServiceProvider.GetRequiredService<IUserSetup>();

        Assert.True(await setup.IsSetupRequiredAsync());
        Assert.True((await setup.CreateFirstUserAsync("casa@example.com", "una-frase-larga-123")).IsSuccess);
        Assert.False(await setup.IsSetupRequiredAsync());

        var second = await setup.CreateFirstUserAsync("intruso@example.com", "otra-frase-larga-123");
        Assert.Equal("conflict", second.Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Rechaza_contrasenas_cortas()
    {
        await using var scope = _root.CreateAsyncScope();
        var setup = scope.ServiceProvider.GetRequiredService<IUserSetup>();

        var result = await setup.CreateFirstUserAsync("casa@example.com", "corta");
        Assert.True(result.IsFailure);
        Assert.True(await setup.IsSetupRequiredAsync()); // un fallo no consume la configuración inicial
    }

    [RequiresDatabaseFact]
    public async Task La_contrasena_se_guarda_con_hash_y_se_verifica()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<IUserSetup>().CreateFirstUserAsync("casa@example.com", "una-frase-larga-123");

        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync("casa@example.com");

        Assert.NotNull(user);
        Assert.DoesNotContain("una-frase-larga-123", user.PasswordHash);
        Assert.True(await users.CheckPasswordAsync(user, "una-frase-larga-123"));
        Assert.False(await users.CheckPasswordAsync(user, "contrasena-incorrecta"));
    }

    [RequiresDatabaseFact]
    public async Task Tras_varios_fallos_la_cuenta_se_bloquea()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<IUserSetup>().CreateFirstUserAsync("casa@example.com", "una-frase-larga-123");
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync("casa@example.com"))!;

        for (var i = 0; i < 5; i++) await users.AccessFailedAsync(user);

        Assert.True(await users.IsLockedOutAsync(user));
    }

    // ---- Tokens de API ----------------------------------------------------------------------

    private async Task<(AsyncServiceScope Scope, string OwnerId)> ScopeWithUserAsync()
    {
        var scope = _root.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUserSetup>().CreateFirstUserAsync("casa@example.com", "una-frase-larga-123");
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync("casa@example.com");
        return (scope, user!.Id);
    }

    private static ICommandHandler<TC, TR> Handler<TC, TR>(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<ICommandHandler<TC, TR>>();

    [RequiresDatabaseFact]
    public async Task Un_token_emitido_autentica_y_nunca_se_guarda_en_claro()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;

        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand(owner, "Home Assistant", ["accounts:read", "transactions:read"], 90))).Value;
        Assert.StartsWith("ctb_", issued.PlainText);

        var auth = await Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope)
            .HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, "192.168.1.20"));
        Assert.True(auth.IsSuccess);
        Assert.Equal(owner, auth.Value.OwnerId);
        Assert.True(auth.Value.Scopes.Has(ApiScope.AccountsRead));
        Assert.False(auth.Value.Scopes.Has(ApiScope.TransactionsWrite));

        // En la base de datos solo hay un hash: el secreto en claro no aparece en ninguna columna.
        var db = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
        var secret = issued.PlainText.Split('_', 3)[2];
        var row = await db.ApiTokens.AsNoTracking().SingleAsync();
        Assert.Equal(32, row.SecretHash.Length);
        Assert.DoesNotContain(secret, row.PublicId + row.Name + row.Scopes.ToStorage());
        Assert.Equal("192.168.1.20", row.LastUsedIp);
    }

    [RequiresDatabaseFact]
    public async Task Los_secretos_incorrectos_y_los_formatos_raros_no_autentican()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand(owner, "x", ["accounts:read"], 90))).Value;
        var publicId = issued.PlainText.Split('_', 3)[1];
        var auth = Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope);

        foreach (var bad in new[] { $"ctb_{publicId}_secreto-equivocado", "ctb_0000000000000000_loquesea", "basura", "", null })
        {
            var result = await auth.HandleAsync(new AuthenticateApiTokenCommand(bad, null));
            Assert.Equal("unauthorized", result.Error!.Code); // siempre el mismo error: no revela qué falló
        }
    }

    [RequiresDatabaseFact]
    public async Task Un_token_caducado_deja_de_funcionar()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand(owner, "Temporal", ["accounts:read"], 30))).Value;
        var auth = Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope);

        Assert.True((await auth.HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, null))).IsSuccess);

        _clock.Advance(TimeSpan.FromDays(31));
        Assert.True((await auth.HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, null))).IsFailure);

        var listed = await scope.ServiceProvider.GetRequiredService<IApiTokenQueries>().ListAsync(owner);
        Assert.Equal(ApiTokenStatus.Expired, Assert.Single(listed).Status);
    }

    [RequiresDatabaseFact]
    public async Task Revocar_un_token_lo_invalida_al_instante()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand(owner, "n8n", ["transactions:write"], 90))).Value;

        Assert.True((await Handler<RevokeApiTokenCommand, ApiTokenId>(scope).HandleAsync(new RevokeApiTokenCommand(owner, issued.Id))).IsSuccess);

        Assert.True((await Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope)
            .HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, null))).IsFailure);
        var listed = await scope.ServiceProvider.GetRequiredService<IApiTokenQueries>().ListAsync(owner);
        Assert.Equal(ApiTokenStatus.Revoked, Assert.Single(listed).Status);
    }

    [RequiresDatabaseFact]
    public async Task No_se_puede_revocar_el_token_de_otra_persona()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand(owner, "mio", ["accounts:read"], 90))).Value;

        var result = await Handler<RevokeApiTokenCommand, ApiTokenId>(scope).HandleAsync(new RevokeApiTokenCommand("otro-usuario", issued.Id));

        Assert.Equal("not_found", result.Error!.Code);
        Assert.True((await Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope)
            .HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, null))).IsSuccess); // sigue vivo
    }

    [RequiresDatabaseFact]
    public async Task Hay_un_maximo_de_tokens_activos_por_usuario()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issue = Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope);

        for (var i = 0; i < 25; i++)
            Assert.True((await issue.HandleAsync(new IssueApiTokenCommand(owner, $"t{i}", ["accounts:read"], 30))).IsSuccess);

        Assert.Equal("conflict", (await issue.HandleAsync(new IssueApiTokenCommand(owner, "uno más", ["accounts:read"], 30))).Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Los_permisos_desconocidos_y_los_nombres_vacios_se_rechazan()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issue = Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope);

        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand(owner, "x", ["admin:all"], 30))).Error!.Code);
        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand(owner, "x", [], 30))).Error!.Code);
        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand(owner, " ", ["accounts:read"], 30))).Error!.Code);
        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand(owner, "x", ["accounts:read"], 9999))).Error!.Code);
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
