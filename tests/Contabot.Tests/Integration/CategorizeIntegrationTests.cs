using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Ai;
using Contabot.Application.Categories;
using Contabot.Application.Notifications;
using Contabot.Application.Queries;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Budgets;
using Contabot.Domain.Categories;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Contabot.Tests.Integration;

/// <summary>Sugerir y aplicar categorías con IA, sobre PostgreSQL real y con un modelo de mentira.</summary>
public sealed class CategorizeIntegrationTests : IAsyncLifetime
{
    private sealed class FakeAi : IAiClient
    {
        public int Calls { get; private set; }
        public AiRequest? Last { get; private set; }
        public Func<AiRequest, AiReply> Reply { get; set; } = _ => AiReply.Ok("[]");
        public Task<AiReply> CompleteAsync(AiRequest request, CancellationToken ct = default) { Calls++; Last = request; return Task.FromResult(Reply(request)); }
        public Task<AiReply> CompleteWithToolsAsync(AiRequest request, IReadOnlyList<AiTool> tools, Func<AiToolCall, CancellationToken, Task<string>> run, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AiModels> ListModelsAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Store(AiConfig config) : IAiSettingsStore
    {
        public AiConfig Config { get; set; } = config;
        public Task<AiStored> LoadAsync(CancellationToken ct = default) => Task.FromResult(new AiStored(Config, null));
        public Task SaveAsync(AiStored value, CancellationToken ct = default) => Task.CompletedTask;
    }

    private readonly string _database = $"contabot_cz_{Guid.NewGuid():N}";
    private readonly FakeAi _ai = new();
    private readonly Store _store = new(new AiConfig(true, AiProvider.Compatible, "m", "http://127.0.0.1:1", false, true));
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
        services.AddSingleton<IAiClient>(_ai);
        services.AddSingleton<IAiSettingsStore>(_store);
        _root = services.BuildServiceProvider();

        await using var scope = _root.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ContabotDbContext>();
        await db.Database.MigrateAsync();
        await DbSeeder.SeedAsync(db);
        // Las categorías iniciales ya no las siembra el arranque: nacen al terminar la bienvenida, en el idioma elegido.
        await scope.ServiceProvider.GetRequiredService<ICommandHandler<SeedDefaultCategoriesCommand, int>>()
            .HandleAsync(new SeedDefaultCategoriesCommand(Defaults));
    }

    private static readonly DefaultCategory[] Defaults =
        [new("Alimentación", "#43A047"), new("Transporte", "#1E88E5"), new("Ocio", "#E53935"), new("Salud", "#00ACC1"), new("Otros", "#9E9E9E")];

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

    private static async Task<AccountId> Bank(IServiceProvider sp, string name = "Banco") =>
        (await Get<ICommandHandler<OpenAccountCommand, AccountId>>(sp).HandleAsync(new OpenAccountCommand(name, AccountKind.Checking, "DOP", 100_000m))).Value;

    private static async Task<CategoryId> Category(IServiceProvider sp, string name) =>
        (await Get<IFinanceQueries>(sp).GetCategoriesAsync()).First(c => c.Name == name).Id;

    private static async Task<TransactionId> Spend(IServiceProvider sp, AccountId account, string date, decimal amount, string payee, CategoryId? category = null) =>
        (await Get<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>(sp).HandleAsync(
            new RecordTransactionCommand(TransactionType.Expense, DateOnly.Parse(date), amount, account, Payee: payee, CategoryId: category))).Value.Id;

    private static async Task<string?> CategoryOf(IServiceProvider sp, TransactionId id) =>
        (await Get<IFinanceQueries>(sp).GetTransactionsAsync(new TransactionFilter(Id: id))).Single().CategoryName;

    [RequiresDatabaseFact]
    public async Task Sugiere_por_comercio_sin_enviar_importes_y_descarta_lo_que_el_modelo_inventa()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Bank(sp);
        var health = await Category(sp, "Salud");
        await Spend(sp, bank, "2026-12-01", 350, "Farmacia Carol");
        await Spend(sp, bank, "2026-12-03", 150, "farmacia  carol");
        await Spend(sp, bank, "2026-12-04", 90, "Taller Mecánico Rivas");
        await Spend(sp, bank, "2026-12-05", 40, "Clínica Norte", health);      // ya tiene categoría: no se pregunta por él

