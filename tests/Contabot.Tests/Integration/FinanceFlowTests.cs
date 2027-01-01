using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Categories;
using Contabot.Application.Currencies;
using Contabot.Application.Budgets;
using Contabot.Application.Import;
using Contabot.Application.Planning;
using Contabot.Application.Institutions;
using Contabot.Application.Queries;
using Contabot.Application.Receipts;
using Contabot.Application.Recurring;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Budgets;
using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.Institutions;
using Contabot.Domain.Receipts;
using Contabot.Domain.Recurring;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Contabot.Tests.Integration;

/// <summary>Flujo completo sobre PostgreSQL real: comandos → persistencia → consultas → eventos.</summary>
public sealed class FinanceFlowTests : IAsyncLifetime
{
    private static readonly DateOnly Day = new(2026, 12, 5);
    private readonly string _database = $"contabot_it_{Guid.NewGuid():N}";
    private readonly CapturedEvents _captured = new();
    private ServiceProvider _root = null!;
    private string _server = string.Empty;

    public async Task InitializeAsync()
    {
        _server = Environment.GetEnvironmentVariable(RequiresDatabaseFactAttribute.Variable) ?? string.Empty;
        if (_server.Length == 0) return;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddApplication();
        services.AddSingleton<ICurrentActor, SystemActor>();
        services.AddInfrastructure($"{_server};Database={_database}");
        services.AddSingleton(_captured);
        services.AddScoped<Application.Abstractions.IDomainEventHandler<TransactionRecorded>, CapturingHandler>();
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

    [RequiresDatabaseFact]
    public async Task Pagar_una_tarjeta_en_dolares_desde_pesos_descuenta_pesos_y_baja_la_deuda_en_dolares()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var pesos = (await open.HandleAsync(new OpenAccountCommand("Pesos", AccountKind.Checking, "DOP", 10_000m))).Value;
        var card = (await open.HandleAsync(new OpenAccountCommand("Visa USD", AccountKind.CreditCard, "USD", 250m))).Value;
        var today = DateOnly.FromDateTime(DateTime.Now);

        // Sin decir cuánto recibe la tarjeta no se puede.
        var missing = await record.HandleAsync(new RecordTransactionCommand(TransactionType.Transfer, today, 6920m, pesos, TargetAccountId: card));
        Assert.True(missing.IsFailure);

        // 1 USD = 69,20 DOP: se pagan US$100 con RD$6,920.
        var paid = await record.HandleAsync(new RecordTransactionCommand(TransactionType.Transfer, today, 6920m, pesos, "Pago Visa", TargetAccountId: card, DestinationAmount: 100m));
        Assert.True(paid.IsSuccess, paid.Error?.Message);

        var accounts = await queries.GetOwnAccountsAsync();
        Assert.Equal(3080m, accounts.Single(a => a.Id == pesos).SignedBalance);
        Assert.Equal(-150m, accounts.Single(a => a.Id == card).SignedBalance); // debía 250: quedan 150

        var tx = (await queries.GetTransactionsAsync(new TransactionFilter(Id: paid.Value.Id, Take: 1))).Single();
        Assert.Equal(6920m, tx.Amount);
        Assert.Equal("DOP", tx.Currency);
        Assert.Equal(100m, tx.DestinationAmount);
        Assert.Equal("USD", tx.DestinationCurrency);
    }

    [RequiresDatabaseFact]
    public async Task Prestamo_guarda_monto_original_inicio_y_dia_de_pago_y_se_edita_sin_perderlos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var edit = sp.GetRequiredService<ICommandHandler<EditAccountCommand, AccountId>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var loan = (await open.HandleAsync(new OpenAccountCommand(
            "Préstamo casa", AccountKind.Loan, "EUR", 8000m, MonthlyPayment: 300m, TermMonths: 36, AnnualRate: 7m,
            OriginalPrincipal: 10_000m, LoanStartDate: new DateOnly(2026, 1, 10), PaymentDay: 12))).Value;

        var dto = (await queries.GetOwnAccountsAsync()).Single(a => a.Id == loan);
        Assert.Equal(10_000m, dto.LoanOriginalPrincipal);
        Assert.Equal(new DateOnly(2026, 1, 10), dto.LoanStartDate);
        Assert.Equal(12, dto.LoanPaymentDay);
        Assert.Equal(-8000m, dto.SignedBalance); // la deuda de hoy no se confunde con el monto original

        // Editar la cuota sin enviar los datos nuevos conserva los que ya estaban.
        Assert.True((await edit.HandleAsync(new EditAccountCommand(
            loan, "Préstamo casa", 8000m, null, MonthlyPayment: 320m, TermMonths: 36))).IsSuccess);
        dto = (await queries.GetOwnAccountsAsync()).Single(a => a.Id == loan);
        Assert.Equal(320m, dto.MonthlyPayment);
        Assert.Equal(10_000m, dto.LoanOriginalPrincipal);
        Assert.Equal(12, dto.LoanPaymentDay);

