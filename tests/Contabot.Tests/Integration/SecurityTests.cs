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
    private readonly FixedActor _actor = new();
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
        services.AddSingleton<ICurrentActor>(_actor);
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
        Assert.True((await setup.CreateFirstUserAsync("Test", "casa@example.com", "una-frase-larga-123")).IsSuccess);
        Assert.False(await setup.IsSetupRequiredAsync());

        var second = await setup.CreateFirstUserAsync("Test", "intruso@example.com", "otra-frase-larga-123");
        Assert.Equal("conflict", second.Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Rechaza_contrasenas_cortas()
    {
        await using var scope = _root.CreateAsyncScope();
        var setup = scope.ServiceProvider.GetRequiredService<IUserSetup>();

        var result = await setup.CreateFirstUserAsync("Test", "casa@example.com", "corta");
        Assert.True(result.IsFailure);
        Assert.True(await setup.IsSetupRequiredAsync()); // un fallo no consume la configuración inicial
    }

    [RequiresDatabaseFact]
    public async Task La_contrasena_se_guarda_con_hash_y_se_verifica()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<IUserSetup>().CreateFirstUserAsync("Test", "casa@example.com", "una-frase-larga-123");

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
        await sp.GetRequiredService<IUserSetup>().CreateFirstUserAsync("Test", "casa@example.com", "una-frase-larga-123");
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync("casa@example.com"))!;

        for (var i = 0; i < 5; i++) await users.AccessFailedAsync(user);

        Assert.True(await users.IsLockedOutAsync(user));
    }

    // ---- Tokens de API ----------------------------------------------------------------------

    private async Task<(AsyncServiceScope Scope, string OwnerId)> ScopeWithUserAsync()
    {
        var scope = _root.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUserSetup>().CreateFirstUserAsync("Test", "casa@example.com", "una-frase-larga-123");
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync("casa@example.com");
        _actor.Current = Actor.User(user!.Id, AppRole.Admin); // el primer usuario es administrador
        return (scope, user.Id);
    }

    private static ICommandHandler<TC, TR> Handler<TC, TR>(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<ICommandHandler<TC, TR>>();

    [RequiresDatabaseFact]
    public async Task Un_token_emitido_autentica_y_nunca_se_guarda_en_claro()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;

        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand("Home Assistant", ["accounts:read", "transactions:read"], 90))).Value;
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
            new IssueApiTokenCommand("x", ["accounts:read"], 90))).Value;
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
            new IssueApiTokenCommand("Temporal", ["accounts:read"], 30))).Value;
        var auth = Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope);

        Assert.True((await auth.HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, null))).IsSuccess);

        _clock.Advance(TimeSpan.FromDays(31));
        Assert.True((await auth.HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, null))).IsFailure);

        var listed = await scope.ServiceProvider.GetRequiredService<IApiTokenQueries>().ListMineAsync();
        Assert.Equal(ApiTokenStatus.Expired, Assert.Single(listed).Status);
    }

    [RequiresDatabaseFact]
    public async Task Revocar_un_token_lo_invalida_al_instante()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand("n8n", ["transactions:write"], 90))).Value;

        Assert.True((await Handler<RevokeApiTokenCommand, ApiTokenId>(scope).HandleAsync(new RevokeApiTokenCommand(issued.Id))).IsSuccess);

        Assert.True((await Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope)
            .HandleAsync(new AuthenticateApiTokenCommand(issued.PlainText, null))).IsFailure);
        var listed = await scope.ServiceProvider.GetRequiredService<IApiTokenQueries>().ListMineAsync();
        Assert.Equal(ApiTokenStatus.Revoked, Assert.Single(listed).Status);
    }

    [RequiresDatabaseFact]
    public async Task No_se_puede_revocar_el_token_de_otra_persona()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issued = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand("mio", ["accounts:read"], 90))).Value;

        _actor.Current = Actor.User("otro-usuario", AppRole.Admin); // ni siquiera un administrador toca los tokens ajenos
        var result = await Handler<RevokeApiTokenCommand, ApiTokenId>(scope).HandleAsync(new RevokeApiTokenCommand(issued.Id));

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
            Assert.True((await issue.HandleAsync(new IssueApiTokenCommand($"t{i}", ["accounts:read"], 30))).IsSuccess);

        Assert.Equal("conflict", (await issue.HandleAsync(new IssueApiTokenCommand("uno más", ["accounts:read"], 30))).Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Los_permisos_desconocidos_y_los_nombres_vacios_se_rechazan()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issue = Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope);

        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand("x", ["admin:all"], 30))).Error!.Code);
        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand("x", [], 30))).Error!.Code);
        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand(" ", ["accounts:read"], 30))).Error!.Code);
        Assert.Equal("validation", (await issue.HandleAsync(new IssueApiTokenCommand("x", ["accounts:read"], 9999))).Error!.Code);
    }

    // ---- Los tokens son de su dueño y nunca pueden más que él ---------------------------------

    [RequiresDatabaseFact]
    public async Task Un_token_solo_lleva_permisos_que_el_rol_de_su_dueno_tiene()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var issue = Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope);

        _actor.Current = Actor.User(owner, AppRole.Viewer);
        Assert.True((await issue.HandleAsync(new IssueApiTokenCommand("lectura", ["accounts:read"], 30))).IsSuccess);
        Assert.Equal("forbidden", (await issue.HandleAsync(new IssueApiTokenCommand("escritura", ["transactions:write"], 30))).Error!.Code);

        _actor.Current = Actor.User(owner, AppRole.Member);
        Assert.True((await issue.HandleAsync(new IssueApiTokenCommand("escritura", ["transactions:write"], 30))).IsSuccess);

        // Sin sesión (o como proceso interno) no hay dueño: no se emite.
        _actor.Current = Actor.Anonymous;
        Assert.Equal("unauthorized", (await issue.HandleAsync(new IssueApiTokenCommand("x", ["accounts:read"], 30))).Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Si_el_dueno_baja_de_rol_o_se_elimina_su_token_lo_refleja_al_instante()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var directory = scope.ServiceProvider.GetRequiredService<Contabot.Application.Users.IUserDirectory>();
        var auth = Handler<AuthenticateApiTokenCommand, AuthenticatedToken>(scope);

        var writer = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand("escribe", ["transactions:write"], 30))).Value;
        var both = (await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(
            new IssueApiTokenCommand("lee y escribe", ["accounts:read", "transactions:write"], 30))).Value;
        Assert.True((await auth.HandleAsync(new AuthenticateApiTokenCommand(writer.PlainText, null))).IsSuccess);

        // Pasa a solo lectura (hay que crear otro administrador antes: el único no puede bajar).
        await directory.CreateAsync("Otra", "otra@example.com", "una-frase-larga-123", AppRole.Admin);
        Assert.True((await directory.SetRoleAsync(owner, AppRole.Viewer)).IsSuccess);

        Assert.True((await auth.HandleAsync(new AuthenticateApiTokenCommand(writer.PlainText, null))).IsFailure); // solo tenía escritura
        var reduced = await auth.HandleAsync(new AuthenticateApiTokenCommand(both.PlainText, null));
        Assert.True(reduced.Value.Scopes.Has(ApiScope.AccountsRead));
        Assert.False(reduced.Value.Scopes.Has(ApiScope.TransactionsWrite));

        // Eliminado el dueño, sus tokens desaparecen.
        Assert.True((await directory.DeleteAsync(owner)).IsSuccess);
        Assert.True((await auth.HandleAsync(new AuthenticateApiTokenCommand(both.PlainText, null))).IsFailure);
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>().ApiTokens.AsNoTracking().ToListAsync());
    }

    [RequiresDatabaseFact]
    public async Task Cada_persona_ve_solo_sus_tokens()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        await Handler<IssueApiTokenCommand, IssuedApiTokenResult>(scope).HandleAsync(new IssueApiTokenCommand("mio", ["accounts:read"], 30));
        var queries = scope.ServiceProvider.GetRequiredService<IApiTokenQueries>();
        Assert.Single(await queries.ListMineAsync());

        _actor.Current = Actor.User("otra-persona", AppRole.Admin); // ni un administrador ve los de los demás
        Assert.Empty(await queries.ListMineAsync());
        _actor.Current = Actor.Anonymous;
        Assert.Empty(await queries.ListMineAsync());
    }

    [RequiresDatabaseFact]
    public async Task Cambiar_la_propia_contrasena_exige_la_actual()
    {
        var (scope, owner) = await ScopeWithUserAsync();
        await using var _ = scope;
        var change = Handler<Contabot.Application.Users.ChangeOwnPasswordCommand, string>(scope);

        Assert.True((await change.HandleAsync(new("equivocada-123456", "nueva-frase-larga-456"))).IsFailure);
        Assert.True((await change.HandleAsync(new("una-frase-larga-123", "corta"))).IsFailure);
        Assert.True((await change.HandleAsync(new("una-frase-larga-123", "nueva-frase-larga-456"))).IsSuccess);

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await users.CheckPasswordAsync((await users.FindByIdAsync(owner))!, "nueva-frase-larga-456"));
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
