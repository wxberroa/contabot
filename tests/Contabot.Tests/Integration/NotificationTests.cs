using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Notifications;
using Contabot.Application.Queries;
using Contabot.Application.Transactions;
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
        await sp.GetRequiredService<ICommandHandler<SetNotificationEnabledCommand, bool>>().HandleAsync(new SetNotificationEnabledCommand(NotificationType.PaymentReminders, false));
        Assert.Equal(0, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);
        Assert.Empty(_sender.Sent);

        await sp.GetRequiredService<ICommandHandler<SetNotificationEnabledCommand, bool>>().HandleAsync(new SetNotificationEnabledCommand(NotificationType.PaymentReminders, true));
        Assert.Equal(1, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);
    }

    private async Task<(IServiceProvider Sp, AccountId Account)> Prepare(AsyncServiceScope scope)
    {
        var sp = scope.ServiceProvider;
        _actor.Current = Actor.System;
        var account = (await sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>()
            .HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m))).Value;
        await sp.GetRequiredService<ICommandHandler<CreateChannelCommand, NotificationChannelId>>()
            .HandleAsync(new CreateChannelCommand(ChannelKind.Telegram, "TG", Telegram()));
        _sender.Sent.Clear();
        return (sp, account);
    }

    [RequiresDatabaseFact]
    public async Task La_tarjeta_con_deuda_avisa_antes_de_su_fecha_limite_y_no_si_no_debe()
    {
        await using var scope = _root.CreateAsyncScope();
        var (sp, _) = await Prepare(scope);
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var send = sp.GetRequiredService<ICommandHandler<SendPaymentRemindersCommand, int>>();

        // Corte el día 3 y 10 días para pagar → el 10/12 la fecha límite es el 13/12 (en 3 días).
        var visa = (await open.HandleAsync(new OpenAccountCommand("Visa", AccountKind.CreditCard, "EUR", 0m, CreditLimit: 1000m, StatementDay: 3, GraceDays: 10))).Value;
        _ = (await open.HandleAsync(new OpenAccountCommand("Mastercard", AccountKind.CreditCard, "EUR", 0m, CreditLimit: 1000m, StatementDay: 3, GraceDays: 10))).Value;
        Assert.Equal(0, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value); // aún sin consumos

        // 120 antes del corte (entra en lo que vence el 13/12) y 80 después (va al ciclo siguiente: no se avisa de ello todavía).
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2026, 11, 28), 120m, visa, Payee: "Tienda"));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2026, 12, 5), 80m, visa, Payee: "Otra tienda"));
        Assert.Equal(1, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value);
        var text = Assert.Single(_sender.Sent).Message.Body;
        Assert.Contains("EN 3 DÍAS", text);
        Assert.Contains("Tarjeta Visa", text);
        Assert.Contains("120.00 EUR", text);
        Assert.DoesNotContain("Mastercard", text);

        Assert.Equal(0, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value); // sin repetir

        await sp.GetRequiredService<ICommandHandler<SetNotificationEnabledCommand, bool>>()
            .HandleAsync(new SetNotificationEnabledCommand(NotificationType.CardDueDates, false));
        _clock.Set(new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero)); // en 1 día
        Assert.Equal(0, (await send.HandleAsync(new SendPaymentRemindersCommand())).Value); // desactivado
    }

    [RequiresDatabaseFact]
    public async Task El_presupuesto_avisa_al_80_y_al_100_una_sola_vez_cada_uno()
    {
        await using var scope = _root.CreateAsyncScope();
        var (sp, bank) = await Prepare(scope);
        var category = (await sp.GetRequiredService<ICommandHandler<Contabot.Application.Categories.CreateCategoryCommand, Contabot.Domain.Categories.CategoryId>>()
            .HandleAsync(new Contabot.Application.Categories.CreateCategoryCommand("Comida"))).Value;
        await sp.GetRequiredService<ICommandHandler<Contabot.Application.Budgets.SetBudgetCommand, Contabot.Domain.Budgets.BudgetId>>()
            .HandleAsync(new Contabot.Application.Budgets.SetBudgetCommand(category, 100m, "EUR"));
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var send = sp.GetRequiredService<ICommandHandler<SendBudgetAlertsCommand, int>>();
        Task<Result<RecordedTransaction>> Spend(decimal amount) =>
            record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2026, 12, 5), amount, bank, Payee: "Super", CategoryId: category));

        await Spend(50m);
        Assert.Equal(0, (await send.HandleAsync(new SendBudgetAlertsCommand())).Value);   // 50 %: nada

        await Spend(35m);                                                                  // 85 %
        Assert.Equal(1, (await send.HandleAsync(new SendBudgetAlertsCommand())).Value);
        Assert.Contains("CERCA DEL LÍMITE (80 %)", _sender.Sent.Last().Message.Body);
        Assert.Equal(0, (await send.HandleAsync(new SendBudgetAlertsCommand())).Value);   // sin repetir

        await Spend(20m);                                                                  // 105 %
        Assert.Equal(1, (await send.HandleAsync(new SendBudgetAlertsCommand())).Value);
        var body = _sender.Sent.Last().Message.Body;
        Assert.Contains("LÍMITE ALCANZADO", body);
        Assert.DoesNotContain("CERCA", body);
        Assert.Equal(0, (await send.HandleAsync(new SendBudgetAlertsCommand())).Value);
    }

    [RequiresDatabaseFact]
    public async Task El_saldo_previsto_en_negativo_avisa_una_vez_por_fecha_y_solo_si_esta_activado()
    {
        await using var scope = _root.CreateAsyncScope();
        var (sp, bank) = await Prepare(scope);                                              // 1000 EUR disponibles
        var send = sp.GetRequiredService<ICommandHandler<SendCashFlowAlertsCommand, int>>();
        var create = sp.GetRequiredService<ICommandHandler<Contabot.Application.Recurring.CreateRecurringCommand, Contabot.Domain.Recurring.RecurringTransactionId>>();

        Assert.Equal(0, (await send.HandleAsync(new SendCashFlowAlertsCommand())).Value);   // nada previsto

        await create.HandleAsync(new Contabot.Application.Recurring.CreateRecurringCommand(
            TransactionType.Expense, 1500m, bank, Contabot.Domain.Recurring.Frequency.Monthly, new DateOnly(2026, 12, 20),
            Description: "Alquiler", Payee: "Casero"));

        Assert.Equal(1, (await send.HandleAsync(new SendCashFlowAlertsCommand())).Value);
        var message = Assert.Single(_sender.Sent).Message;
        Assert.Contains("saldo previsto en negativo", message.Title);
        Assert.Contains("-500.00 EUR", message.Body);                                        // 1000 − 1500
        Assert.Equal("home", message.Route);

        Assert.Equal(0, (await send.HandleAsync(new SendCashFlowAlertsCommand())).Value);   // misma fecha: sin repetir

        await sp.GetRequiredService<ICommandHandler<SetNotificationEnabledCommand, bool>>()
            .HandleAsync(new SetNotificationEnabledCommand(NotificationType.CashFlowAlerts, false));
        _clock.Set(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
        Assert.Equal(0, (await send.HandleAsync(new SendCashFlowAlertsCommand())).Value);   // desactivado
    }

    [RequiresDatabaseFact]
    public async Task El_resumen_semanal_sale_los_lunes_una_vez_y_solo_si_esta_activado()
    {
        await using var scope = _root.CreateAsyncScope();
        var (sp, bank) = await Prepare(scope);
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var send = sp.GetRequiredService<ICommandHandler<SendWeeklySummaryCommand, int>>();
        // Semana anterior al lunes 14/12: del 7 al 13.
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2026, 12, 8), 40m, bank, Payee: "Super"));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2026, 12, 1), 20m, bank, Payee: "Super"));

        _clock.Set(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero)); // lunes
        Assert.Equal(0, (await send.HandleAsync(new SendWeeklySummaryCommand())).Value); // desactivado por defecto

        await sp.GetRequiredService<ICommandHandler<SetNotificationEnabledCommand, bool>>()
            .HandleAsync(new SetNotificationEnabledCommand(NotificationType.WeeklySummary, true));
        _clock.Set(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero)); // martes
        Assert.Equal(0, (await send.HandleAsync(new SendWeeklySummaryCommand())).Value);

        _clock.Set(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
        Assert.Equal(1, (await send.HandleAsync(new SendWeeklySummaryCommand())).Value);
        var message = Assert.Single(_sender.Sent).Message;
        Assert.Contains("resumen de la semana", message.Title);
        Assert.Contains("Gastos: 40.00 EUR (+100 % vs. semana anterior)", message.Body); // 40 esta semana, 20 la anterior
        Assert.Contains("Patrimonio: 940.00 EUR", message.Body);

        Assert.Equal(0, (await send.HandleAsync(new SendWeeklySummaryCommand())).Value); // una vez por semana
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