        _ai.Reply = req =>
        {
            Assert.Contains("farmacia", req.User, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Clínica Norte", req.User);
            Assert.DoesNotContain("350", req.User);                             // ni importes ni cuentas viajan al modelo
            Assert.DoesNotContain("Banco", req.User);
            // El número depende del orden (más movimientos primero): 1 = Farmacia Carol (2), 2 = Taller.
            return AiReply.Ok("Claro:\n[{\"n\":1,\"categoria\":\"salud\"},{\"n\":2,\"categoria\":\"Viajes a Marte\"},{\"n\":7,\"categoria\":\"Salud\"}]");
        };

        var result = await Get<ICategorySuggester>(sp).SuggestAsync();

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Pending);
        var item = Assert.Single(result.Items);
        Assert.Equal("Salud", item.CategoryName);
        Assert.Equal(2, item.Count);
        Assert.Equal(500m, item.Total);
        Assert.Equal("DOP", item.Currency);
        Assert.Equal(2, item.TransactionIds.Count);
        Assert.Contains("farmacia", item.Text, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresDatabaseFact]
    public async Task No_llama_al_modelo_si_no_hay_nada_sin_categoria_o_si_la_ia_esta_apagada()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var suggester = Get<ICategorySuggester>(sp);

        var nothing = await suggester.SuggestAsync();
        Assert.True(nothing.Succeeded);
        Assert.Empty(nothing.Items);
        Assert.Equal(0, _ai.Calls);

