using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Notifications;
using Contabot.Application.Queries;
using Contabot.Application.Recurring;
using Contabot.Domain.Accounts;
using Contabot.Domain.Notifications;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using K = Contabot.Domain.Notifications.ChannelSettingKeys;

namespace Contabot.Tests.Integration;

/// <summary>Canales, secretos cifrados y recordatorios de pago, sobre PostgreSQL real con un emisor y un reloj de mentira.</summary>
public sealed class NotificationTests : IAsyncLifetime
{
    private readonly string _database = $"contabot_nt_{Guid.NewGuid():N}";
    private readonly FixedActor _actor = new();
    private readonly FakeSender _sender = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
    private ServiceProvider _root = null!;
    private string _server = string.Empty;

    public async Task InitializeAsync()
    {
        _server = Environment.GetEnvironmentVariable(RequiresDatabaseFactAttribute.Variable) ?? string.Empty;
        if (_server.Length == 0) return;

        var connection = $"{_server};Database={_database}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_clock);
        services.AddApplication();
        services.AddSingleton<ICurrentActor>(_actor);
        services.AddInfrastructure(connection);
        services.AddSingleton<ISecretProtector, ReversibleProtector>();
        services.AddSingleton<INotificationSender>(_sender); // sustituye al emisor real: nada sale a la red
        _root = services.BuildServiceProvider();

        await using var scope = _root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ContabotDbContext>();
        await db.Database.MigrateAsync();
        await DbSeeder.SeedAsync(db);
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

    private static Dictionary<string, string> Telegram(string token = "123:abc") =>
        new() { [K.BotToken] = token, [K.ChatId] = "42" };

    [RequiresDatabaseFact]
    public async Task Los_secretos_se_guardan_cifrados_y_nunca_vuelven_a_la_pantalla()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        _actor.Current = Actor.User("admin", AppRole.Admin);
        var create = sp.GetRequiredService<ICommandHandler<CreateChannelCommand, NotificationChannelId>>();
        var update = sp.GetRequiredService<ICommandHandler<UpdateChannelCommand, NotificationChannelId>>();

        var id = (await create.HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", Telegram("999:token-secreto")))).Value;

        var stored = await sp.GetRequiredService<ContabotDbContext>().NotificationChannels.AsNoTracking().SingleAsync();
        Assert.DoesNotContain("token-secreto", stored.Settings[K.BotToken]);

        var dto = Assert.Single(await sp.GetRequiredService<INotificationQueries>().ListAsync());
        Assert.DoesNotContain(K.BotToken, dto.Settings.Keys);
        Assert.Contains(K.BotToken, dto.SecretsSet);

        // Editar con el secreto vacío lo conserva; con uno nuevo lo reemplaza.
        var keep = new Dictionary<string, string> { [K.BotToken] = "", [K.ChatId] = "77" };
        Assert.True((await update.HandleAsync(new UpdateChannelCommand(id, "TG", keep, true))).IsSuccess);
        await sp.GetRequiredService<ICommandHandler<SendTestNotificationCommand, NotificationChannelId>>()
            .HandleAsync(new SendTestNotificationCommand(id));
        Assert.Equal("999:token-secreto", _sender.Sent.Last().Settings[K.BotToken]);
        Assert.Equal("77", _sender.Sent.Last().Settings[K.ChatId]);
    }

    [RequiresDatabaseFact]
    public async Task Solo_un_administrador_gestiona_y_ve_los_canales()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var create = sp.GetRequiredService<ICommandHandler<CreateChannelCommand, NotificationChannelId>>();
        var queries = sp.GetRequiredService<INotificationQueries>();

        _actor.Current = Actor.User("m", AppRole.Member);
        Assert.Equal("forbidden", (await create.HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", Telegram()))).Error!.Code);

        _actor.Current = Actor.User("a", AppRole.Admin);
        Assert.True((await create.HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", Telegram()))).IsSuccess);

        _actor.Current = Actor.User("m", AppRole.Member);
        Assert.Empty(await queries.ListAsync());
        _actor.Current = Actor.User("a", AppRole.Admin);
        Assert.Single(await queries.ListAsync());
    }

    [RequiresDatabaseFact]
    public async Task La_prueba_guarda_el_resultado_y_devuelve_el_motivo_si_falla()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        _actor.Current = Actor.User("a", AppRole.Admin);
        var id = (await sp.GetRequiredService<ICommandHandler<CreateChannelCommand, NotificationChannelId>>()
            .HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", Telegram()))).Value;
        var test = sp.GetRequiredService<ICommandHandler<SendTestNotificationCommand, NotificationChannelId>>();

        _sender.Fail = "Telegram respondió 401";
        var failed = await test.HandleAsync(new SendTestNotificationCommand(id));
        Assert.Equal("Telegram respondió 401", failed.Error!.Message);
        var dto = Assert.Single(await sp.GetRequiredService<INotificationQueries>().ListAsync());
        Assert.Equal((false, "Telegram respondió 401"), (dto.LastTestSucceeded, dto.LastTestError));

        _sender.Fail = null;
        Assert.True((await test.HandleAsync(new SendTestNotificationCommand(id))).IsSuccess);
        Assert.True(Assert.Single(await sp.GetRequiredService<INotificationQueries>().ListAsync()).LastTestSucceeded);
    }

    [RequiresDatabaseFact]
    public async Task Los_recordatorios_avisan_a_5_3_1_dias_y_el_dia_sin_repetirse()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        _actor.Current = Actor.System;

        var account = (await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
            .HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m))).Value;
        var recurring = sp.GetRequiredService<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>();
        // Hoy es 10/12/2026: vence el 15 (en 5 días), el 13 (en 3), el 11 (en 1), el 10 (hoy) y el 20 (en 10: sin aviso).
        foreach (var (name, day) in new[] { ("Netflix", 15), ("Gimnasio", 13), ("Internet", 11), ("Alquiler", 10), ("Seguro", 20) })
            Assert.True((await recurring.HandleAsync(new CreateRecurringCommand(
                TransactionType.Expense, 10m, account, Frequency.Monthly, new DateOnly(2026, 12, day), Description: name, Payee: name))).IsSuccess);
        await sp.GetRequiredService<ICommandHandler<ProcessDueRecurringCommand, int>>().HandleAsync(new ProcessDueRecurringCommand());
        // La nómina es un ingreso: no se recuerda.
        await recurring.HandleAsync(new CreateRecurringCommand(
            TransactionType.Income, 500m, account, Frequency.Monthly, new DateOnly(2026, 12, 11), Description: "Nómina", Payee: "Empresa"));

        await sp.GetRequiredService<ICommandHandler<CreateChannelCommand, NotificationChannelId>>()
            .HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", Telegram()));
        _sender.Sent.Clear();

        var send = sp.GetRequiredService<ICommandHandler<SendPaymentRemindersCommand, int>>();
        Assert.Equal(4, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);

        var text = Assert.Single(_sender.Sent).Message.Body;
        foreach (var expected in new[] { "HOY", "MAÑANA", "EN 3 DÍAS", "EN 5 DÍAS", "Netflix", "Gimnasio", "Internet", "Alquiler" })
            Assert.Contains(expected, text);
        Assert.DoesNotContain("Seguro", text);
        Assert.DoesNotContain("Nómina", text);

        // Misma hora, otra vuelta: no repite.
        Assert.Equal(0, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);
        Assert.Single(_sender.Sent);

        // Al día siguiente (11): Internet vence hoy (aviso nuevo: el de ayer era «mañana»); Gimnasio queda «en 2» y Netflix «en 4»: sin aviso.
        _clock.Set(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
        Assert.Equal(1, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);
        var second = _sender.Sent.Last().Message.Body;
        Assert.Contains("Internet", second);
        Assert.DoesNotContain("Gimnasio", second);
    }

    [RequiresDatabaseFact]
    public async Task Sin_canales_o_con_el_aviso_desactivado_no_se_envia_ni_se_anota()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        _actor.Current = Actor.System;
        var account = (await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
            .HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m))).Value;
        await sp.GetRequiredService<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>().HandleAsync(
            new CreateRecurringCommand(TransactionType.Expense, 10m, account, Frequency.Monthly, new DateOnly(2026, 12, 11), Description: "Internet", Payee: "ISP"));
        var send = sp.GetRequiredService<ICommandHandler<SendPaymentRemindersCommand, int>>();

