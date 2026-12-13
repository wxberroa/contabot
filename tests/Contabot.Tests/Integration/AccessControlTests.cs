using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Currencies;
using Contabot.Application.Users;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Identity;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Contabot.Tests.Integration;

/// <summary>Roles, gestión de usuarios y configuración guiada, sobre PostgreSQL real.</summary>
public sealed class AccessControlTests : IAsyncLifetime
{
    private readonly string _database = $"contabot_ac_{Guid.NewGuid():N}";
    private readonly FixedActor _actor = new();
    private ServiceProvider _root = null!;
    private string _server = string.Empty;

    public async Task InitializeAsync()
    {
        _server = Environment.GetEnvironmentVariable(RequiresDatabaseFactAttribute.Variable) ?? string.Empty;
        if (_server.Length == 0) return;

        var connection = $"{_server};Database={_database}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddApplication();
        services.AddSingleton<ICurrentActor>(_actor);
        services.AddInfrastructure(connection);
        services.AddInfrastructureIdentity(connection);
        _root = services.BuildServiceProvider();

        await using var scope = _root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ContabotDbContext>();
        await db.Database.MigrateAsync();
        await DbSeeder.SeedAsync(db);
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
    public async Task Cada_rol_puede_hacer_solo_lo_suyo()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var setDefault = sp.GetRequiredService<ICommandHandler<SetDefaultCurrencyCommand, string>>();

        _actor.Current = Actor.System;
        var account = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 100m))).Value;
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var spend = new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2026, 12, 1), 5m, account, Payee: "Bar");

        _actor.Current = Actor.Anonymous;
        Assert.Equal("unauthorized", (await record.HandleAsync(spend)).Error!.Code);

        _actor.Current = Actor.User("u1", AppRole.Viewer);
        Assert.Equal("forbidden", (await record.HandleAsync(spend)).Error!.Code);        // solo lectura: no escribe

        _actor.Current = Actor.User("u2", AppRole.Member);
        Assert.True((await record.HandleAsync(spend)).IsSuccess);                         // miembro: sí
        Assert.Equal("forbidden", (await setDefault.HandleAsync(new SetDefaultCurrencyCommand("USD"))).Error!.Code); // pero no es admin

        _actor.Current = Actor.User("u3", AppRole.Admin);
        Assert.True((await record.HandleAsync(spend)).IsSuccess);
        Assert.True((await setDefault.HandleAsync(new SetDefaultCurrencyCommand("USD"))).IsSuccess);
    }

    [RequiresDatabaseFact]
    public async Task El_primer_usuario_es_administrador_y_siempre_queda_uno()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var setup = sp.GetRequiredService<IUserSetup>();
        var directory = sp.GetRequiredService<IUserDirectory>();
        var create = sp.GetRequiredService<ICommandHandler<CreateUserCommand, string>>();
        var changeRole = sp.GetRequiredService<ICommandHandler<ChangeUserRoleCommand, string>>();
        var delete = sp.GetRequiredService<ICommandHandler<DeleteUserCommand, string>>();
        var reset = sp.GetRequiredService<ICommandHandler<ResetUserPasswordCommand, string>>();

        Assert.True(await setup.IsSetupRequiredAsync());
        Assert.True((await setup.CreateFirstUserAsync("Ana", "ana@example.com", "una-frase-larga-123")).IsSuccess);
        Assert.False(await setup.IsSetupRequiredAsync());

        var ana = Assert.Single(await directory.ListAsync());
        Assert.Equal(("Ana", AppRole.Admin), (ana.DisplayName, ana.Role));

        _actor.Current = Actor.User(ana.Id, AppRole.Admin);
        var luis = (await create.HandleAsync(new CreateUserCommand("Luis", "luis@example.com", "otra-frase-larga-123", AppRole.Member))).Value;
        Assert.Equal(AppRole.Member, (await directory.FindAsync(luis))!.Role);
        Assert.False((await create.HandleAsync(new CreateUserCommand("Otro", "LUIS@example.com", "otra-frase-larga-123", AppRole.Viewer))).IsSuccess); // correo repetido
        Assert.False((await create.HandleAsync(new CreateUserCommand("Corta", "corta@example.com", "corta", AppRole.Viewer))).IsSuccess);            // contraseña corta

        // Único administrador: ni se le baja el rol ni se le elimina.
        Assert.Equal("conflict", (await changeRole.HandleAsync(new ChangeUserRoleCommand(ana.Id, AppRole.Member))).Error!.Code);
        Assert.Equal("conflict", (await delete.HandleAsync(new DeleteUserCommand(ana.Id))).Error!.Code);

        // Con un segundo administrador, ya se puede; y nadie se elimina a sí mismo.
        Assert.True((await changeRole.HandleAsync(new ChangeUserRoleCommand(luis, AppRole.Admin))).IsSuccess);
        Assert.Equal("conflict", (await delete.HandleAsync(new DeleteUserCommand(ana.Id))).Error!.Code);   // es ella misma
        Assert.True((await changeRole.HandleAsync(new ChangeUserRoleCommand(ana.Id, AppRole.Viewer))).IsSuccess);
        Assert.Equal(AppRole.Viewer, (await directory.FindAsync(ana.Id))!.Role);

        Assert.False((await reset.HandleAsync(new ResetUserPasswordCommand(luis, "corta"))).IsSuccess);
        Assert.True((await reset.HandleAsync(new ResetUserPasswordCommand(luis, "nueva-frase-larga-456"))).IsSuccess);

        _actor.Current = Actor.User(luis, AppRole.Admin);
        Assert.True((await delete.HandleAsync(new DeleteUserCommand(ana.Id))).IsSuccess);
        Assert.Single(await directory.ListAsync());

        // Un miembro no gestiona usuarios.
        _actor.Current = Actor.User("x", AppRole.Member);
        Assert.Equal("forbidden", (await create.HandleAsync(new CreateUserCommand("Z", "z@example.com", "una-frase-larga-123", AppRole.Viewer))).Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Quien_ya_existia_sin_rol_pasa_a_administrador()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var users = sp.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>();
        await users.CreateAsync(new ApplicationUser { UserName = "viejo@example.com", Email = "viejo@example.com" }, "una-frase-larga-123");

        await IdentitySeeder.SeedAsync(sp);

        var viejo = Assert.Single(await sp.GetRequiredService<IUserDirectory>().ListAsync());
        Assert.Equal(AppRole.Admin, viejo.Role);
        Assert.Equal("viejo", viejo.DisplayName);            // sin nombre: lo que va antes de la @
    }

    [RequiresDatabaseFact]
    public async Task La_configuracion_guiada_se_completa_una_vez_y_las_instalaciones_con_datos_no_la_piden()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var onboarding = sp.GetRequiredService<IOnboarding>();

        Assert.False(await onboarding.IsCompletedAsync());
        await OnboardingSeeder.SeedAsync(sp, usersExist: true);          // hay usuario pero ninguna cuenta: sí hay que guiarle
        Assert.False(await onboarding.IsCompletedAsync());

        _actor.Current = Actor.System;
        await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
            .HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 10m));
        await OnboardingSeeder.SeedAsync(sp, usersExist: true);          // ya usaba la app: se da por hecha
        Assert.True(await onboarding.IsCompletedAsync());

        await onboarding.CompleteAsync();                                  // idempotente
        await onboarding.CompleteAsync();
        Assert.True(await onboarding.IsCompletedAsync());
    }
}
