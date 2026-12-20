using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Ai;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Security;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Tests.Senders;

/// <summary>El chat (agente y resumen fijo) con un modelo de mentira: sin red y sin base de datos.</summary>
public class AiChatTests
{
    private sealed class FakeAi : IAiClient
    {
        public List<AiRequest> Completed { get; } = [];
        public List<AiRequest> WithTools { get; } = [];
        public Func<AiRequest, IReadOnlyList<AiTool>, Func<AiToolCall, CancellationToken, Task<string>>, Task<AiReply>> Agent { get; set; } =
            (_, _, _) => Task.FromResult(AiReply.Ok("Gastaste poco."));
        public Func<AiRequest, AiReply> Plain { get; set; } = _ => AiReply.Ok("Resumen fijo.");
        public AiModels Models { get; set; } = new(true, ["a", "b"], "a", null);

        public Task<AiReply> CompleteAsync(AiRequest request, CancellationToken ct = default) { Completed.Add(request); return Task.FromResult(Plain(request)); }
        public Task<AiReply> CompleteWithToolsAsync(AiRequest request, IReadOnlyList<AiTool> tools, Func<AiToolCall, CancellationToken, Task<string>> run, CancellationToken ct = default)
        { WithTools.Add(request); return Agent(request, tools, run); }
        public Task<AiModels> ListModelsAsync(CancellationToken ct = default) => Task.FromResult(Models);
    }