        // Sin canales: nada se envía y tampoco se anota, para avisar cuando haya uno.
        Assert.Equal(0, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);

        await sp.GetRequiredService<ICommandHandler<CreateChannelCommand, NotificationChannelId>>()
            .HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", Telegram()));
        _sender.Sent.Clear();
        await sp.GetRequiredService<ICommandHandler<SetPaymentRemindersCommand, bool>>().HandleAsync(new SetPaymentRemindersCommand(false));
        Assert.Equal(0, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);
        Assert.Empty(_sender.Sent);

        await sp.GetRequiredService<ICommandHandler<SetPaymentRemindersCommand, bool>>().HandleAsync(new SetPaymentRemindersCommand(true));
        Assert.Equal(1, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);
    }

    private sealed class ReversibleProtector : ISecretProtector
    {
        public string Protect(string plainText) => "enc:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plainText));
        public string? Unprotect(string protectedText) =>
            protectedText.StartsWith("enc:") ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(protectedText[4..])) : null;
    }

    private sealed class FakeSender : INotificationSender
    {
        public List<(ChannelKind Kind, IReadOnlyDictionary<string, string> Settings, NotificationMessage Message)> Sent { get; } = [];
        public string? Fail { get; set; }

        public Task<SendOutcome> SendAsync(ChannelKind kind, IReadOnlyDictionary<string, string> settings, NotificationMessage message, CancellationToken ct = default)
        {
            if (Fail is not null) return Task.FromResult(SendOutcome.Fail(Fail));
            Sent.Add((kind, settings, message));
            return Task.FromResult(SendOutcome.Ok);
        }
    }

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public void Set(DateTimeOffset value) => _now = value;
        public override DateTimeOffset GetUtcNow() => _now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