        await Spend(sp, await Bank(sp), "2026-12-01", 10, "Algo");
        _store.Config = AiConfig.Off;
        var off = await suggester.SuggestAsync();
        Assert.False(off.Succeeded);
        Assert.Equal(0, _ai.Calls);
    }

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];

    [RequiresDatabaseFact]
    public async Task El_escaner_envia_la_foto_y_solo_los_nombres_de_las_categorias_y_devuelve_los_datos_leidos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Bank(sp);
        var food = await Category(sp, "Alimentación");
        await Spend(sp, bank, "2026-12-01", 777, "Movimiento secreto");

        _ai.Reply = _ => AiReply.Ok("""{"comercio":"Mercadona","fecha":"2026-12-18","total":45.5,"moneda":"EUR","categoria":"alimentacion"}""");
        var scan = await Get<IReceiptScanner>(sp).ScanAsync(Jpeg);

        Assert.True(scan.Succeeded, scan.Error);
        Assert.Equal(("Mercadona", 45.5m, food.Value), (scan.Merchant, scan.Total, scan.CategoryId));
        var request = _ai.Last!;
        Assert.Equal("image/jpeg", request.Image!.MediaType);
        Assert.Equal(Jpeg, request.Image.Data);
        Assert.Contains("Alimentación", request.User);
        Assert.Contains("Salud", request.User);
        Assert.DoesNotContain("777", request.User);                    // ni importes ni movimientos viajan al modelo
        Assert.DoesNotContain("Movimiento secreto", request.User);
        Assert.DoesNotContain("Banco", request.User);
    }

    [RequiresDatabaseFact]
    public async Task El_escaner_rechaza_formatos_pesos_o_ia_apagada_sin_llamar_al_modelo_y_avisa_si_no_lee_nada()
    {
        await using var scope = _root.CreateAsyncScope();
        var scanner = Get<IReceiptScanner>(scope.ServiceProvider);

        var pdf = await scanner.ScanAsync("%PDF-1.7 hola"u8.ToArray());
        Assert.Contains("JPG, PNG o WebP", pdf.Error);
        var huge = await scanner.ScanAsync([.. Jpeg, .. new byte[5 * 1024 * 1024]]);
        Assert.Contains("5 MB", huge.Error);
        Assert.Equal(0, _ai.Calls);

        _ai.Reply = _ => AiReply.Ok("""{"comercio":null}""");
        Assert.Contains("nítida", (await scanner.ScanAsync(Jpeg)).Error);
        _ai.Reply = _ => AiReply.Fail("Sin conexión.");
        Assert.Equal("Sin conexión.", (await scanner.ScanAsync(Jpeg)).Error);

        _store.Config = AiConfig.Off;
        var calls = _ai.Calls;
        Assert.Contains("desactivada", (await scanner.ScanAsync(Jpeg)).Error);
        Assert.Equal(calls, _ai.Calls);
    }

    [RequiresDatabaseFact]
    public async Task Un_fallo_del_modelo_o_una_respuesta_ilegible_no_rompen_nada()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        await Spend(sp, await Bank(sp), "2026-12-01", 10, "Algo raro");
        var suggester = Get<ICategorySuggester>(sp);

        _ai.Reply = _ => AiReply.Fail("sin saldo");
        var failed = await suggester.SuggestAsync();
        Assert.False(failed.Succeeded);
        Assert.Equal("sin saldo", failed.Error);

        _ai.Reply = _ => AiReply.Ok("no sé qué decirte");
        var garbage = await suggester.SuggestAsync();
        Assert.True(garbage.Succeeded);
        Assert.Empty(garbage.Items);
        Assert.Equal(1, garbage.Pending);
    }

    [RequiresDatabaseFact]
    public async Task Aplicar_categoriza_solo_lo_que_sigue_sin_categoria_y_deja_la_regla()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Bank(sp);
        var savings = await Bank(sp, "Ahorros");
        var health = await Category(sp, "Salud");
        var fun = await Category(sp, "Ocio");
        var a = await Spend(sp, bank, "2026-12-01", 350, "Farmacia Carol");
        var b = await Spend(sp, bank, "2026-12-02", 150, "Farmacia Carol");
        var chosen = await Spend(sp, bank, "2026-12-03", 20, "Farmacia Carol", fun);    // lo elegido a mano manda
        var transfer = (await Get<ICommandHandler<RecordTransactionCommand, RecordedTransaction>>(sp).HandleAsync(
            new RecordTransactionCommand(TransactionType.Transfer, new DateOnly(2026, 12, 4), 100, bank, TargetAccountId: savings))).Value.Id;

        var handler = Get<ICommandHandler<CategorizeTransactionsCommand, int>>(sp);
        var done = await handler.HandleAsync(new CategorizeTransactionsCommand([a, b, b, chosen, transfer], health, "  FARMACIA Carol "));

        Assert.Equal(2, done.Value);                                              // b repetido cuenta una vez; lo demás se salta
        Assert.Equal("Salud", await CategoryOf(sp, a));
        Assert.Equal("Salud", await CategoryOf(sp, b));
        Assert.Equal("Ocio", await CategoryOf(sp, chosen));
        Assert.Null(await CategoryOf(sp, transfer));
        Assert.Equal("farmacia carol", Assert.Single(await Get<ICategoryRuleQueries>(sp).ListAsync()).Pattern);

        // Repetirlo no cambia nada ni duplica la regla.
        Assert.Equal(0, (await handler.HandleAsync(new CategorizeTransactionsCommand([a, b], health, "farmacia carol"))).Value);
        Assert.Single(await Get<ICategoryRuleQueries>(sp).ListAsync());
    }

    [RequiresDatabaseFact]
    public async Task Aplicar_con_una_categoria_inexistente_o_demasiados_movimientos_falla_con_motivo()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var handler = Get<ICommandHandler<CategorizeTransactionsCommand, int>>(sp);

        var missing = await handler.HandleAsync(new CategorizeTransactionsCommand([], CategoryId.New()));
        Assert.True(missing.IsFailure);

        var many = Enumerable.Range(0, 501).Select(_ => TransactionId.New()).ToList();
        var tooMany = await handler.HandleAsync(new CategorizeTransactionsCommand(many, await Category(sp, "Salud")));
        Assert.True(tooMany.IsFailure);
    }

    [RequiresDatabaseFact]
    public async Task Eliminar_una_regla_la_quita_y_una_que_no_existe_da_error()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var id = (await Get<ICommandHandler<CreateCategoryRuleCommand, CategoryRuleId>>(sp).HandleAsync(new CreateCategoryRuleCommand("uber", await Category(sp, "Transporte")))).Value;
        var delete = Get<ICommandHandler<DeleteCategoryRuleCommand, CategoryRuleId>>(sp);

        Assert.True((await delete.HandleAsync(new DeleteCategoryRuleCommand(id))).IsSuccess);
        Assert.Empty(await Get<ICategoryRuleQueries>(sp).ListAsync());
        Assert.True((await delete.HandleAsync(new DeleteCategoryRuleCommand(id))).IsFailure);
    }

    [RequiresDatabaseFact]
    public async Task Las_categorias_iniciales_se_crean_una_sola_vez_y_nunca_pisan_las_existentes()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var queries = Get<IFinanceQueries>(sp);
        Assert.Equal(Defaults.Length, (await queries.GetCategoriesAsync()).Count);

        var again = await Get<ICommandHandler<SeedDefaultCategoriesCommand, int>>(sp).HandleAsync(new SeedDefaultCategoriesCommand([new("Food", "#43A047")]));
        Assert.Equal(0, again.Value);                                                   // ya había categorías: no añade las de otro idioma
        Assert.DoesNotContain(await queries.GetCategoriesAsync(), c => c.Name == "Food");
    }

    [RequiresDatabaseFact]
    public async Task Editar_una_categoria_cambia_nombre_y_color_y_rechaza_duplicados_y_colores_invalidos()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var update = Get<ICommandHandler<UpdateCategoryCommand, CategoryId>>(sp);
        var fun = await Category(sp, "Ocio");

        Assert.True((await update.HandleAsync(new UpdateCategoryCommand(fun, "Diversión", "#112233"))).IsSuccess);
        var edited = (await Get<ICategoryQueries>(sp).ListWithUsageAsync()).Single(c => c.Id == fun);
        Assert.Equal(("Diversión", "#112233"), (edited.Name, edited.Color));

        Assert.True((await update.HandleAsync(new UpdateCategoryCommand(fun, "diversión", null))).IsSuccess);   // mismo nombre propio: no es duplicado
        Assert.True((await update.HandleAsync(new UpdateCategoryCommand(fun, "salud", null))).IsFailure);
        Assert.True((await update.HandleAsync(new UpdateCategoryCommand(fun, "Diversión", "rojo"))).IsFailure);
        Assert.True((await update.HandleAsync(new UpdateCategoryCommand(fun, "   ", null))).IsFailure);
        Assert.True((await update.HandleAsync(new UpdateCategoryCommand(new CategoryId(Guid.NewGuid()), "X", null))).IsFailure);
    }

    [RequiresDatabaseFact]
    public async Task Borrar_una_categoria_deja_sus_movimientos_sin_categoria_y_se_lleva_presupuesto_y_reglas()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var bank = await Bank(sp);
        var health = await Category(sp, "Salud");
        var spent = await Spend(sp, bank, "2026-12-01", 350, "Farmacia Carol", health);
        await Get<ICommandHandler<CreateCategoryRuleCommand, CategoryRuleId>>(sp).HandleAsync(new CreateCategoryRuleCommand("farmacia", health));
        await Get<ICommandHandler<Contabot.Application.Budgets.SetBudgetCommand, BudgetId>>(sp).HandleAsync(new Contabot.Application.Budgets.SetBudgetCommand(health, 500m, "DOP"));

        var usage = (await Get<ICategoryQueries>(sp).ListWithUsageAsync()).Single(c => c.Id == health);
        Assert.Equal((1, 1, 1), (usage.Transactions, usage.Budgets, usage.Rules));

        var delete = Get<ICommandHandler<DeleteCategoryCommand, CategoryId>>(sp);
        Assert.True((await delete.HandleAsync(new DeleteCategoryCommand(health))).IsSuccess);
        Assert.Null(await CategoryOf(sp, spent));                                          // el gasto sigue, sin categoría
        Assert.Empty(await Get<ICategoryRuleQueries>(sp).ListAsync());
        Assert.DoesNotContain(await Get<ICategoryQueries>(sp).ListWithUsageAsync(), c => c.Id == health);
        Assert.True((await delete.HandleAsync(new DeleteCategoryCommand(health))).IsFailure);
    }
}

