using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Categories;
using Contabot.Application.Goals;
using Contabot.Application.Import;
using Contabot.Application.Queries;
using Contabot.Application.Recurring;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Goals;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Contabot.Tests.Integration;

/// <summary>Reglas de categoría, saldo del ciclo de tarjeta, próximos pagos, sugerencias de recurrentes e importación OFX, sobre PostgreSQL real.</summary>
public sealed class PlanningIntegrationTests : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 12, 10);
    private readonly string _database = $"contabot_pl_{Guid.NewGuid():N}";
    private ServiceProvider _root = null!;
    private string _server = string.Empty;

    public async Task InitializeAsync()
    {
        _server = Environment.GetEnvironmentVariable(RequiresDatabaseFactAttribute.Variable) ?? string.Empty;
        if (_server.Length == 0) return;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FixedClock(Today));
        services.AddApplication();
        services.AddSingleton<ICurrentActor, SystemActor>();
        services.AddInfrastructure($"{_server};Database={_database}");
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

    private static T Get<T>(IServiceProvider sp) where T : notnull => sp.GetRequiredService<T>();

    private static async Task<AccountId> Open(IServiceProvider sp, string name, AccountKind kind, decimal opening = 0,
        int? statementDay = null, int? grace = null, string currency = "DOP") =>
        (await Get<ICommandHandler<OpenAccountCommand, AccountId>>(sp).HandleAsync(new OpenAccountCommand(
            name, kind, currency, opening, CreditLimit: kind == AccountKind.CreditCard ? 100_000m : null,
            StatementDay: statementDay, GraceDays: grace))).Value;

    /// <summary>La categoría si ya existe (el sembrado inicial trae varias, como «Ocio»); si no, la crea.</summary>
    private static async Task<CategoryId> Category(IServiceProvider sp, string name)
    {
        var existing = (await Get<IFinanceQueries>(sp).GetCategoriesAsync()).FirstOrDefault(c => c.Name == name);
        return existing?.Id ?? (await Get<ICommandHandler<CreateCategoryCommand, CategoryId>>(sp).HandleAsync(new CreateCategoryCommand(name))).Value;
    }

    private static Task<Result<RecordedTransaction>> Spend(IServiceProvider sp, AccountId account, string date, decimal amount,
        string payee, CategoryId? category = null) =>
        Get<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>(sp).HandleAsync(
            new RecordTransactionCommand(TransactionType.Expense, DateOnly.Parse(date), amount, account, Payee: payee, CategoryId: category));

    private static async Task<string?> CategoryOf(IServiceProvider sp, TransactionId id) =>
        (await Get<IFinanceQueries>(sp).GetTransactionsAsync(new TransactionFilter(Id: id))).Single().CategoryName;

    [RequiresDatabaseFact]
    public async Task Una_regla_categoriza_los_movimientos_que_llegan_sin_categoria()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 10_000);
        var food = await Category(sp, "Comida");
        var fun = await Category(sp, "Ocio");

        var rule = await Get<ICommandHandler<CreateCategoryRuleCommand, CategoryRuleId>>(sp).HandleAsync(new CreateCategoryRuleCommand("  SUPERMERCADO Nacional ", food));
        Assert.True(rule.IsSuccess);

        var auto = (await Spend(sp, bank, "2026-12-01", 500, "Supermercado Nacional Piantini")).Value.Id;
        Assert.Equal("Comida", await CategoryOf(sp, auto));

        var explicitChoice = (await Spend(sp, bank, "2026-12-02", 20, "Supermercado Nacional", fun)).Value.Id;
        Assert.Equal("Ocio", await CategoryOf(sp, explicitChoice));          // lo elegido a mano manda

        var unrelated = (await Spend(sp, bank, "2026-12-03", 20, "Ferretería")).Value.Id;
        Assert.Null(await CategoryOf(sp, unrelated));

        // Repetir el mismo texto reasigna la regla en vez de duplicarla.
        await Get<ICommandHandler<CreateCategoryRuleCommand, CategoryRuleId>>(sp).HandleAsync(new CreateCategoryRuleCommand("supermercado nacional", fun));
        var rules = await Get<ICategoryRuleQueries>(sp).ListAsync();
        Assert.Equal(("supermercado nacional", "Ocio"), (Assert.Single(rules).Pattern, rules[0].CategoryName));
    }

    [RequiresDatabaseFact]
    public async Task Aprende_la_categoria_que_ya_usas_para_un_comercio_cuando_es_clara()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 10_000);
        var coffee = await Category(sp, "Café");

        await Spend(sp, bank, "2026-11-01", 5, "Cafetería Sol", coffee);
        var after1 = (await Spend(sp, bank, "2026-11-02", 5, "Cafetería Sol")).Value.Id;
        Assert.Null(await CategoryOf(sp, after1));                                // con un solo antecedente no se aprende

        await Spend(sp, bank, "2026-11-03", 5, "Cafetería Sol", coffee);
        var learned = (await Spend(sp, bank, "2026-11-04", 5, "Cafetería Sol")).Value.Id;
        Assert.Equal("Café", await CategoryOf(sp, learned));
    }

    [RequiresDatabaseFact]
    public async Task Aplicar_las_reglas_categoriza_el_historial_sin_categoria_pero_no_toca_lo_demas()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 10_000);
        var other = await Open(sp, "Ahorros", AccountKind.Savings, 0);
        var transport = await Category(sp, "Transporte");
        var old1 = (await Spend(sp, bank, "2026-10-01", 40, "Uber viaje")).Value.Id;
        var old2 = (await Spend(sp, bank, "2026-10-09", 45, "Taxi Uber")).Value.Id;
        var keep = (await Spend(sp, bank, "2026-10-10", 90, "Farmacia")).Value.Id;
        await Get<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>(sp).HandleAsync(
            new RecordTransactionCommand(TransactionType.Transfer, Today, 100, bank, Description: "Uber", TargetAccountId: other));

        await Get<ICommandHandler<CreateCategoryRuleCommand, CategoryRuleId>>(sp).HandleAsync(new CreateCategoryRuleCommand("uber", transport));
        var applied = await Get<ICommandHandler<ApplyCategoryRulesCommand, int>>(sp).HandleAsync(new ApplyCategoryRulesCommand());

        Assert.Equal(2, applied.Value);                                           // la transferencia no cuenta
        Assert.Equal("Transporte", await CategoryOf(sp, old1));
        Assert.Equal("Transporte", await CategoryOf(sp, old2));
        Assert.Null(await CategoryOf(sp, keep));
        Assert.Equal(0, (await Get<ICommandHandler<ApplyCategoryRulesCommand, int>>(sp).HandleAsync(new ApplyCategoryRulesCommand())).Value);
    }

    [RequiresDatabaseFact]
    public async Task El_saldo_del_ciclo_solo_incluye_lo_anterior_al_corte_y_descuenta_los_abonos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 50_000);
        var visa = await Open(sp, "Visa", AccountKind.CreditCard, statementDay: 3, grace: 10);
        await Spend(sp, visa, "2026-11-20", 100, "Tienda A");
        await Spend(sp, visa, "2026-12-05", 50, "Tienda B");                      // después del corte: ciclo siguiente
        var queries = Get<IFinanceQueries>(sp);

        var card = Assert.Single(await queries.GetCardStatementsAsync(Today));
        Assert.Equal((new DateOnly(2026, 12, 3), new DateOnly(2026, 12, 13)), (card.StatementDate, card.DueDate));
        Assert.Equal((100m, 0m, 100m, false), (card.StatementBalance, card.PaidSince, card.ToPay, card.IsOverdue));

        async Task Pay(string date, decimal amount) => await Get<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>(sp)
            .HandleAsync(new RecordTransactionCommand(TransactionType.Transfer, DateOnly.Parse(date), amount, bank, TargetAccountId: visa));

        await Pay("2026-12-08", 40);
        card = Assert.Single(await queries.GetCardStatementsAsync(Today));
        Assert.Equal((40m, 60m), (card.PaidSince, card.ToPay));

        await Pay("2026-12-09", 200);                                             // pagó de más
        Assert.Equal(0m, Assert.Single(await queries.GetCardStatementsAsync(Today)).ToPay);

        // Sin pagar y pasada la fecha límite → vencida.
        var late = Assert.Single(await queries.GetCardStatementsAsync(new DateOnly(2026, 12, 20)));
        Assert.False(late.IsOverdue);                                             // lo pagó
    }

    [RequiresDatabaseFact]
    public async Task Una_tarjeta_sin_pagar_pasada_su_fecha_limite_figura_como_vencida_en_los_proximos_pagos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var visa = await Open(sp, "Visa", AccountKind.CreditCard, statementDay: 3, grace: 10);
        await Spend(sp, visa, "2026-11-20", 100, "Tienda");

        var today = new DateOnly(2026, 12, 16);                                   // venció el 13
        var overview = await Get<IUpcomingQueries>(sp).GetAsync(today, 30);

        var due = Assert.Single(overview.Payments);
        Assert.Equal(("Tarjeta Visa", 100m, true, UpcomingKind.Card), (due.Name, due.Amount, due.IsOverdue, due.Kind));
    }

    [RequiresDatabaseFact]
    public async Task Los_proximos_pagos_mezclan_recurrentes_y_tarjetas_y_suman_lo_fijo_que_queda_del_mes()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 100_000);
        var visa = await Open(sp, "Visa", AccountKind.CreditCard, statementDay: 3, grace: 10);
        await Spend(sp, visa, "2026-11-20", 100, "Tienda");
        var create = Get<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>(sp);
        await create.HandleAsync(new CreateRecurringCommand(TransactionType.Expense, 30_000, bank, Frequency.Monthly, new DateOnly(2026, 12, 25), Description: "Alquiler", Payee: "Casero"));
        await create.HandleAsync(new CreateRecurringCommand(TransactionType.Expense, 500, bank, Frequency.Monthly, new DateOnly(2027, 1, 2), Description: "Netflix", Payee: "Netflix"));
        await create.HandleAsync(new CreateRecurringCommand(TransactionType.Income, 90_000, bank, Frequency.Monthly, new DateOnly(2026, 12, 30), Description: "Nómina", Payee: "Empresa"));

        var overview = await Get<IUpcomingQueries>(sp).GetAsync(Today, 30);

        Assert.Equal(["Tarjeta Visa", "Alquiler", "Netflix"], overview.Payments.Select(p => p.Name));
        var left = Assert.Single(overview.FixedLeftThisMonth);
        Assert.Equal(("DOP", 30_000m, 1), (left.Currency, left.Amount, left.Count));   // Netflix es de enero, la nómina es ingreso
        Assert.Equal([new DateOnly(2026, 12, 13), new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 2)], overview.Payments.Select(p => p.Date));
    }

    [RequiresDatabaseFact]
    public async Task Sugiere_los_recurrentes_del_historial_y_deja_de_hacerlo_cuando_se_crean()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 100_000);
        foreach (var date in new[] { "2026-09-05", "2026-10-05", "2026-11-05", "2026-12-05" })
            await Spend(sp, bank, date, 599, "Netflix");
        await Spend(sp, bank, "2026-12-08", 300, "Colmado");

        var suggestions = Get<IRecurringSuggestions>(sp);
        var found = Assert.Single(await suggestions.GetAsync(Today));
        Assert.Equal(("Netflix", Frequency.Monthly, 599m, new DateOnly(2027, 1, 5)), (found.Name, found.Frequency, found.Amount, found.NextDate));

        await Get<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>(sp).HandleAsync(new CreateRecurringCommand(
            found.Type, found.Amount, found.AccountId, found.Frequency, found.NextDate, Description: found.Name, Payee: found.Payee));
        Assert.Empty(await suggestions.GetAsync(Today));
    }

    // Las fechas son relativas al día real: un recurrente con fecha ya pasada se registra solo al crearlo.
    private static DateOnly RealToday => DateOnly.FromDateTime(DateTime.Now);

    [RequiresDatabaseFact]
    public async Task Flujo_de_caja_proyecta_recurrentes_tarjeta_y_cuotas_sin_contar_dos_veces()
    {
        var today = RealToday;
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 10_000);
        await Open(sp, "Ahorro", AccountKind.Savings, 5_000);
        await Open(sp, "Bolsa", AccountKind.Investment, 100_000);                      // no es dinero disponible
        await Open(sp, "Dólares", AccountKind.Checking, 700, currency: "USD");         // otra moneda: no se mezcla
        // Corte hace 10 días, 20 para pagar: la fecha límite cae dentro de 10 días.
        var visa = await Open(sp, "Visa", AccountKind.CreditCard, statementDay: today.AddDays(-10).Day, grace: 20);
        await Spend(sp, visa, today.AddDays(-15).ToString("yyyy-MM-dd"), 100, "Tienda");

        var open = Get<ICommandHandler<OpenAccountCommand, AccountId>>(sp);
        await open.HandleAsync(new OpenAccountCommand("Préstamo A", AccountKind.Loan, "DOP", 5_000, MonthlyPayment: 600, TermMonths: 12, AnnualRate: 0m, PaymentDay: today.AddDays(12).Day));
        var loanB = (await open.HandleAsync(new OpenAccountCommand("Préstamo B", AccountKind.Loan, "DOP", 5_000, MonthlyPayment: 500, TermMonths: 12, AnnualRate: 0m, PaymentDay: today.AddDays(5).Day))).Value;

        var create = Get<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>(sp);
        await create.HandleAsync(new CreateRecurringCommand(TransactionType.Expense, 3_000, bank, Frequency.Monthly, today.AddDays(20), Description: "Alquiler", Payee: "Casero"));
        await create.HandleAsync(new CreateRecurringCommand(TransactionType.Income, 9_000, bank, Frequency.Monthly, today.AddDays(25), Description: "Nómina", Payee: "Empresa"));
        // El préstamo B ya se paga con un recurrente: su cuota no debe añadirse otra vez.
        await create.HandleAsync(new CreateRecurringCommand(TransactionType.Transfer, 500, bank, Frequency.Monthly, today.AddDays(5), Description: "Pago préstamo B", TargetAccountId: loanB));

        var flow = await Get<ICashFlowQueries>(sp).GetAsync(today, 30, "DOP");

        Assert.Equal("DOP", flow.Currency);
        Assert.Equal(["DOP", "USD"], flow.Currencies);
        Assert.Equal(15_000m, flow.Start);
        Assert.Equal(
            ["Pago préstamo B", "Tarjeta Visa", "Cuota Préstamo A", "Alquiler", "Nómina"],
            flow.Events.Select(e => e.Name));
        Assert.Equal([-500m, -100m, -600m, -3_000m, 9_000m], flow.Events.Select(e => e.Amount));
        Assert.Equal(31, flow.Days.Count);
        Assert.Equal(10_800m, flow.Lowest.Balance);
        Assert.Equal(today.AddDays(20), flow.Lowest.Date);
        Assert.Equal(19_800m, flow.End);
        Assert.Null(flow.FirstNegative);

        // Sin moneda pedida elige la de más cuentas líquidas (DOP: 2 frente a 1).
        Assert.Equal("DOP", (await Get<ICashFlowQueries>(sp).GetAsync(today, 30)).Currency);
        Assert.Equal(700m, (await Get<ICashFlowQueries>(sp).GetAsync(today, 30, "USD")).Start);
    }

    [RequiresDatabaseFact]
    public async Task Flujo_de_caja_avisa_del_primer_dia_en_negativo()
    {
        var today = RealToday;
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 100);
        await Get<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>(sp).HandleAsync(new CreateRecurringCommand(
            TransactionType.Expense, 300, bank, Frequency.Monthly, today.AddDays(2), Description: "Alquiler", Payee: "Casero"));

        var flow = await Get<ICashFlowQueries>(sp).GetAsync(today, 30);

        Assert.Equal(today.AddDays(2), flow.FirstNegative);
        Assert.Equal(-200m, flow.Lowest.Balance);
    }

    [RequiresDatabaseFact]
    public async Task Las_metas_miden_el_avance_con_una_cuenta_o_con_aportes_anotados()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var savings = await Open(sp, "Ahorro", AccountKind.Savings, 1_200);
        var card = await Open(sp, "Visa", AccountKind.CreditCard);
        await Open(sp, "Dólares", AccountKind.Savings, 50, currency: "USD");
        var create = Get<ICommandHandler<CreateGoalCommand, GoalId>>(sp);
        var goals = Get<IGoalQueries>(sp);
        var today = new DateOnly(2026, 12, 18);

        // Con cuenta: el avance es su saldo, y falta lo que queda repartido en los meses hasta la fecha.
        var trip = (await create.HandleAsync(new CreateGoalCommand("Viaje", 3_000, "DOP", new DateOnly(2027, 12, 18), savings))).Value;
        var dto = (await goals.ListAsync(today)).Single(g => g.Name == "Viaje");
        Assert.Equal((1_200m, 3_000m, 12, 150m, "Ahorro"), (dto.Saved, dto.Target, dto.MonthsLeft, dto.MonthlyNeeded, dto.AccountName));
        Assert.Equal(40, dto.Percent);

        // Sin cuenta: lo anotado a mano, con aportes y retiradas.
        var manual = (await create.HandleAsync(new CreateGoalCommand("Emergencias", 1_000, "DOP", InitialSaved: 100))).Value;
        var contribute = Get<ICommandHandler<ContributeGoalCommand, GoalId>>(sp);
        Assert.True((await contribute.HandleAsync(new ContributeGoalCommand(manual, 400))).IsSuccess);
        Assert.True((await contribute.HandleAsync(new ContributeGoalCommand(manual, -50))).IsSuccess);
        Assert.Equal("validation", (await contribute.HandleAsync(new ContributeGoalCommand(manual, -9_999))).Error!.Code);
        Assert.Equal("validation", (await contribute.HandleAsync(new ContributeGoalCommand(trip, 10))).Error!.Code);   // la mide su cuenta
        var emergency = (await goals.ListAsync(today)).Single(g => g.Name == "Emergencias");
        Assert.Equal((450m, 45, null), (emergency.Saved, emergency.Percent, emergency.MonthlyNeeded));

        // Las cumplidas pasan al final, las que tienen fecha van primero.
        await Get<ICommandHandler<ContributeGoalCommand, GoalId>>(sp).HandleAsync(new ContributeGoalCommand(manual, 600));
        Assert.Equal(["Viaje", "Emergencias"], (await goals.ListAsync(today)).Select(g => g.Name));
        Assert.True((await goals.ListAsync(today)).Last().IsComplete);

        // Validaciones: nombre repetido, cuenta que no es tuya o de otra moneda, tarjeta (es deuda).
        Assert.Equal("conflict", (await create.HandleAsync(new CreateGoalCommand(" viaje ", 10, "DOP"))).Error!.Code);
        Assert.Equal("validation", (await create.HandleAsync(new CreateGoalCommand("Con tarjeta", 10, "DOP", AccountId: card))).Error!.Code);
        var usd = (await Get<IFinanceQueries>(sp).GetOwnAccountsAsync()).Single(a => a.Currency == "USD").Id;
        Assert.Equal("validation", (await create.HandleAsync(new CreateGoalCommand("Otra moneda", 10, "DOP", AccountId: usd))).Error!.Code);

        // Editar y quitar.
        Assert.True((await Get<ICommandHandler<EditGoalCommand, GoalId>>(sp).HandleAsync(new EditGoalCommand(trip, "Viaje a Japón", 4_000, null, savings))).IsSuccess);
        Assert.Contains((await goals.ListAsync(today)), g => g.Name == "Viaje a Japón" && g.Target == 4_000m);
        Assert.True((await Get<ICommandHandler<DeleteGoalCommand, GoalId>>(sp).HandleAsync(new DeleteGoalCommand(trip))).IsSuccess);
        Assert.DoesNotContain((await goals.ListAsync(today)), g => g.Id == trip);
    }

    [RequiresDatabaseFact]
    public async Task Importa_un_extracto_OFX_aplica_reglas_y_repetirlo_no_duplica()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Open(sp, "Banco", AccountKind.Checking, 10_000);
        var food = await Category(sp, "Comida");
        await Get<ICommandHandler<CreateCategoryRuleCommand, CategoryRuleId>>(sp).HandleAsync(new CreateCategoryRuleCommand("supermercado", food));
        const string ofx = """
            <OFX><CURDEF>DOP<BANKTRANLIST>
            <STMTTRN><DTPOSTED>20261105<TRNAMT>-1250.50<NAME>SUPERMERCADO NACIONAL<MEMO>COMPRA POS</STMTTRN>
            <STMTTRN><DTPOSTED>20261110<TRNAMT>45000.00<NAME>NOMINA</STMTTRN>
            <STMTTRN><DTPOSTED>20261112<TRNAMT>-80.00<NAME>FARMACIA</STMTTRN>
            </BANKTRANLIST></OFX>
            """;
        var import = Get<ICommandHandler<ImportTransactionsCommand, ImportResult>>(sp);

        var first = (await import.HandleAsync(new ImportTransactionsCommand(ofx, ImportFormat.Ofx, bank))).Value;
        Assert.Equal((3, 0), (first.Imported, first.Duplicates));
        var rows = await Get<IFinanceQueries>(sp).GetTransactionsAsync(new TransactionFilter(AccountId: bank));
        Assert.Equal("Comida", rows.Single(t => t.Description.StartsWith("SUPERMERCADO")).CategoryName);
        Assert.Null(rows.Single(t => t.Description == "FARMACIA").CategoryName);

        var second = (await import.HandleAsync(new ImportTransactionsCommand(ofx, ImportFormat.Ofx, bank))).Value;
        Assert.Equal((0, 3), (second.Imported, second.Duplicates));

        // Un extracto en otra moneda no entra en una cuenta en DOP.
        var usd = (await import.HandleAsync(new ImportTransactionsCommand(ofx.Replace("DOP", "USD"), ImportFormat.Ofx, bank))).Value;
        Assert.Equal(0, usd.Imported);
        Assert.NotEmpty(usd.Errors);
    }

    /// <summary>Reloj parado en <see cref="Today"/>: las fechas de las pruebas no deben depender del día en que se ejecutan.</summary>
    private sealed class FixedClock(DateOnly day) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
