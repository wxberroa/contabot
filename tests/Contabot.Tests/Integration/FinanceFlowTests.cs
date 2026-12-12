using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Categories;
using Contabot.Application.Currencies;
using Contabot.Application.Institutions;
using Contabot.Application.Queries;
using Contabot.Application.Receipts;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.Institutions;
using Contabot.Domain.Receipts;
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
            "Visa", AccountKind.CreditCard, "EUR", 200m, CreditLimit: 1000m, StatementDay: 25, PaymentDay: 5))).Value;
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

        // Quitar uno y borrar el gasto: los comprobantes desaparecen con él (cascada).
        Assert.True((await remove.HandleAsync(new RemoveReceiptCommand(first.Value))).IsSuccess);
        Assert.Null(await receipts.GetFileAsync(first.Value));
        Assert.True((await delete.HandleAsync(new DeleteTransactionCommand(expense))).IsSuccess);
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