/// <summary>Los ajustes de IA sobre PostgreSQL real: guardar, leer y borrar.</summary>
public sealed class AiSettingsIntegrationTests : IAsyncLifetime
{
    private sealed class Reversible : ISecretProtector
    {
        public string Protect(string plainText) => "enc:" + plainText;
        public string? Unprotect(string protectedText) => protectedText.StartsWith("enc:") ? protectedText[4..] : null;
    }

    private readonly string _database = $"contabot_ai_{Guid.NewGuid():N}";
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
        services.AddSingleton<ISecretProtector, Reversible>();
        services.AddInfrastructure($"{_server};Database={_database}");
        _root = services.BuildServiceProvider();
        await using var scope = _root.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ContabotDbContext>().Database.MigrateAsync();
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
    public async Task Los_ajustes_de_ia_se_guardan_se_leen_y_los_valores_vacios_borran_la_fila()
    {
        await using var scope = _root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var queries = sp.GetRequiredService<IAiQueries>();
        var save = sp.GetRequiredService<ICommandHandler<SaveAiConfigCommand, bool>>();

        Assert.False((await queries.GetAsync()).Enabled);                           // sin nada guardado: apagada

        Assert.True((await save.HandleAsync(new SaveAiConfigCommand(true, AiProvider.Gemini, "gemini-x", "https://example.test", "secreta", false, true))).IsSuccess);
        var saved = await queries.GetAsync();
        Assert.Equal(new AiConfig(true, AiProvider.Gemini, "gemini-x", "https://example.test", true, true), saved);
        Assert.True(saved.CanChat);
        Assert.Equal("enc:secreta", (await sp.GetRequiredService<IAiSettingsStore>().LoadAsync()).ProtectedKey);

        Assert.True((await save.HandleAsync(new SaveAiConfigCommand(false, AiProvider.Gemini, "gemini-x", null, null, true))).IsSuccess);
        var cleared = await queries.GetAsync();
        Assert.False(cleared.Enabled);
        Assert.Null(cleared.BaseUrl);
        Assert.False(cleared.HasKey);
        Assert.False(cleared.ChatEnabled);
    }
}
