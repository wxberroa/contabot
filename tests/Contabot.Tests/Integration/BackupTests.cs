using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Respaldo;
using Contabot.Application.Notifications;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Notifications;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Identity;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using K = Contabot.Domain.Notifications.ChannelSettingKeys;

namespace Contabot.Tests.Integration;

/// <summary>Respaldo completo y restauración sobre PostgreSQL real (finanzas + identidad en una sola copia).</summary>
public sealed class BackupTests : IAsyncLifetime
{
    private readonly string _database = $"contabot_bk_{Guid.NewGuid():N}";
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
        services.AddSingleton<ISecretProtector, ReversibleProtector>();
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

    private const string Pass = "una-clave-larga-123";

    [RequiresDatabaseFact]
    public async Task Restaurar_devuelve_exactamente_lo_respaldado_y_los_secretos_siguen_siendo_legibles()
    {
        _actor.Current = Actor.User("admin", AppRole.Admin);
        byte[] file;
        {
            await using var scope = _root.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
                .HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m));
            await sp.GetRequiredService<ICommandHandler<CreateChannelCommand, NotificationChannelId>>()
                .HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", new Dictionary<string, string> { [K.BotToken] = "123:secreto", [K.ChatId] = "42" }));

            var created = await sp.GetRequiredService<ICommandHandler<CreateBackupCommand, byte[]>>().HandleAsync(new CreateBackupCommand(Pass));
            Assert.True(created.IsSuccess);
            file = created.Value;
            Assert.DoesNotContain("123:secreto", System.Text.Encoding.UTF8.GetString(file)); // cifrado de verdad
        }

        {   // Después del respaldo se cambian cosas: esto debe desaparecer al restaurar.
            await using var scope = _root.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
                .HandleAsync(new OpenAccountCommand("Intrusa", AccountKind.Savings, "EUR", 5m));
            var wrong = await sp.GetRequiredService<ICommandHandler<RestoreBackupCommand, RestoreSummary>>().HandleAsync(new RestoreBackupCommand(file, "otra-clave-distinta"));
            Assert.True(wrong.IsFailure);
            Assert.Equal(2, (await sp.GetRequiredService<IFinanceQueries>().GetOwnAccountsAsync()).Count); // nada cambió
        }

        await using var scope2 = _root.CreateAsyncScope();
        var sp2 = scope2.ServiceProvider;
        var restored = await sp2.GetRequiredService<ICommandHandler<RestoreBackupCommand, RestoreSummary>>().HandleAsync(new RestoreBackupCommand(file, Pass));
        Assert.True(restored.IsSuccess, restored.Error?.Message);

        var accounts = await sp2.GetRequiredService<IFinanceQueries>().GetOwnAccountsAsync();
        Assert.Equal("Banco", Assert.Single(accounts).Name);

        // El secreto se volvió a cifrar con el protector de esta instalación y se puede leer.
        var channel = await sp2.GetRequiredService<ContabotDbContext>().NotificationChannels.AsNoTracking().SingleAsync();
        Assert.Equal("123:secreto", new ReversibleProtector().Unprotect(channel.Settings[K.BotToken]));
    }

    [RequiresDatabaseFact]
    public async Task Un_respaldo_de_una_version_anterior_se_carga_y_uno_de_una_posterior_se_rechaza()
    {
        _actor.Current = Actor.User("admin", AppRole.Admin);
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
            .HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m));
        var store = sp.GetRequiredService<IBackupStore>();
        var snapshot = await store.ReadAsync();

        // «Versión anterior»: sin la última migración, sin una columna que hoy existe y con otra que ya no existe.
        var tables = snapshot.Tables.ToDictionary(p => p.Key, p => p.Value);
        var rows = System.Text.Json.Nodes.JsonNode.Parse(tables["public.accounts"])!.AsArray();
        foreach (var row in rows.OfType<System.Text.Json.Nodes.JsonObject>()) { row.Remove("loan_payment_day"); row["columna_vieja"] = "x"; }
        tables["public.accounts"] = rows.ToJsonString();
        tables["public.tabla_que_ya_no_existe"] = "[{\"a\":1}]";
        var older = snapshot with { Migrations = snapshot.Migrations.Take(snapshot.Migrations.Count - 1).ToList(), Tables = tables };

        await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
            .HandleAsync(new OpenAccountCommand("Extra", AccountKind.Savings, "EUR", 5m));
        var loaded = await store.ReplaceAllAsync(older);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        Assert.Equal("Banco", Assert.Single(await sp.GetRequiredService<IFinanceQueries>().GetOwnAccountsAsync()).Name);

        var newer = snapshot with { Migrations = [.. snapshot.Migrations, "public:99999999999999_Futura"] };
        var rejected = await store.ReplaceAllAsync(newer);
        Assert.True(rejected.IsFailure);
        Assert.Contains("más nueva", rejected.Error!.Message);
    }

    [RequiresDatabaseFact]
    public async Task Solo_un_administrador_respalda_y_restaura()
    {
        await using var scope = _root.CreateAsyncScope();
        _actor.Current = Actor.User("m", AppRole.Member);
        var backup = await scope.ServiceProvider.GetRequiredService<ICommandHandler<CreateBackupCommand, byte[]>>().HandleAsync(new CreateBackupCommand(Pass));
        Assert.Equal("forbidden", backup.Error!.Code);
        var restore = await scope.ServiceProvider.GetRequiredService<ICommandHandler<RestoreBackupCommand, RestoreSummary>>().HandleAsync(new RestoreBackupCommand([1, 2, 3], Pass));
        Assert.Equal("forbidden", restore.Error!.Code);
    }

    [Fact]
    public void Un_archivo_que_no_es_un_respaldo_o_con_otra_clave_se_rechaza()
    {
        var snapshot = new BackupSnapshot(1, DateTimeOffset.UtcNow, ["x"], new Dictionary<string, string> { ["public.t"] = "[]" });
        var file = BackupCodec.Encode(snapshot, Pass);
        Assert.True(BackupCodec.Decode(file, Pass).IsSuccess);
        Assert.True(BackupCodec.Decode(file, "incorrecta-1234").IsFailure);
        Assert.True(BackupCodec.Decode([1, 2, 3], Pass).IsFailure);
        file[^1] ^= 1; // un bit cambiado: la autenticación lo detecta
        Assert.True(BackupCodec.Decode(file, Pass).IsFailure);
    }

    private sealed class ReversibleProtector : ISecretProtector
    {
        public string Protect(string plainText) => "enc:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plainText));
        public string? Unprotect(string protectedText) =>
            protectedText.StartsWith("enc:") ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(protectedText[4..])) : null;
    }
}