    private sealed class MemStore(AiConfig config) : IAiSettingsStore
    {
        public Task<AiStored> LoadAsync(CancellationToken ct = default) => Task.FromResult(new AiStored(config, null));
        public Task SaveAsync(AiStored value, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class ChatFinance : IFinanceQueries
    {
        private static readonly AccountId Bank = AccountId.New();
        private static readonly TransactionDto[] Rows =
        [
            new(TransactionId.New(), new DateOnly(2026, 12, 15), "Súper", 3500m, "DOP", TransactionType.Expense, Bank, "Cuenta DOP", AccountId.New(), "Súper", null, "Comida", 0),
            new(TransactionId.New(), new DateOnly(2026, 12, 16), "Alquiler", 20000m, "DOP", TransactionType.Expense, Bank, "Cuenta DOP", AccountId.New(), "Alquiler SA", null, "Vivienda", 0),
        ];

        public Task<IReadOnlyList<TransactionDto>> GetTransactionsAsync(TransactionFilter f, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TransactionDto>>(Rows.Where(t => (f.From is null || t.Date >= f.From) && (f.To is null || t.Date <= f.To) && f.Skip == 0).ToList());
        public Task<IReadOnlyList<AccountDto>> GetOwnAccountsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AccountDto>>([new AccountDto(Bank, "Cuenta DOP", AccountKind.Checking, AccountGroup.Asset, "DOP", 150000m, true, null, null, null, null, null, null, null)]);
        public Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CategoryDto>>([]);
        public Task<IReadOnlyList<CardStatementDto>> GetCardStatementsAsync(DateOnly today, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CardStatementDto>>([]);
        public Task<DashboardSummary> GetDashboardAsync(DateOnly month, string? currency = null, CancellationToken ct = default) =>
            Task.FromResult(new DashboardSummary("DOP", 0, 0, 0, 0, 0, [], [], ["DOP"]));
    }

    private sealed class Stats : IStatsQueries
    {
        public Task<StatsReport> GetAsync(StatsRequest r, CancellationToken ct = default) =>
            Task.FromResult(StatsCalculator.Build(r, r.Currency ?? "DOP", ["DOP"], [], []));
    }

    private sealed class Budgets : IBudgetQueries
    {
        public Task<BudgetOverview> GetAsync(DateOnly month, string currency, CancellationToken ct = default) => Task.FromResult(new BudgetOverview(currency, month, [], []));
        public Task<IReadOnlyList<string>> CurrenciesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(["DOP"]);
    }

    private sealed class Goals : IGoalQueries
    {
        public Task<IReadOnlyList<GoalDto>> ListAsync(DateOnly today, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<GoalDto>>([]);
    }

    private sealed class Upcoming : IUpcomingQueries
    {
        public Task<UpcomingOverview> GetAsync(DateOnly today, int days, CancellationToken ct = default) => Task.FromResult(new UpcomingOverview(today, today.AddDays(days), [], []));
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    /// <param name="model">Cada prueba usa el suyo: «sin herramientas» se recuerda por modelo mientras dure el proceso.</param>
    private static ServiceProvider BuildChat(FakeAi ai, string model, bool chatEnabled = true)
    {
        var services = new ServiceCollection().AddApplication().AddInfrastructure("Host=unused");
        services.AddSingleton<IAiSettingsStore>(new MemStore(new AiConfig(true, AiProvider.Compatible, model, "http://127.0.0.1:1", false, chatEnabled)));
        services.AddSingleton<IAiClient>(ai);
        services.AddSingleton<IFinanceQueries>(new ChatFinance());
        services.AddSingleton<IStatsQueries, Stats>();
        services.AddSingleton<IBudgetQueries, Budgets>();
        services.AddSingleton<IGoalQueries, Goals>();
        services.AddSingleton<IUpcomingQueries, Upcoming>();
        services.AddSingleton<TimeProvider, Clock>();
        services.AddSingleton<ICurrentActor>(new AnyActor());
        services.AddLogging();
        return services.BuildServiceProvider();
    }

    private sealed class AnyActor : ICurrentActor
    {
        public Task<Actor> GetAsync(CancellationToken ct = default) => Task.FromResult(Actor.User("u", AppRole.Admin));
    }

    private static IFinanceChat Chat(ServiceProvider sp) => sp.GetRequiredService<IFinanceChat>();

    [Fact]
    public async Task Sin_el_chat_activado_no_pregunta_ni_lista_modelos()
    {
        var ai = new FakeAi();
        using var sp = BuildChat(ai, "m-off", chatEnabled: false);

        var reply = await Chat(sp).AskAsync("¿Cuánto gasté?", []);
        Assert.False(reply.Succeeded);
        Assert.Contains("desactivado", reply.Error);
        Assert.False((await Chat(sp).ListModelsAsync()).Succeeded);
        Assert.Empty(ai.WithTools);
    }

    [Fact]
    public async Task Rechaza_preguntas_vacias_o_largas_y_nombres_de_modelo_absurdos()
    {
        using var sp = BuildChat(new FakeAi(), "m-valid");
        Assert.False((await Chat(sp).AskAsync("   ", [])).Succeeded);
        Assert.False((await Chat(sp).AskAsync(new string('x', FinanceChatLimits.MaxQuestion + 1), [])).Succeeded);
        Assert.False((await Chat(sp).AskAsync("hola", [], new string('m', 101))).Succeeded);
    }

    [Fact]
    public async Task El_agente_recibe_el_prompt_con_la_fecha_el_historial_recortado_y_el_modelo_elegido()
    {
        var ai = new FakeAi();
        using var sp = BuildChat(ai, "m-agent");
        var history = Enumerable.Range(0, 10).Select(i => new AiTurn(i % 2 == 0, $"turno {i}")).ToList();

        var reply = await Chat(sp).AskAsync("¿Cuánto gasté?", history, " otro-modelo ");

        Assert.True(reply.Succeeded);
        Assert.Equal("Gastaste poco.", reply.Text);
        var request = Assert.Single(ai.WithTools);
        Assert.Contains("2026-12-19", request.System);
        Assert.Equal(6, request.History!.Count);
        Assert.Equal("turno 9", request.History[^1].Text);
        Assert.Equal("otro-modelo", request.Model);
        Assert.Empty(ai.Completed);
    }

    [Fact]
    public async Task Las_gráficas_pedidas_con_la_herramienta_sustituyen_a_los_marcadores_y_acompañan_la_respuesta()
    {
        var ai = new FakeAi
        {
            Agent = async (_, tools, run) =>
            {
                Assert.Contains(tools, t => t.Name == "grafica");
                var result = await run(new AiToolCall("1", "grafica", """{"serie":"gastos","desde":"2026-12-14","hasta":"2026-12-19"}"""), default);
                Assert.Contains("gráfica", result, StringComparison.OrdinalIgnoreCase);
                return new AiReply(true, "Aquí tienes. [[grafica:categorias]]", null, ToolsUsed: ["grafica"]);
            },
        };
        using var sp = BuildChat(ai, "m-chart");

        var reply = await Chat(sp).AskAsync("dame una gráfica de gastos", []);

        Assert.True(reply.Succeeded);
        Assert.DoesNotContain("[[", reply.Text);
        Assert.NotNull(reply.Charts);
        Assert.Single(reply.Charts!);
        Assert.Equal(new[] { "grafica" }, reply.ToolsUsed);
    }

    [Fact]
    public async Task Un_marcador_de_gráfica_sin_herramienta_se_dibuja_con_los_datos_del_hogar()
    {
        var ai = new FakeAi { Agent = (_, _, _) => Task.FromResult(AiReply.Ok("[[grafica:ingresos-gastos]] Así van tus meses.")) };
        using var sp = BuildChat(ai, "m-marker");

        var reply = await Chat(sp).AskAsync("dame una gráfica de ingresos y gastos", []);

        Assert.True(reply.Succeeded);
        Assert.DoesNotContain("[[", reply.Text);
        Assert.Contains("Así van tus meses.", reply.Text);
    }

    [Fact]
    public async Task Si_el_modelo_no_admite_herramientas_responde_con_el_resumen_y_no_vuelve_a_intentarlo()
    {
        var ai = new FakeAi { Agent = (_, _, _) => Task.FromResult(AiReply.NoTools("no soporta herramientas")) };
        using var sp = BuildChat(ai, "m-notools");

        var first = await Chat(sp).AskAsync("¿Cómo voy?", []);
        var second = await Chat(sp).AskAsync("¿Y ahora?", []);

        Assert.Equal("Resumen fijo.", first.Text);
        Assert.Equal("Resumen fijo.", second.Text);
        Assert.Single(ai.WithTools);                                  // la segunda vez ya no se prueba con herramientas
        Assert.Equal(2, ai.Completed.Count);
        Assert.Contains("Cuenta", ai.Completed[0].System);            // el resumen fijo lleva las cuentas del hogar
        Assert.Contains("DOP", ai.Completed[0].System);
    }

    [Fact]
    public async Task Un_error_del_proveedor_llega_tal_cual_en_ambos_modos()
    {
        var agentFails = new FakeAi { Agent = (_, _, _) => Task.FromResult(AiReply.Fail("sin saldo")) };
        using (var sp = BuildChat(agentFails, "m-fail-agent"))
            Assert.Equal("sin saldo", (await Chat(sp).AskAsync("hola", [])).Error);

        var plainFails = new FakeAi { Agent = (_, _, _) => Task.FromResult(AiReply.NoTools("x")), Plain = _ => AiReply.Fail("caído") };
        using (var sp = BuildChat(plainFails, "m-fail-plain"))
            Assert.Equal("caído", (await Chat(sp).AskAsync("hola", [])).Error);
    }

    [Fact]
    public async Task Los_modelos_salen_del_proveedor_cuando_el_chat_esta_activado()
    {
        using var sp = BuildChat(new FakeAi(), "m-models");
        var models = await Chat(sp).ListModelsAsync();
        Assert.True(models.Succeeded);
        Assert.Equal(["a", "b"], models.Models);
    }
}