        Assert.Equal("validation", (await open.HandleAsync(new OpenAccountCommand(
            "Otro", AccountKind.Loan, "EUR", 100m, MonthlyPayment: 10m, TermMonths: 12, PaymentDay: 40))).Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Tarjeta_y_prestamo_son_deudas_separadas_de_los_activos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var checking = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 1000m))).Value;
        var card = (await open.HandleAsync(new OpenAccountCommand(
            "Visa", AccountKind.CreditCard, "EUR", 200m, CreditLimit: 1000m, StatementDay: 25, GraceDays: 20))).Value;
        await open.HandleAsync(new OpenAccountCommand(
            "Préstamo coche", AccountKind.Loan, "EUR", 5000m, MonthlyPayment: 200m, TermMonths: 30, AnnualRate: 6.5m));
        var groceries = (await createCategory.HandleAsync(new CreateCategoryCommand("Supermercado", "#43A047"))).Value;

        // Compra con tarjeta, pago de la tarjeta (transferencia) y nómina.
        Assert.True((await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Expense, Day, 50m, card, "Compra semanal", "Mercadona", CategoryId: groceries))).IsSuccess);
        Assert.True((await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Transfer, Day, 150m, checking, "Pago Visa", TargetAccountId: card))).IsSuccess);
        Assert.True((await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Income, Day, 2000m, checking, Payee: "Nómina"))).IsSuccess);

        var accounts = await queries.GetOwnAccountsAsync();
        var checkingDto = accounts.Single(a => a.Name == "Corriente");
        var cardDto = accounts.Single(a => a.Name == "Visa");
        var loanDto = accounts.Single(a => a.Name == "Préstamo coche");

        Assert.Equal(2850m, checkingDto.SignedBalance);                // 1000 − 150 + 2000
        Assert.Equal(-100m, cardDto.SignedBalance);                    // −200 − 50 + 150
        Assert.Equal(900m, cardDto.AvailableCredit);                   // límite 1000 − deuda 100
        Assert.Equal(-5000m, loanDto.SignedBalance);
        Assert.Equal(200m, loanDto.MonthlyPayment);
        Assert.Equal(6.5m, loanDto.AnnualRate);
        Assert.Equal(AccountGroup.Liability, cardDto.Group);

        var dashboard = await queries.GetDashboardAsync(Day);
        Assert.Equal(2850m, dashboard.Assets);
        Assert.Equal(-5100m, dashboard.Debts);
        Assert.Equal(-2250m, dashboard.NetWorth);
        Assert.Equal(2000m, dashboard.MonthIncome);
        Assert.Equal(50m, dashboard.MonthExpenses);                    // el pago de la tarjeta NO es gasto
        var spending = Assert.Single(dashboard.SpendingByCategory);
        Assert.Equal("Supermercado", spending.Category);
        Assert.Equal(2, dashboard.Liabilities.Count);
    }

    [RequiresDatabaseFact]
    public async Task El_catalogo_de_monedas_viene_precargado_y_el_seeder_es_idempotente()
    {
        await using var scope = _root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ContabotDbContext>();
        var queries = scope.ServiceProvider.GetRequiredService<ICurrencyQueries>();

        var before = await queries.ListAsync();
        Assert.True(before.Count > 100);
        Assert.Equal("EUR", Assert.Single(before, c => c.IsDefault).Code);
        Assert.Contains(before, c => c is { Code: "MXN", Symbol: "MX$", IsEnabled: true });
        Assert.Contains(before, c => c is { Code: "JPY", DecimalPlaces: 0, IsEnabled: false });

        await DbSeeder.SeedAsync(db);                                  // segundo arranque: no duplica ni reactiva
        Assert.Equal(before.Count, (await queries.ListAsync()).Count);
    }

    [RequiresDatabaseFact]
    public async Task Solo_se_abren_cuentas_en_monedas_activas_y_no_se_desactiva_una_en_uso()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var setEnabled = sp.GetRequiredService<ICommandHandler<SetCurrencyEnabledCommand, string>>();
        var setDefault = sp.GetRequiredService<ICommandHandler<SetDefaultCurrencyCommand, string>>();
        var queries = sp.GetRequiredService<ICurrencyQueries>();

        var inactive = await open.HandleAsync(new OpenAccountCommand("Yenes", AccountKind.Cash, "JPY", 1000m));
        Assert.True(inactive.IsFailure);

        Assert.True((await setEnabled.HandleAsync(new SetCurrencyEnabledCommand("JPY", true))).IsSuccess);
        Assert.True((await open.HandleAsync(new OpenAccountCommand("Yenes", AccountKind.Cash, "JPY", 1000m))).IsSuccess);

        var inUse = await setEnabled.HandleAsync(new SetCurrencyEnabledCommand("JPY", false));
        Assert.True(inUse.IsFailure);                                  // hay una cuenta en yenes

        // Cambiar la predeterminada deja exactamente una.
        Assert.True((await setDefault.HandleAsync(new SetDefaultCurrencyCommand("USD"))).IsSuccess);
        Assert.Equal("USD", Assert.Single(await queries.ListAsync(), c => c.IsDefault).Code);
        Assert.True((await setEnabled.HandleAsync(new SetCurrencyEnabledCommand("USD", false))).IsFailure);
    }

    [RequiresDatabaseFact]
    public async Task El_resumen_arranca_en_la_moneda_con_mas_cuentas_y_muestra_sus_deudas()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        // Predeterminada EUR, pero casi todo está en pesos dominicanos (caso real: tarjetas en RD$).
        await open.HandleAsync(new OpenAccountCommand("Nómina", AccountKind.Checking, "EUR", 0m));
        await open.HandleAsync(new OpenAccountCommand("TC Gold", AccountKind.CreditCard, "DOP", 0m, CreditLimit: 50000m));
        await open.HandleAsync(new OpenAccountCommand("TC Infinia", AccountKind.CreditCard, "DOP", 5300m, CreditLimit: 15000m));

        var dashboard = await queries.GetDashboardAsync(Day);
        Assert.Equal("DOP", dashboard.Currency);
        Assert.Equal(-5300m, dashboard.Debts);                         // la deuda se ve, no queda oculta por la divisa
        Assert.Equal(["DOP", "EUR"], dashboard.CurrenciesInUse);

        var inEur = await queries.GetDashboardAsync(Day, "EUR");
        Assert.Equal(0m, inEur.Debts);
    }

    [RequiresDatabaseFact]
    public async Task El_resumen_se_calcula_por_moneda_sin_sumar_divisas()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var eur1 = (await open.HandleAsync(new OpenAccountCommand("Nómina", AccountKind.Checking, "EUR", 1000m))).Value;
        await open.HandleAsync(new OpenAccountCommand("Ahorro", AccountKind.Savings, "EUR", 500m));
        var usd = (await open.HandleAsync(new OpenAccountCommand("Cuenta USA", AccountKind.Checking, "USD", 300m))).Value;

        // Un gasto en la cuenta USD no puede contaminar los gastos del mes en euros.
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 40m, usd, "Café", "Starbucks"));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 10m, eur1, "Pan", "Panadería"));

        var dashboard = await queries.GetDashboardAsync(Day);
        Assert.Equal("EUR", dashboard.Currency);
        Assert.Equal(1490m, dashboard.Assets);                         // 1000 + 500 − 10; el USD queda fuera
        Assert.Equal(10m, dashboard.MonthExpenses);
        Assert.Equal(["EUR", "USD"], dashboard.CurrenciesInUse);

        var inUsd = await queries.GetDashboardAsync(Day, "USD");       // el mismo resumen, visto en dólares
        Assert.Equal("USD", inUsd.Currency);
        Assert.Equal(260m, inUsd.Assets);                              // 300 − 40
        Assert.Equal(40m, inUsd.MonthExpenses);

        var transfer = await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Transfer, Day, 20m, eur1, "Cambio", null, usd));
        Assert.True(transfer.IsFailure);                               // sin conversión no hay transferencias entre divisas
    }

    [RequiresDatabaseFact]
    public async Task Un_comercio_se_crea_una_sola_vez_y_se_reutiliza()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();

        var cash = (await open.HandleAsync(new OpenAccountCommand("Efectivo", AccountKind.Cash, "EUR", 100m))).Value;
        for (var i = 0; i < 3; i++)
            Assert.True((await record.HandleAsync(new RecordTransactionCommand(
                TransactionType.Expense, Day, 5m, cash, Payee: "Panadería"))).IsSuccess);

        await using var verify = _root.CreateAsyncScope();
        var db = verify.ServiceProvider.GetRequiredService<ContabotDbContext>();
        Assert.Equal(1, await db.Accounts.CountAsync(a => a.Kind == AccountKind.Expense && a.Name == "Panadería"));
        Assert.Equal(3, await db.Transactions.CountAsync());
    }

    [RequiresDatabaseFact]
    public async Task Eliminar_un_movimiento_restaura_el_saldo()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var delete = sp.GetRequiredService<ICommandHandler<DeleteTransactionCommand, TransactionId>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 100m))).Value;
        var tx = (await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 30m, account, Payee: "Cine"))).Value.Id;
        Assert.Equal(70m, (await queries.GetOwnAccountsAsync()).Single().SignedBalance);

        Assert.True((await delete.HandleAsync(new DeleteTransactionCommand(tx))).IsSuccess);
        Assert.Equal(100m, (await queries.GetOwnAccountsAsync()).Single().SignedBalance);
        Assert.True((await delete.HandleAsync(new DeleteTransactionCommand(tx))).IsFailure);
    }

    [RequiresDatabaseFact]
    public async Task Los_movimientos_se_paginan_sin_repetir_ni_perder_ninguno()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 500m))).Value;
        for (var i = 1; i <= 5; i++)
            await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, i, account, Payee: $"Compra {i}"));

        var all = await queries.GetTransactionsAsync(new TransactionFilter(AccountId: account));
        var first = await queries.GetTransactionsAsync(new TransactionFilter(AccountId: account, Take: 2));
        var second = await queries.GetTransactionsAsync(new TransactionFilter(AccountId: account, Take: 2, Skip: 2));
        var third = await queries.GetTransactionsAsync(new TransactionFilter(AccountId: account, Take: 2, Skip: 4));

        Assert.Equal(all.Select(t => t.Id), first.Concat(second).Concat(third).Select(t => t.Id));
        Assert.Single(third);
    }

    [RequiresDatabaseFact]
    public async Task Las_reglas_del_dominio_llegan_como_resultado_fallido_no_como_excepcion()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();

        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 0m))).Value;

        var duplicate = await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 0m));
        Assert.Equal("conflict", duplicate.Error!.Code);

        var zero = await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 0m, account, Payee: "X"));
        Assert.Equal("validation", zero.Error!.Code);

        var noTarget = await record.HandleAsync(new RecordTransactionCommand(TransactionType.Transfer, Day, 5m, account));
        Assert.True(noTarget.IsFailure);
    }

    [RequiresDatabaseFact]
    public async Task Los_eventos_de_dominio_se_publican_tras_confirmar()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();

        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 10m))).Value;
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 1m, account, Payee: "Kiosco"));

        var evt = Assert.Single(_captured.Recorded);
        Assert.Equal(TransactionType.Expense, evt.Type);
        Assert.True(_captured.AllPersistedWhenHandled);
    }

    [RequiresDatabaseFact]
    public async Task Repetir_una_peticion_con_la_misma_clave_no_duplica_el_movimiento()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 100m))).Value;

        RecordTransactionCommand Cmd(string key, decimal amount = 12m) => new(
            TransactionType.Expense, Day, amount, account, Payee: "Kiosco", Idempotency: new IdempotencyKey("token-1", key));

        var first = (await record.HandleAsync(Cmd("clave-reintento-01"))).Value;
        var retry = (await record.HandleAsync(Cmd("clave-reintento-01"))).Value;

        Assert.False(first.Replayed);
        Assert.True(retry.Replayed);
        Assert.Equal(first.Id, retry.Id);

        await using var verify = _root.CreateAsyncScope();
        Assert.Equal(1, await verify.ServiceProvider.GetRequiredService<ContabotDbContext>().Transactions.CountAsync());
        Assert.Equal(88m, (await verify.ServiceProvider.GetRequiredService<IFinanceQueries>().GetOwnAccountsAsync()).Single().SignedBalance);
    }

    [RequiresDatabaseFact]
    public async Task La_misma_clave_con_datos_distintos_es_un_conflicto()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 100m))).Value;
        var key = new IdempotencyKey("token-1", "clave-reutilizada-1");

        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 10m, account, Payee: "A", Idempotency: key));
        var other = await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 99m, account, Payee: "A", Idempotency: key));

        Assert.Equal("conflict", other.Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Las_claves_son_independientes_entre_tokens_y_se_validan()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 100m))).Value;

        RecordTransactionCommand Cmd(string scopeId, string key) => new(
            TransactionType.Expense, Day, 5m, account, Payee: "A", Idempotency: new IdempotencyKey(scopeId, key));

        Assert.False((await record.HandleAsync(Cmd("token-1", "misma-clave-1"))).Value.Replayed);
        Assert.False((await record.HandleAsync(Cmd("token-2", "misma-clave-1"))).Value.Replayed); // otro token: no es repetición
        Assert.Equal("validation", (await record.HandleAsync(Cmd("token-1", "corta"))).Error!.Code);
        Assert.Equal("validation", (await record.HandleAsync(Cmd("token-1", "con espacios y ñ no vale"))).Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Peticiones_identicas_simultaneas_crean_un_solo_movimiento()
    {
        Guid accountId;
        await using (var setup = _root.CreateAsyncScope())
        {
            var open = setup.ServiceProvider.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
            accountId = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 100m))).Value.Value;
        }

        // 8 peticiones a la vez, cada una en su propio ámbito (como en peticiones HTTP reales).
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var scope = _root.CreateAsyncScope();
            var record = scope.ServiceProvider.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
            return await record.HandleAsync(new RecordTransactionCommand(
                TransactionType.Expense, Day, 7m, new AccountId(accountId), Payee: "Carrera",
                Idempotency: new IdempotencyKey("token-1", "clave-concurrente-1")));
        }));

        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.Single(results.Select(r => r.Value.Id).Distinct());
        Assert.Equal(1, results.Count(r => !r.Value.Replayed));

        await using var verify = _root.CreateAsyncScope();
        Assert.Equal(1, await verify.ServiceProvider.GetRequiredService<ContabotDbContext>().Transactions.CountAsync());
    }

    [RequiresDatabaseFact]
    public async Task Los_comprobantes_se_adjuntan_se_cuentan_y_se_borran_con_el_gasto()
    {
        byte[] photo = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 1, 2, 3];
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var attach = sp.GetRequiredService<ICommandHandler<AttachReceiptCommand, ReceiptId>>();
        var remove = sp.GetRequiredService<ICommandHandler<RemoveReceiptCommand, ReceiptId>>();
        var delete = sp.GetRequiredService<ICommandHandler<DeleteTransactionCommand, TransactionId>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();
        var receipts = sp.GetRequiredService<IReceiptQueries>();

        var account = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 500m))).Value;
        var expense = (await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Expense, Day, 42m, account, Payee: "Ferretería"))).Value.Id;
        var income = (await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Income, Day, 100m, account, Payee: "Regalo"))).Value.Id;

        var first = await attach.HandleAsync(new AttachReceiptCommand(expense, "factura.jpg", photo));
        Assert.True(first.IsSuccess);
        Assert.True((await attach.HandleAsync(new AttachReceiptCommand(expense, "otra.pdf", "%PDF-1.4 x"u8.ToArray()))).IsSuccess);

        // Reglas: formato real, solo gastos, máximo por gasto, movimiento existente.
        Assert.Equal("validation", (await attach.HandleAsync(new AttachReceiptCommand(expense, "x.pdf", "no soy un pdf"u8.ToArray()))).Error!.Code);
        Assert.Equal("validation", (await attach.HandleAsync(new AttachReceiptCommand(income, "a.jpg", photo))).Error!.Code);
        Assert.Equal("not_found", (await attach.HandleAsync(new AttachReceiptCommand(TransactionId.New(), "a.jpg", photo))).Error!.Code);
        for (var i = 2; i < Receipt.MaxPerTransaction; i++)
            Assert.True((await attach.HandleAsync(new AttachReceiptCommand(expense, $"p{i}.jpg", photo))).IsSuccess);
        Assert.Equal("validation", (await attach.HandleAsync(new AttachReceiptCommand(expense, "sobra.jpg", photo))).Error!.Code);

        // Lectura: el listado de movimientos trae el contador; el listado de comprobantes no trae bytes.
        var rows = await queries.GetTransactionsAsync(new TransactionFilter());
        Assert.Equal(Receipt.MaxPerTransaction, rows.Single(t => t.Id == expense).ReceiptCount);
        Assert.Equal(0, rows.Single(t => t.Id == income).ReceiptCount);

        var listed = await receipts.ListAsync(expense);
        Assert.Equal(Receipt.MaxPerTransaction, listed.Count);
        var file = await receipts.GetFileAsync(first.Value);
        Assert.Equal(ReceiptFormat.Jpeg, file!.ContentType);
        Assert.Equal(photo, file.Content);

        // Quitar uno y mandar el gasto a la papelera: los comprobantes esperan con él; al borrarlo para siempre desaparecen (cascada).
        Assert.True((await remove.HandleAsync(new RemoveReceiptCommand(first.Value))).IsSuccess);
        Assert.Null(await receipts.GetFileAsync(first.Value));
        Assert.True((await delete.HandleAsync(new DeleteTransactionCommand(expense))).IsSuccess);
        Assert.NotEmpty(await receipts.ListAsync(expense));
        Assert.Equal(1, (await sp.GetRequiredService<ICommandHandler<PurgeTrashCommand, int>>().HandleAsync(new PurgeTrashCommand())).Value);
        Assert.Empty(await receipts.ListAsync(expense));
        Assert.Equal(0, await sp.GetRequiredService<ContabotDbContext>().Receipts.CountAsync());
    }

    [RequiresDatabaseFact]
    public async Task Las_entidades_se_asignan_a_cuentas_tarjetas_y_prestamos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var create = sp.GetRequiredService<ICommandHandler<CreateInstitutionCommand, FinancialInstitutionId>>();
        var rename = sp.GetRequiredService<ICommandHandler<RenameInstitutionCommand, FinancialInstitutionId>>();
        var delete = sp.GetRequiredService<ICommandHandler<DeleteInstitutionCommand, FinancialInstitutionId>>();
        var assign = sp.GetRequiredService<ICommandHandler<AssignInstitutionCommand, AccountId>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();
        var institutions = sp.GetRequiredService<IInstitutionQueries>();

        var popular = (await create.HandleAsync(new CreateInstitutionCommand("Banco Popular"))).Value;
        Assert.Equal("conflict", (await create.HandleAsync(new CreateInstitutionCommand("  banco popular "))).Error!.Code); // sin distinguir mayúsculas
        Assert.Equal("validation", (await create.HandleAsync(new CreateInstitutionCommand("  "))).Error!.Code);

        // Existente, nueva por nombre (se crea al vuelo y se reutiliza si el nombre ya existe) y ninguna.
        var checking = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 100m, InstitutionId: popular))).Value;
        var card = (await open.HandleAsync(new OpenAccountCommand(
            "Visa", AccountKind.CreditCard, "EUR", 0m, CreditLimit: 1000m, NewInstitutionName: "BHD"))).Value;
        var loan = (await open.HandleAsync(new OpenAccountCommand(
            "Préstamo", AccountKind.Loan, "EUR", 5000m, MonthlyPayment: 200m, TermMonths: 30, NewInstitutionName: " bhd "))).Value;
        var cash = (await open.HandleAsync(new OpenAccountCommand("Efectivo", AccountKind.Cash, "EUR", 20m))).Value;
        Assert.Equal("not_found", (await open.HandleAsync(new OpenAccountCommand(
            "Rara", AccountKind.Savings, "EUR", 1m, InstitutionId: FinancialInstitutionId.New()))).Error!.Code);

        var accounts = await queries.GetOwnAccountsAsync();
        Assert.Equal("Banco Popular", accounts.Single(a => a.Id == checking).InstitutionName);
        Assert.Equal("BHD", accounts.Single(a => a.Id == card).InstitutionName);
        Assert.Equal("BHD", accounts.Single(a => a.Id == loan).InstitutionName);   // reutilizó la entidad, no creó otra
        Assert.Null(accounts.Single(a => a.Id == cash).InstitutionName);

        var list = await institutions.ListAsync();
        Assert.Equal(2, list.Count);
        Assert.Equal(2, list.Single(i => i.Name == "BHD").AccountCount);

        // Cambiar una cuenta ya existente a otra entidad, y quitársela.
        Assert.True((await assign.HandleAsync(new AssignInstitutionCommand(cash, popular))).IsSuccess);
        Assert.True((await assign.HandleAsync(new AssignInstitutionCommand(checking, NewInstitutionName: "Santander"))).IsSuccess);
        Assert.True((await assign.HandleAsync(new AssignInstitutionCommand(loan))).IsSuccess);
        accounts = await queries.GetOwnAccountsAsync();
        Assert.Equal("Banco Popular", accounts.Single(a => a.Id == cash).InstitutionName);
        Assert.Equal("Santander", accounts.Single(a => a.Id == checking).InstitutionName);
        Assert.Null(accounts.Single(a => a.Id == loan).InstitutionName);

        // Renombrar se refleja en todas sus cuentas; no se puede duplicar un nombre ni borrar una entidad en uso.
        Assert.True((await rename.HandleAsync(new RenameInstitutionCommand(popular, "Popular"))).IsSuccess);
        Assert.Equal("conflict", (await rename.HandleAsync(new RenameInstitutionCommand(popular, "BHD"))).Error!.Code);
        Assert.Equal("Popular", (await queries.GetOwnAccountsAsync()).Single(a => a.Id == cash).InstitutionName);
        Assert.Equal("conflict", (await delete.HandleAsync(new DeleteInstitutionCommand(popular))).Error!.Code);

        Assert.True((await assign.HandleAsync(new AssignInstitutionCommand(cash))).IsSuccess);
        Assert.True((await delete.HandleAsync(new DeleteInstitutionCommand(popular))).IsSuccess);
        Assert.DoesNotContain(await institutions.ListAsync(), i => i.Name == "Popular");
        Assert.Equal("not_found", (await delete.HandleAsync(new DeleteInstitutionCommand(popular))).Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task El_saldo_inicial_tiene_fecha_y_no_se_aceptan_movimientos_anteriores()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();
        var today = DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime);

        // Una fecha futura no vale.
        var future = await open.HandleAsync(new OpenAccountCommand("Futura", AccountKind.Checking, "EUR", 1m, OpeningDate: today.AddDays(1)));
        Assert.Equal("validation", future.Error!.Code);

        var checking = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 800m, OpeningDate: Day))).Value;
        var card = (await open.HandleAsync(new OpenAccountCommand(
            "Visa", AccountKind.CreditCard, "EUR", 300m, CreditLimit: 1000m, OpeningDate: Day))).Value;

        var accounts = await queries.GetOwnAccountsAsync();
        var dto = accounts.Single(a => a.Id == checking);
        Assert.Equal(Day, dto.OpeningDate);
        Assert.Equal(800m, dto.OpeningBalance);
        Assert.Equal(-300m, accounts.Single(a => a.Id == card).OpeningBalance);   // la deuda inicial va en negativo

        // El día anterior a la apertura se rechaza; el mismo día y posteriores, no.
        var early = await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day.AddDays(-1), 10m, checking, Payee: "Tienda"));
        Assert.Equal("validation", early.Error!.Code);
        Assert.Contains("05/12/2026", early.Error.Message);
        Assert.True((await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 10m, checking, Payee: "Tienda"))).IsSuccess);
        Assert.Equal("validation", (await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Transfer, Day.AddDays(-2), 10m, checking, TargetAccountId: card))).Error!.Code);
        Assert.Equal(790m, (await queries.GetOwnAccountsAsync()).Single(a => a.Id == checking).SignedBalance);
    }

    [RequiresDatabaseFact]
    public async Task Una_categoria_inexistente_o_un_texto_enorme_dan_error_y_no_una_excepcion()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var editTx = sp.GetRequiredService<ICommandHandler<EditTransactionCommand, TransactionId>>();
        var main = (await open.HandleAsync(new OpenAccountCommand("Topes", AccountKind.Checking, "EUR", 100m, OpeningDate: Day))).Value;
        var ghost = CategoryId.New();

        var noCategory = await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 5m, main, Payee: "Tienda", CategoryId: ghost));
        Assert.Equal("not_found", noCategory.Error!.Code);

        Assert.Equal("validation", (await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Expense, Day, 5m, main, Description: new string('x', 5000)))).Error!.Code);
        Assert.Equal("validation", (await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Expense, Day, 5m, main, Payee: new string('x', 400)))).Error!.Code);
        Assert.Equal("validation", (await open.HandleAsync(new OpenAccountCommand(new string('x', 400), AccountKind.Checking, "EUR", 1m))).Error!.Code);

        var tx = (await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 5m, main, Payee: "Tienda"))).Value.Id;
        var edited = await editTx.HandleAsync(new EditTransactionCommand(tx, Day, 5m, main, Payee: "Tienda", CategoryId: ghost));
        Assert.Equal("not_found", edited.Error!.Code);
    }

    [RequiresDatabaseFact]
    public async Task Se_pueden_corregir_movimientos_y_cuentas()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var editAccount = sp.GetRequiredService<ICommandHandler<EditAccountCommand, AccountId>>();
        var setActive = sp.GetRequiredService<ICommandHandler<SetAccountActiveCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var editTx = sp.GetRequiredService<ICommandHandler<EditTransactionCommand, TransactionId>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var main = (await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 500m, OpeningDate: Day, AccountNumber: "ES91 2100 0418"))).Value;
        var other = (await open.HandleAsync(new OpenAccountCommand("Ahorro", AccountKind.Savings, "EUR", 100m, OpeningDate: Day))).Value;
        var usd = (await open.HandleAsync(new OpenAccountCommand("Dólares", AccountKind.Checking, "USD", 10m, OpeningDate: Day))).Value;
        var card = (await open.HandleAsync(new OpenAccountCommand(
            "Visa", AccountKind.CreditCard, "EUR", 200m, CreditLimit: 1000m, StatementDay: 5, GraceDays: 22, OpeningDate: Day, AccountNumber: "4321"))).Value;
        Assert.Equal("validation", (await open.HandleAsync(new OpenAccountCommand(
            "Visa 2", AccountKind.CreditCard, "EUR", 0m, AccountNumber: "4111111111111111"))).Error!.Code);
        Assert.Equal("ES91 2100 0418", (await queries.GetOwnAccountsAsync()).Single(a => a.Id == main).AccountNumber);

        // ---- Corregir un gasto: importe, fecha, comercio, cuenta y categoría
        var tx = (await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day.AddDays(1), 40m, main, Payee: "Tienda"))).Value.Id;
        Assert.True((await editTx.HandleAsync(new EditTransactionCommand(
            tx, Day.AddDays(2), 55.25m, other, "Compra grande", "Ferretería Sol"))).IsSuccess);

        var row = (await queries.GetTransactionsAsync(new TransactionFilter())).Single(t => t.Id == tx);
        Assert.Equal(55.25m, row.Amount);
        Assert.Equal(Day.AddDays(2), row.Date);
        Assert.Equal("Ferretería Sol", row.DestinationName);
        Assert.Equal("Ahorro", row.SourceName);
        Assert.Equal("Compra grande", row.Description);
        var balances = (await queries.GetOwnAccountsAsync()).ToDictionary(a => a.Id);
        Assert.Equal(500m, balances[main].SignedBalance);      // ya no le afecta
        Assert.Equal(44.75m, balances[other].SignedBalance);   // 100 − 55,25

        // Sin nota, la descripción vuelve a ser el comercio (igual que al crear).
        Assert.True((await editTx.HandleAsync(new EditTransactionCommand(tx, Day.AddDays(2), 55.25m, other, null, "Ferretería Sol"))).IsSuccess);
        Assert.Equal("Ferretería Sol", (await queries.GetTransactionsAsync(new TransactionFilter())).Single(t => t.Id == tx).Description);

        // Reglas: antes de la apertura, moneda distinta, cuenta ajena y movimiento inexistente.
        Assert.Equal("validation", (await editTx.HandleAsync(new EditTransactionCommand(tx, Day.AddDays(-1), 5m, other, null, "X"))).Error!.Code);
        Assert.Equal("validation", (await editTx.HandleAsync(new EditTransactionCommand(tx, Day, 5m, usd, null, "X"))).Error!.Code);
        Assert.Equal("not_found", (await editTx.HandleAsync(new EditTransactionCommand(TransactionId.New(), Day, 5m, main))).Error!.Code);

        // Transferencia: se puede cambiar el destino.
        var transfer = (await record.HandleAsync(new RecordTransactionCommand(TransactionType.Transfer, Day, 50m, main, TargetAccountId: other))).Value.Id;
        Assert.True((await editTx.HandleAsync(new EditTransactionCommand(transfer, Day, 60m, main, TargetAccountId: card))).IsSuccess);
        Assert.Equal(-140m, (await queries.GetOwnAccountsAsync()).Single(a => a.Id == card).SignedBalance);  // −200 + 60

        // ---- Corregir una cuenta
        Assert.Equal("conflict", (await editAccount.HandleAsync(new EditAccountCommand(main, "Dólares", 500m, Day))).Error!.Code); // mismo tipo (corriente) y nombre en uso
        Assert.Equal("validation", (await editAccount.HandleAsync(new EditAccountCommand(main, "Corriente", 500m, Day.AddDays(3)))).Error!.Code); // hay movimientos antes
        Assert.True((await editAccount.HandleAsync(new EditAccountCommand(
            card, "Visa Gold", 250m, Day.AddDays(-5), "9876", CreditLimit: 2000m, StatementDay: 10, GraceDays: 25, NewInstitutionName: "BHD"))).IsSuccess);

        var edited = (await queries.GetOwnAccountsAsync()).Single(a => a.Id == card);
        Assert.Equal("Visa Gold", edited.Name);
        Assert.Equal(-250m + 60m, edited.SignedBalance);
        Assert.Equal(Day.AddDays(-5), edited.OpeningDate);
        Assert.Equal("9876", edited.AccountNumber);
        Assert.Equal(2000m, edited.CreditLimit);
        Assert.Equal((10, 25), (edited.StatementDay, edited.GraceDays));
        Assert.Equal("BHD", edited.InstitutionName);

        // Sin condiciones nuevas se conservan las que había.
        Assert.True((await editAccount.HandleAsync(new EditAccountCommand(card, "Visa Gold", 250m, Day.AddDays(-5), "9876"))).IsSuccess);
        Assert.Equal(2000m, (await queries.GetOwnAccountsAsync()).Single(a => a.Id == card).CreditLimit);

        // ---- Cerrar y reabrir
        Assert.True((await setActive.HandleAsync(new SetAccountActiveCommand(card, false))).IsSuccess);
        Assert.False((await queries.GetOwnAccountsAsync()).Single(a => a.Id == card).IsActive);
        Assert.DoesNotContain((await queries.GetDashboardAsync(Day)).Liabilities, l => l.Id == card);
        Assert.True((await setActive.HandleAsync(new SetAccountActiveCommand(card, true))).IsSuccess);
        Assert.True((await queries.GetOwnAccountsAsync()).Single(a => a.Id == card).IsActive);
    }

    [RequiresDatabaseFact]
    public async Task Un_recurrente_crea_sus_movimientos_vencidos_una_sola_vez()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var create = sp.GetRequiredService<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>();
        var process = sp.GetRequiredService<ICommandHandler<ProcessDueRecurringCommand, int>>();
        var setActive = sp.GetRequiredService<ICommandHandler<SetRecurringActiveCommand, RecurringTransactionId>>();
        var delete = sp.GetRequiredService<ICommandHandler<DeleteRecurringCommand, RecurringTransactionId>>();
        var recurring = sp.GetRequiredService<IRecurringQueries>();
        var finance = sp.GetRequiredService<IFinanceQueries>();

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 5000m))).Value;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var first = today.AddMonths(-2).AddDays(-1);

        var created = await create.HandleAsync(new CreateRecurringCommand(
            TransactionType.Expense, 600m, bank, Frequency.Monthly, first, Description: "Alquiler", Payee: "Casero"));
        Assert.True(created.IsSuccess, created.Error?.Message);

        // Al crearlo ya se generan las ocurrencias que habían vencido (3: hace 2 meses y un día, hace 1 mes y 1 día, ayer…).
        var generated = (await finance.GetTransactionsAsync(new TransactionFilter())).Where(t => t.Description == "Alquiler").ToList();
        Assert.InRange(generated.Count, 2, 3);
        Assert.All(generated, t => Assert.Equal(600m, t.Amount));

        Assert.Equal(0, (await process.HandleAsync(new ProcessDueRecurringCommand())).Value); // idempotente: nada nuevo
        Assert.Equal(generated.Count,
            (await finance.GetTransactionsAsync(new TransactionFilter())).Count(t => t.Description == "Alquiler"));

        var item = Assert.Single(await recurring.ListAsync());
        Assert.True(item.IsActive);
        Assert.True(item.NextDue > today);
        Assert.Equal("Casero", item.DestinationName);

        // Pausar y reanudar no genera lo que se saltó; eliminar conserva los movimientos creados.
        Assert.True((await setActive.HandleAsync(new SetRecurringActiveCommand(item.Id, false))).IsSuccess);
        Assert.False(Assert.Single(await recurring.ListAsync()).IsActive);
        Assert.True((await setActive.HandleAsync(new SetRecurringActiveCommand(item.Id, true))).IsSuccess);
        Assert.True((await delete.HandleAsync(new DeleteRecurringCommand(item.Id))).IsSuccess);
        Assert.Empty(await recurring.ListAsync());
        Assert.Equal(generated.Count,
            (await finance.GetTransactionsAsync(new TransactionFilter())).Count(t => t.Description == "Alquiler"));
    }

    [RequiresDatabaseFact]
    public async Task Un_recurrente_se_puede_saltar_y_corregir_solo_hacia_delante_o_en_todas()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var create = sp.GetRequiredService<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>();
        var edit = sp.GetRequiredService<ICommandHandler<EditRecurringCommand, RecurringTransactionId>>();
        var skip = sp.GetRequiredService<ICommandHandler<SkipRecurringCommand, RecurringTransactionId>>();
        var recurring = sp.GetRequiredService<IRecurringQueries>();
        var finance = sp.GetRequiredService<IFinanceQueries>();

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 5000m))).Value;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var first = today.AddMonths(-2).AddDays(-1);
        var id = (await create.HandleAsync(new CreateRecurringCommand(
            TransactionType.Expense, 600m, bank, Frequency.Monthly, first, Description: "Alquiler", Payee: "Casero"))).Value;

        var before = Assert.Single(await recurring.ListAsync());
        Assert.True((await skip.HandleAsync(new SkipRecurringCommand(id))).IsSuccess);
        var skipped = Assert.Single(await recurring.ListAsync());
        Assert.True(skipped.NextDue > before.NextDue);                  // «solo esta»: salta la próxima fecha
        Assert.False((await skip.HandleAsync(new SkipRecurringCommand(RecurringTransactionId.New()))).IsSuccess);

        async Task<List<TransactionDto>> Alquiler() =>
            (await finance.GetTransactionsAsync(new TransactionFilter())).Where(t => t.Description == "Alquiler").ToList();
        var already = await Alquiler();
        Assert.All(already, t => Assert.Equal(600m, t.Amount));

        // «Esta y las siguientes»: sube el importe pero lo ya creado no cambia.
        var next = skipped.NextDue;
        Assert.True((await edit.HandleAsync(new EditRecurringCommand(id, 650m, bank, Frequency.Monthly, next, Description: "Alquiler", Payee: "Casero"))).IsSuccess);
        Assert.All(await Alquiler(), t => Assert.Equal(600m, t.Amount));
        Assert.Equal(650m, Assert.Single(await recurring.ListAsync()).Amount);

        // «Todas»: también corrige lo ya creado.
        Assert.True((await edit.HandleAsync(new EditRecurringCommand(id, 700m, bank, Frequency.Monthly, next, Description: "Alquiler", Payee: "Casero", ApplyToPast: true))).IsSuccess);
        var all = await Alquiler();
        Assert.Equal(already.Count, all.Count);
        Assert.All(all, t => Assert.Equal(700m, t.Amount));
    }

    [RequiresDatabaseFact]
    public async Task La_edicion_masiva_cambia_la_categoria_y_elimina_varios_movimientos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var recategorize = sp.GetRequiredService<ICommandHandler<RecategorizeTransactionsCommand, int>>();
        var deleteMany = sp.GetRequiredService<ICommandHandler<DeleteTransactionsCommand, int>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m))).Value;
        var savings = (await open.HandleAsync(new OpenAccountCommand("Ahorro", AccountKind.Savings, "EUR", 0m))).Value;
        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Comida", null))).Value;
        var day = new DateOnly(2027, 5, 10);

        async Task<TransactionId> Spend(string payee, decimal amount) =>
            (await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, day, amount, bank, Payee: payee))).Value.Id;

        var a = await Spend("Super A", 10m);
        var b = await Spend("Super B", 20m);
        var c = await Spend("Super C", 30m);
        var transfer = (await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Transfer, day, 50m, bank, TargetAccountId: savings))).Value.Id;

        // Categoriza tres gastos y una transferencia: la transferencia se salta.
        var changed = await recategorize.HandleAsync(new RecategorizeTransactionsCommand([a, b, transfer, a], food));
        Assert.Equal(2, changed.Value);

        var all = await queries.GetTransactionsAsync(new TransactionFilter(AccountId: bank));
        Assert.Equal("Comida", all.Single(t => t.Id == a).CategoryName);
        Assert.Null(all.Single(t => t.Id == c).CategoryName);
        Assert.Null(all.Single(t => t.Id == transfer).CategoryName);

        // Repetirlo no cambia nada; quitarla sí.
        Assert.Equal(0, (await recategorize.HandleAsync(new RecategorizeTransactionsCommand([a, b], food))).Value);
        Assert.Equal(1, (await recategorize.HandleAsync(new RecategorizeTransactionsCommand([a], null))).Value);

        Assert.True((await recategorize.HandleAsync(new RecategorizeTransactionsCommand([], food))).IsFailure);
        Assert.True((await recategorize.HandleAsync(new RecategorizeTransactionsCommand([a], CategoryId.New()))).IsFailure);

        // Eliminar: los inexistentes se omiten.
        var removed = await deleteMany.HandleAsync(new DeleteTransactionsCommand([a, b, TransactionId.New()]));
        Assert.Equal(2, removed.Value);
        Assert.Equal(0, (await deleteMany.HandleAsync(new DeleteTransactionsCommand([a]))).Value);
        Assert.True((await deleteMany.HandleAsync(new DeleteTransactionsCommand([]))).IsFailure);

        var left = await queries.GetTransactionsAsync(new TransactionFilter(AccountId: bank));
        Assert.Equal(2, left.Count);
        Assert.Contains(left, t => t.Id == c);
        Assert.Contains(left, t => t.Id == transfer);
    }

    [RequiresDatabaseFact]
    public async Task La_papelera_oculta_restaura_y_borra_para_siempre()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var delete = sp.GetRequiredService<ICommandHandler<DeleteTransactionCommand, TransactionId>>();
        var deleteMany = sp.GetRequiredService<ICommandHandler<DeleteTransactionsCommand, int>>();
        var restore = sp.GetRequiredService<ICommandHandler<RestoreTransactionsCommand, int>>();
        var purge = sp.GetRequiredService<ICommandHandler<PurgeTrashCommand, int>>();
        var purgeExpired = sp.GetRequiredService<ICommandHandler<PurgeExpiredTrashCommand, int>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();
        var db = sp.GetRequiredService<ContabotDbContext>();

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m))).Value;
        var day = new DateOnly(2027, 6, 1);
        async Task<TransactionId> Spend(string payee, decimal amount) =>
            (await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, day, amount, bank, Payee: payee))).Value.Id;
        async Task<decimal> Balance() => (await queries.GetOwnAccountsAsync()).Single(x => x.Id == bank).SignedBalance;

        var a = await Spend("A", 100m);
        var b = await Spend("B", 50m);
        var c = await Spend("C", 25m);
        Assert.Equal(825m, await Balance());

        // A la papelera: deja de contar en saldos y listas, y se ve en la papelera.
        Assert.True((await delete.HandleAsync(new DeleteTransactionCommand(a))).IsSuccess);
        Assert.Equal(2, (await deleteMany.HandleAsync(new DeleteTransactionsCommand([b, c]))).Value);
        Assert.Equal(1000m, await Balance());
        Assert.Empty(await queries.GetTransactionsAsync(new TransactionFilter(AccountId: bank)));
        var trashed = await queries.GetTransactionsAsync(new TransactionFilter(Trashed: true));
        Assert.Equal(3, trashed.Count);
        Assert.All(trashed, t => Assert.NotNull(t.DeletedAt));
        Assert.True((await delete.HandleAsync(new DeleteTransactionCommand(a))).IsFailure);   // ya no existe entre los activos

        // Restaurar: vuelve a contar. Repetirlo no hace nada.
        Assert.Equal(1, (await restore.HandleAsync(new RestoreTransactionsCommand([a]))).Value);
        Assert.Equal(0, (await restore.HandleAsync(new RestoreTransactionsCommand([a]))).Value);
        Assert.Equal(900m, await Balance());
        Assert.True((await restore.HandleAsync(new RestoreTransactionsCommand([]))).IsFailure);

        // Borrar para siempre solo alcanza a lo que está en la papelera.
        Assert.Equal(1, (await purge.HandleAsync(new PurgeTrashCommand([a, b]))).Value);   // `a` está activo: se ignora
        Assert.True((await purge.HandleAsync(new PurgeTrashCommand([]))).IsFailure);
        Assert.Equal(1, (await purge.HandleAsync(new PurgeTrashCommand())).Value);        // vacía lo que queda (c)
        Assert.Empty(await queries.GetTransactionsAsync(new TransactionFilter(Trashed: true)));
        Assert.Equal(900m, await Balance());

        // Caducidad: lo que lleva más de 30 días en la papelera se borra; lo reciente se queda.
        var old = await Spend("Viejo", 10m);
        var recent = await Spend("Reciente", 20m);
        await deleteMany.HandleAsync(new DeleteTransactionsCommand([old, recent]));
        await db.Database.ExecuteSqlAsync($"""UPDATE transactions SET deleted_at = now() - interval '31 days' WHERE "Id" = {old.Value}""");
        Assert.Equal(1, (await purgeExpired.HandleAsync(new PurgeExpiredTrashCommand())).Value);
        var left = await queries.GetTransactionsAsync(new TransactionFilter(Trashed: true));
        Assert.Equal(recent, left.Single().Id);
        Assert.Equal(0, (await purgeExpired.HandleAsync(new PurgeExpiredTrashCommand())).Value);
    }

    [RequiresDatabaseFact]
    public async Task La_salud_financiera_se_calcula_con_ingresos_gastos_deudas_y_presupuestos_reales()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var set = sp.GetRequiredService<ICommandHandler<SetBudgetCommand, BudgetId>>();
        var health = sp.GetRequiredService<IHealthQueries>();
        var today = new DateOnly(2027, 4, 20);

        Assert.False((await health.GetAsync(today)).HasData);   // sin movimientos no hay nota

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 6000m))).Value;
        await open.HandleAsync(new OpenAccountCommand("Préstamo", AccountKind.Loan, "EUR", 3000m,
            MonthlyPayment: 600m, TermMonths: 24, AnnualRate: 8m));
        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Comida", null))).Value;
        await set.HandleAsync(new SetBudgetCommand(food, 100m, "EUR"));

        foreach (var month in new[] { 1, 2, 3 })
        {
            await record.HandleAsync(new RecordTransactionCommand(TransactionType.Income, new DateOnly(2027, month, 5), 3000m, bank, Payee: "Empresa"));
            await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2027, month, 10), 2000m, bank, Payee: "Casa"));
        }
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2027, 4, 8), 140m, bank, Payee: "Super", CategoryId: food)); // presupuesto pasado

        var report = await health.GetAsync(today, "EUR");

        Assert.True(report.HasData);
        Assert.Equal("EUR", report.Currency);
        Assert.Equal(["savings", "emergency", "debt", "budgets", "networth"], report.Factors.Select(f => f.Key).ToArray());
        Assert.True(report.Factors.Single(f => f.Key == "savings").Score > 0);
        Assert.Equal(0, report.Factors.Single(f => f.Key == "budgets").Score);          // el único presupuesto está pasado
        Assert.Equal(67, report.Factors.Single(f => f.Key == "debt").Score);            // cuota 600 sobre 3.000 de ingreso = 20 %
        Assert.InRange(report.Score!.Value, 1, 99);
        Assert.NotNull(report.Level);
    }

    [RequiresDatabaseFact]
    public async Task El_plan_anual_compara_lo_previsto_con_lo_real_por_mes()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var set = sp.GetRequiredService<ICommandHandler<SetBudgetCommand, BudgetId>>();
        var createRecurring = sp.GetRequiredService<ICommandHandler<CreateRecurringCommand, RecurringTransactionId>>();
        var plans = sp.GetRequiredService<IYearPlanQueries>();

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 5000m))).Value;
        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Comida", null))).Value;
        var home = (await createCategory.HandleAsync(new CreateCategoryCommand("Casa", null))).Value;
        await set.HandleAsync(new SetBudgetCommand(food, 200m, "EUR"));
        await set.HandleAsync(new SetBudgetCommand(food, 300m, "EUR", OnlyMonth: new DateOnly(2027, 12, 1)));
        await createRecurring.HandleAsync(new CreateRecurringCommand(
            TransactionType.Income, 2500m, bank, Frequency.Monthly, new DateOnly(2027, 1, 28), Description: "Nómina", Payee: "Empresa"));
        await createRecurring.HandleAsync(new CreateRecurringCommand(
            TransactionType.Expense, 700m, bank, Frequency.Monthly, new DateOnly(2027, 1, 3), Description: "Alquiler", Payee: "Casero", CategoryId: home));

        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2027, 3, 4), 90m, bank, Payee: "Super", CategoryId: food));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2027, 3, 9), 12m, bank, Payee: "Kiosco"));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Income, new DateOnly(2027, 3, 28), 2600m, bank, Payee: "Empresa"));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, new DateOnly(2026, 3, 4), 999m, bank, Payee: "Otro año", CategoryId: food));

        var plan = await plans.GetAsync(2027, "EUR");
        Assert.Equal((2027, "EUR", 12), (plan.Year, plan.Currency, plan.Months.Count));
        Assert.Equal(200m + 700m, plan.Months[0].PlannedExpense);                  // presupuesto + alquiler (Casa no tiene presupuesto)
        Assert.Equal(300m + 700m, plan.Months[11].PlannedExpense);                 // diciembre con su propio límite
        Assert.Equal(2500m, plan.Months[0].PlannedIncome);
        Assert.Equal((102m, 2600m), (plan.Months[2].ActualExpense, plan.Months[2].ActualIncome));
        Assert.Equal(0m, plan.Months[0].ActualExpense);                           // solo cuenta el año pedido

        Assert.Equal(["Casa", "Comida", "Sin categoría"], plan.Categories.Select(c => c.Name).ToArray());
        Assert.Equal((11 * 200m + 300m, 90m), (plan.Categories[1].Planned, plan.Categories[1].Actual));
        Assert.Equal(12m, plan.Categories[2].Actual);

        var empty = await plans.GetAsync(2027, "USD");
        Assert.Equal(0m, empty.Total.PlannedExpense + empty.Total.ActualExpense);
    }

    [RequiresDatabaseFact]
    public async Task Un_presupuesto_compara_el_limite_con_lo_gastado_del_mes()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var set = sp.GetRequiredService<ICommandHandler<SetBudgetCommand, BudgetId>>();
        var delete = sp.GetRequiredService<ICommandHandler<DeleteBudgetCommand, BudgetId>>();
        var budgets = sp.GetRequiredService<IBudgetQueries>();

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 1000m))).Value;
        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Comida", null))).Value;
        var fun = (await createCategory.HandleAsync(new CreateCategoryCommand("Mascotas", null))).Value;

        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 80m, bank, Payee: "Super", CategoryId: food));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day, 50m, bank, Payee: "Cine", CategoryId: fun));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, Day.AddMonths(-1), 999m, bank, Payee: "Super", CategoryId: food));
        await record.HandleAsync(new RecordTransactionCommand(TransactionType.Income, Day, 300m, bank, Payee: "Venta", CategoryId: food));

        var first = await set.HandleAsync(new SetBudgetCommand(food, 100m, "EUR"));
        Assert.True(first.IsSuccess);
        var again = await set.HandleAsync(new SetBudgetCommand(food, 90m, "EUR")); // misma categoría: cambia el límite, no duplica
        Assert.Equal(first.Value, again.Value);
        Assert.False((await set.HandleAsync(new SetBudgetCommand(food, 0m, "EUR"))).IsSuccess);

        var overview = await budgets.GetAsync(Day, "EUR");
        var line = Assert.Single(overview.Budgets);
        Assert.Equal(("Comida", 90m, 80m), (line.Category, line.Limit, line.Spent));   // ni el mes anterior ni el ingreso cuentan
        Assert.Equal(10m, line.Remaining);
        Assert.False(line.IsOver);
        var other = Assert.Single(overview.Unbudgeted);
        Assert.Equal(("Mascotas", 50m), (other.Category, other.Spent));
        Assert.Empty((await budgets.GetAsync(Day, "USD")).Budgets);                    // otra moneda: otro presupuesto

        await set.HandleAsync(new SetBudgetCommand(food, 60m, "EUR"));
        Assert.True(Assert.Single((await budgets.GetAsync(Day, "EUR")).Budgets).IsOver);

        Assert.True((await delete.HandleAsync(new DeleteBudgetCommand(first.Value))).IsSuccess);
        Assert.Empty((await budgets.GetAsync(Day, "EUR")).Budgets);
    }

    [RequiresDatabaseFact]
    public async Task Un_presupuesto_con_arrastre_suma_lo_que_sobra_y_resta_lo_que_se_pasa()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var set = sp.GetRequiredService<ICommandHandler<SetBudgetCommand, BudgetId>>();
        var clear = sp.GetRequiredService<ICommandHandler<ClearBudgetMonthCommand, BudgetId>>();
        var budgets = sp.GetRequiredService<IBudgetQueries>();
        var db = sp.GetRequiredService<ContabotDbContext>();

        var bank = (await open.HandleAsync(new OpenAccountCommand("Banco", AccountKind.Checking, "EUR", 5000m))).Value;
        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Comida", null))).Value;
        var id = (await set.HandleAsync(new SetBudgetCommand(food, 100m, "EUR", Rollover: true))).Value;

        // El presupuesto «empezó» en octubre: oct gasta 70 (sobran 30), nov gasta 130 (faltan 30), dic gasta 20.
        db.Entry(await db.Budgets.SingleAsync(b => b.Id == id)).Property(b => b.StartMonth).CurrentValue = new DateOnly(2026, 10, 1);
        await db.SaveChangesAsync();
        foreach (var (date, amount) in new[] { (new DateOnly(2026, 10, 9), 70m), (new DateOnly(2026, 11, 9), 130m), (new DateOnly(2026, 12, 9), 20m) })
            await record.HandleAsync(new RecordTransactionCommand(TransactionType.Expense, date, amount, bank, Payee: "Super", CategoryId: food));
        db.ChangeTracker.Clear();

        var oct = Assert.Single((await budgets.GetAsync(new DateOnly(2026, 10, 1), "EUR")).Budgets);
        Assert.Equal(0m, oct.Carry);                                   // el primer mes no arrastra nada
        var nov = Assert.Single((await budgets.GetAsync(new DateOnly(2026, 11, 1), "EUR")).Budgets);
        Assert.Equal(30m, nov.Carry);
        Assert.Equal(130m, nov.Available);
        Assert.Equal(0m, nov.Remaining);
        Assert.False(nov.IsOver);
        var dec = Assert.Single((await budgets.GetAsync(new DateOnly(2026, 12, 1), "EUR")).Budgets);
        Assert.Equal(0m, dec.Carry);                                   // +30 de octubre −30 de noviembre
        Assert.Equal(80m, dec.Remaining);

        // Un límite propio de noviembre cambia lo que se arrastra a diciembre.
        await set.HandleAsync(new SetBudgetCommand(food, 150m, "EUR", OnlyMonth: new DateOnly(2026, 11, 1)));
        db.ChangeTracker.Clear();
        var nov2 = Assert.Single((await budgets.GetAsync(new DateOnly(2026, 11, 1), "EUR")).Budgets);
        Assert.True(nov2.MonthOverride);
        Assert.Equal(150m, nov2.Limit);
        Assert.Equal(50m, Assert.Single((await budgets.GetAsync(new DateOnly(2026, 12, 1), "EUR")).Budgets).Carry);

        Assert.True((await clear.HandleAsync(new ClearBudgetMonthCommand(id, new DateOnly(2026, 11, 1)))).IsSuccess);
        db.ChangeTracker.Clear();
        Assert.False(Assert.Single((await budgets.GetAsync(new DateOnly(2026, 11, 1), "EUR")).Budgets).MonthOverride);
    }

    [RequiresDatabaseFact]
    public async Task Copiar_el_mes_anterior_iguala_los_limites_del_mes()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var set = sp.GetRequiredService<ICommandHandler<SetBudgetCommand, BudgetId>>();
        var copy = sp.GetRequiredService<ICommandHandler<CopyBudgetMonthCommand, int>>();
        var budgets = sp.GetRequiredService<IBudgetQueries>();
        var db = sp.GetRequiredService<ContabotDbContext>();

        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Comida", null))).Value;
        var pets = (await createCategory.HandleAsync(new CreateCategoryCommand("Mascotas", null))).Value;
        await set.HandleAsync(new SetBudgetCommand(food, 100m, "EUR"));
        await set.HandleAsync(new SetBudgetCommand(pets, 40m, "EUR"));
        await set.HandleAsync(new SetBudgetCommand(food, 160m, "EUR", OnlyMonth: new DateOnly(2026, 11, 1))); // noviembre con más comida

        Assert.False((await copy.HandleAsync(new CopyBudgetMonthCommand("EUR", new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 20)))).IsSuccess);

        var changed = await copy.HandleAsync(new CopyBudgetMonthCommand("EUR", new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 1)));
        Assert.Equal(1, changed.Value);                                // solo Comida difería
        db.ChangeTracker.Clear();
        var dec = (await budgets.GetAsync(new DateOnly(2026, 12, 1), "EUR")).Budgets.ToDictionary(b => b.Category);
        Assert.Equal(160m, dec["Comida"].Limit);
        Assert.Equal(40m, dec["Mascotas"].Limit);

        // Copiar de un mes sin límites propios a otro que sí los tiene quita el límite propio.
        var back = await copy.HandleAsync(new CopyBudgetMonthCommand("EUR", new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 1)));
        Assert.Equal(1, back.Value);
        db.ChangeTracker.Clear();
        var again = (await budgets.GetAsync(new DateOnly(2026, 12, 1), "EUR")).Budgets.First(b => b.Category == "Comida");
        Assert.Equal(100m, again.Limit);
        Assert.False(again.MonthOverride);
        Assert.Equal(0, (await copy.HandleAsync(new CopyBudgetMonthCommand("EUR", new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 1)))).Value);
    }

    [RequiresDatabaseFact]
    public async Task Los_presupuestos_que_no_existen_se_rechazan_sin_romper_nada()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var set = sp.GetRequiredService<ICommandHandler<SetBudgetCommand, BudgetId>>();
        var clear = sp.GetRequiredService<ICommandHandler<ClearBudgetMonthCommand, BudgetId>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();

        Assert.False((await set.HandleAsync(new SetBudgetCommand(CategoryId.New(), 50m, "EUR"))).IsSuccess);   // categoría inexistente
        Assert.False((await clear.HandleAsync(new ClearBudgetMonthCommand(BudgetId.New(), Day))).IsSuccess);    // presupuesto inexistente

        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Comida", null))).Value;
        var id = (await set.HandleAsync(new SetBudgetCommand(food, 100m, "EUR", Rollover: false))).Value;
        Assert.True((await clear.HandleAsync(new ClearBudgetMonthCommand(id, Day))).IsSuccess);                 // sin límite propio: no hace nada
        Assert.True((await set.HandleAsync(new SetBudgetCommand(food, 100m, "EUR", Rollover: true))).IsSuccess); // activar el arrastre
        Assert.True((await sp.GetRequiredService<IBudgetQueries>().GetAsync(Day, "EUR")).Budgets.Single().Rollover);
    }

    [RequiresDatabaseFact]
    public async Task Importar_firefly_crea_cuentas_y_movimientos_y_repetirlo_no_duplica()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var preview = sp.GetRequiredService<ICommandHandler<PreviewImportCommand, ImportPreview>>();
        var import = sp.GetRequiredService<ICommandHandler<ImportTransactionsCommand, ImportResult>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        const string header = "user_id,group_id,journal_id,created_at,updated_at,group_title,type,currency_code,currency_name,currency_decimal_places," +
            "amount,foreign_currency_code,foreign_amount,description,date,source_name,source_iban,source_type,destination_name," +
            "destination_iban,destination_type,reconciled,category_name,budget_name,bill_name,tags,notes\n";
        var csv = header +
            "1,1,1,x,x,,Opening balance,EUR,Euro,2,1000.00,,,Saldo inicial,2026-01-01T00:00:00+01:00,Initial balance,,Initial balance account,Banco,,Asset account,0,,,,,\n" +
            "1,2,2,x,x,,Withdrawal,EUR,Euro,2,-45.50,,,Compra,2026-12-01T00:00:00+01:00,Banco,,Asset account,Mercadona,,Expense account,0,Supermercado,,,,\n" +
            "1,3,3,x,x,,Withdrawal,EUR,Euro,2,-3.00,,,Café,2026-12-01T00:00:00+01:00,Banco,,Asset account,Bar,,Expense account,0,,,,,\n" +
            "1,4,4,x,x,,Withdrawal,EUR,Euro,2,-3.00,,,Café,2026-12-01T00:00:00+01:00,Banco,,Asset account,Bar,,Expense account,0,,,,,\n" +
            "1,5,5,x,x,,Deposit,EUR,Euro,2,2000.00,,,Nómina,2026-12-02T00:00:00+01:00,Empresa,,Revenue account,Banco,,Asset account,0,,,,,\n" +
            "1,6,6,x,x,,Transfer,EUR,Euro,2,150.00,,,Pago tarjeta,2026-12-03T00:00:00+01:00,Banco,,Asset account,Visa,,Asset account,0,,,,,\n";

        var summary = (await preview.HandleAsync(new PreviewImportCommand(csv, ImportFormat.Firefly))).Value;
        Assert.Equal((5, 3, 1, 1), (summary.Rows, summary.Expenses, summary.Incomes, summary.Transfers));
        Assert.Equal(["Banco", "Visa"], summary.NewAccounts);
        Assert.Empty(await queries.GetOwnAccountsAsync());                  // analizar no crea nada

        var first = (await import.HandleAsync(new ImportTransactionsCommand(csv, ImportFormat.Firefly))).Value;
        Assert.Equal((5, 0, 1), (first.Imported, first.Duplicates, first.CreatedCategories));   // dos cafés iguales el mismo día: se importan los dos
        Assert.Equal(["Banco", "Visa"], first.CreatedAccounts.Order());
        Assert.Empty(first.Errors);

        var accounts = await queries.GetOwnAccountsAsync();
        Assert.Equal(1000m - 45.50m - 3m - 3m + 2000m - 150m, accounts.Single(a => a.Name == "Banco").SignedBalance);   // incluye el saldo inicial
        Assert.Equal(150m, accounts.Single(a => a.Name == "Visa").SignedBalance);
        var all = await queries.GetTransactionsAsync(new TransactionFilter(Take: 100));
        Assert.Equal(5, all.Count);
        Assert.Equal("Supermercado", all.Single(t => t.Description == "Compra").CategoryName);

        var again = (await import.HandleAsync(new ImportTransactionsCommand(csv, ImportFormat.Firefly))).Value;
        Assert.Equal((0, 5), (again.Imported, again.Duplicates));           // mismo archivo: nada nuevo
        Assert.Equal(5, (await queries.GetTransactionsAsync(new TransactionFilter(Take: 100))).Count);
    }

    [RequiresDatabaseFact]
    public async Task Importar_csv_generico_sobre_una_cuenta_y_reportar_filas_invalidas()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var import = sp.GetRequiredService<ICommandHandler<ImportTransactionsCommand, ImportResult>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var bank = (await open.HandleAsync(new OpenAccountCommand(
            "Popular", AccountKind.Checking, "EUR", 100m, OpeningDate: new DateOnly(2026, 12, 1)))).Value;

        var csv = "fecha;concepto;importe\n" +
                  "02/12/2026;Supermercado;-20,00\n" +
                  "03/12/2026;Devolución;5,50\n" +
                  "15/11/2026;Anterior a la apertura;-9,00\n" +        // la cuenta empieza el 01/12: esta fila se rechaza
                  "xx;Fecha mala;-1,00\n";

        Assert.False((await import.HandleAsync(new ImportTransactionsCommand(csv, ImportFormat.Generic))).IsSuccess); // falta la cuenta

        var result = (await import.HandleAsync(new ImportTransactionsCommand(csv, ImportFormat.Generic, bank))).Value;

        Assert.Equal(2, result.Imported);
        Assert.Equal([4, 5], result.Errors.Select(e => e.Line));
        Assert.Equal(100m - 20m + 5.5m, (await queries.GetOwnAccountsAsync()).Single().SignedBalance);
    }

    [RequiresDatabaseFact]
    public async Task Importar_con_el_preset_de_mint_deja_los_gastos_y_los_ingresos_en_la_cuenta()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var preview = sp.GetRequiredService<ICommandHandler<PreviewImportCommand, ImportPreview>>();
        var import = sp.GetRequiredService<ICommandHandler<ImportTransactionsCommand, ImportResult>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();
        var card = (await open.HandleAsync(new OpenAccountCommand("Visa", AccountKind.Checking, "EUR", 100m))).Value;

        var csv = "\"Date\",\"Description\",\"Original Description\",\"Amount\",\"Transaction Type\",\"Category\"\n" +
                  "\"3/4/2027\",\"Cafe\",\"CAFE\",\"4.50\",\"debit\",\"Coffee\"\n" +
                  "\"3/5/2027\",\"Paga\",\"ACME\",\"50.00\",\"credit\",\"Income\"\n";

        var seen = (await preview.HandleAsync(new PreviewImportCommand(csv, ImportFormat.Generic, card, ImportPreset.Mint))).Value;
        Assert.Equal((2, 1, 1), (seen.Rows, seen.Expenses, seen.Incomes));

        var done = (await import.HandleAsync(new ImportTransactionsCommand(csv, ImportFormat.Generic, card, ImportPreset.Mint))).Value;
        Assert.Equal(2, done.Imported);
        Assert.Equal(100m - 4.5m + 50m, (await queries.GetOwnAccountsAsync()).Single().SignedBalance);
        Assert.Contains(await queries.GetTransactionsAsync(new TransactionFilter(AccountId: card)), t => t.Date == new DateOnly(2027, 3, 4));
    }

    [RequiresDatabaseFact]
    public async Task Estadisticas_agregan_por_mes_categoria_y_detectan_microgastos_sobre_postgres()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var record = sp.GetRequiredService<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>();
        var createCategory = sp.GetRequiredService<ICommandHandler<CreateCategoryCommand, CategoryId>>();
        var stats = sp.GetRequiredService<IStatsQueries>();

        var bank = (await open.HandleAsync(new OpenAccountCommand(
            "Corriente", AccountKind.Checking, "EUR", 1000m, OpeningDate: new DateOnly(2026, 10, 1)))).Value;
        var food = (await createCategory.HandleAsync(new CreateCategoryCommand("Café y snacks", "#8D6E63"))).Value;

        async Task Expense(DateOnly date, decimal amount, string payee, CategoryId? category = null) =>
            Assert.True((await record.HandleAsync(new RecordTransactionCommand(
                TransactionType.Expense, date, amount, bank, payee, payee, CategoryId: category))).IsSuccess);

        // Octubre y noviembre completos; diciembre en curso (hoy = 12/12).
        await Expense(new(2026, 10, 3), 600m, "Alquiler");
        await Expense(new(2026, 11, 3), 600m, "Alquiler");
        foreach (var day in new[] { 5, 12, 19, 26 }) await Expense(new(2026, 11, day), 2m, "Cafetería", food);
        foreach (var day in new[] { 2, 9 }) await Expense(new(2026, 12, day), 2m, "Cafetería", food);
        Assert.True((await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Income, new(2026, 10, 28), 2000m, bank, Payee: "Nómina"))).IsSuccess);
        Assert.True((await record.HandleAsync(new RecordTransactionCommand(
            TransactionType.Income, new(2026, 11, 28), 2000m, bank, Payee: "Nómina"))).IsSuccess);

        var report = await stats.GetAsync(new StatsRequest(new DateOnly(2026, 12, 12), Months: 3, MicroThreshold: 5m));

        Assert.True(report.HasData);
        Assert.Equal("EUR", report.Currency);
        Assert.Equal(3, report.Series.Count);                          // oct, nov, dic
        Assert.True(report.Series[^1].InProgress);
        Assert.Equal(600m, report.Series[0].Expenses);
        Assert.Equal(608m, report.Series[1].Expenses);
        Assert.Equal(2000m, report.AvgIncome);                         // solo meses completos
        Assert.Equal(604m, report.AvgExpenses);
        Assert.Equal(1000m + 4000m - 1200m - 8m - 4m, report.NetWorth);
        Assert.Equal("Sin categoría", report.Categories[0].Name);      // el alquiler no tiene categoría
        Assert.Equal(6, report.Micro.Count);
        var payee = Assert.Single(report.Micro.Payees);
        Assert.Equal("Cafetería", payee.Name);
        Assert.Equal("Café y snacks", payee.Category);
        Assert.Equal(12m, payee.Total);
    }

    [RequiresDatabaseFact]
    public async Task Ingesta_resuelve_la_cuenta_por_los_ultimos_digitos_y_no_duplica_reintentos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var open = sp.GetRequiredService<ICommandHandler<OpenAccountCommand, AccountId>>();
        var ingest = sp.GetRequiredService<ICommandHandler<IngestPaymentCommand, RecordedTransaction>>();
        var queries = sp.GetRequiredService<IFinanceQueries>();

        var visa = (await open.HandleAsync(new OpenAccountCommand("Visa", AccountKind.CreditCard, "EUR", 0m, CreditLimit: 1000m, AccountNumber: "4321"))).Value;
        await open.HandleAsync(new OpenAccountCommand("Corriente", AccountKind.Checking, "EUR", 500m, AccountNumber: "ES12 3456 7890 0000 1111"));
        await open.HandleAsync(new OpenAccountCommand("Otra tarjeta", AccountKind.CreditCard, "EUR", 0m, CreditLimit: 500m, AccountNumber: "9999"));
        await open.HandleAsync(new OpenAccountCommand("Mastercard", AccountKind.CreditCard, "EUR", 0m, CreditLimit: 500m, AccountNumber: "4999"));

        IdempotencyKey Key(string k) => new("token-ingest", k);

        // Por últimos 4 dígitos de la tarjeta; el comercio se crea al vuelo.
        var first = await ingest.HandleAsync(new IngestPaymentCommand(Day, 4.5m, "Cafetería Sol", Key("notif-0001"), CardLast4: "4321", Currency: "eur"));
        Assert.True(first.IsSuccess);
        Assert.False(first.Value.Replayed);

        // El mismo aviso reenviado no duplica el gasto.
        var again = await ingest.HandleAsync(new IngestPaymentCommand(Day, 4.5m, "Cafetería Sol", Key("notif-0001"), CardLast4: "4321", Currency: "eur"));
        Assert.True(again.Value.Replayed);
        Assert.Equal(first.Value.Id, again.Value.Id);
        var visaDto = (await queries.GetOwnAccountsAsync()).Single(a => a.Id == visa);
        Assert.Equal(-4.5m, visaDto.SignedBalance);

        // Una cuenta con IBAN también se encuentra por sus últimos dígitos (ignorando espacios).
        Assert.True((await ingest.HandleAsync(new IngestPaymentCommand(Day, 10m, "Nómina extra", Key("notif-0002"), CardLast4: "1111", IsIncome: true))).IsSuccess);

        // Sin coincidencia → no encontrada; con varias → conflicto, nunca se adivina.
        Assert.Equal("not_found", (await ingest.HandleAsync(new IngestPaymentCommand(Day, 1m, "X", Key("notif-0003"), CardLast4: "0000"))).Error!.Code);
        Assert.Equal("conflict", (await ingest.HandleAsync(new IngestPaymentCommand(Day, 1m, "X", Key("notif-0004"), CardLast4: "999"))).Error!.Code);

        // Divisa distinta a la de la cuenta, importe no positivo y falta de cuenta: error de validación.
        Assert.Equal("validation", (await ingest.HandleAsync(new IngestPaymentCommand(Day, 1m, "X", Key("notif-0005"), CardLast4: "4321", Currency: "USD"))).Error!.Code);
        Assert.Equal("validation", (await ingest.HandleAsync(new IngestPaymentCommand(Day, 0m, "X", Key("notif-0006"), CardLast4: "4321"))).Error!.Code);
        Assert.Equal("validation", (await ingest.HandleAsync(new IngestPaymentCommand(Day, 1m, "X", Key("notif-0007")))).Error!.Code);

        // Con accountId explícito se resuelve aunque la tarjeta sea ambigua.
        Assert.True((await ingest.HandleAsync(new IngestPaymentCommand(Day, 2m, "Kiosco", Key("notif-0008"), AccountId: visa))).IsSuccess);
    }

    private sealed class CapturedEvents
    {
        public List<TransactionRecorded> Recorded { get; } = [];
        public bool AllPersistedWhenHandled { get; set; } = true;
    }

    private sealed class CapturingHandler(CapturedEvents captured, ContabotDbContext db)
        : Application.Abstractions.IDomainEventHandler<TransactionRecorded>
    {
        public async Task HandleAsync(TransactionRecorded e, CancellationToken ct = default)
        {
            captured.Recorded.Add(e);
            // Al llegar el evento, el movimiento ya debe estar confirmado en base de datos.
            var exists = await db.Transactions.AsNoTracking().AnyAsync(t => t.Id == e.TransactionId, ct);
            captured.AllPersistedWhenHandled &= exists;
        }
    }
}
