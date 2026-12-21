using Contabot.Application;
using Contabot.Application.Ai;
using Contabot.Application.Planning;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Tests.Domain;

public class DebtTests
{
    private static DebtInput Debt(string name, decimal balance, decimal rate, decimal min, AccountKind kind = AccountKind.Loan) =>
        new(name, kind, balance, rate, min, false, true);

    private static readonly DebtInput[] Two =
    [
        Debt("Tarjeta", 1000m, 24m, 50m, AccountKind.CreditCard),   // alta tasa, saldo pequeño
        Debt("Coche", 5000m, 6m, 150m),
    ];

    [Fact]
    public void Sin_interes_las_cuotas_saldan_cada_deuda_en_su_plazo()
    {
        var plan = DebtPayoffCalculator.Simulate([Debt("A", 300m, 0m, 100m), Debt("B", 200m, 0m, 100m)], DebtStrategy.Minimum, 0m);

        Assert.True(plan.PaidOff);
        Assert.Equal(3, plan.Months);
        Assert.Equal(0m, plan.TotalInterest);
        Assert.Equal(500m, plan.TotalPaid);
        Assert.Equal(["B", "A"], plan.Order.Select(l => l.Name).ToArray());
        Assert.Equal([2, 3], plan.Order.Select(l => l.PaidOffMonth).ToArray());
    }

    [Fact]
    public void El_interes_se_devenga_cada_mes_sobre_el_saldo()
    {
        // 1.200 al 12 % anual (1 % al mes) pagando 100: el primer mes se cobran 12.
        var plan = DebtPayoffCalculator.Simulate([Debt("A", 1200m, 12m, 100m)], DebtStrategy.Minimum, 0m);

        Assert.True(plan.PaidOff);
        Assert.InRange(plan.Months, 13, 14);
        Assert.InRange(plan.TotalInterest, 75m, 90m);
        Assert.Equal(1200m + plan.TotalInterest, plan.TotalPaid, 2);
    }

    [Fact]
    public void Con_dinero_extra_se_termina_antes_y_se_paga_menos_interes()
    {
        var c = DebtPayoffCalculator.Compare(Two, 200m);

        Assert.True(c.Minimum.PaidOff && c.Snowball.PaidOff && c.Avalanche.PaidOff);
        Assert.True(c.Snowball.Months < c.Minimum.Months);
        Assert.True(c.Avalanche.TotalInterest < c.Minimum.TotalInterest);
        Assert.True(c.SavedByAvalanche > 0);
        Assert.True(c.SavedBySnowball > 0);
        Assert.Equal(200m, c.Extra);
    }

    [Fact]
    public void La_avalancha_ataca_la_tasa_mas_alta_y_la_bola_de_nieve_el_saldo_mas_pequeno()
    {
        // Aquí la tarjeta es a la vez la más pequeña y la más cara; se separan con una deuda pequeña y barata.
        DebtInput[] debts = [Debt("Pequeña", 300m, 2m, 30m), Debt("Cara", 3000m, 30m, 100m)];

        var snow = DebtPayoffCalculator.Simulate(debts, DebtStrategy.Snowball, 150m);
        var avalanche = DebtPayoffCalculator.Simulate(debts, DebtStrategy.Avalanche, 150m);

        Assert.Equal("Pequeña", snow.Order[0].Name);
        Assert.Equal("Cara", avalanche.Order[0].Name == "Cara" ? "Cara" : avalanche.Order[1].Name);
        Assert.True(avalanche.TotalInterest <= snow.TotalInterest);
    }

    [Fact]
    public void Si_la_cuota_no_cubre_los_intereses_la_deuda_no_se_salda()
    {
        var plan = DebtPayoffCalculator.Simulate([Debt("Usura", 10_000m, 60m, 100m)], DebtStrategy.Minimum, 0m);

        Assert.False(plan.PaidOff);
        Assert.True(plan.Months < DebtPayoffCalculator.MaxMonths);   // se detiene cuando la deuda se dispara
        Assert.True(plan.TotalInterest > 0);
        Assert.Equal(0, plan.Order[0].PaidOffMonth);
    }

    [Fact]
    public void Un_extra_negativo_se_ignora_y_sin_deudas_no_hay_nada_que_simular()
    {
        Assert.Equal(0m, DebtPayoffCalculator.Compare(Two, -50m).Extra);

        var none = DebtPayoffCalculator.Simulate([], DebtStrategy.Avalanche, 100m);
        Assert.True(none.PaidOff);
        Assert.Equal(0, none.Months);
    }

    [Fact]
    public void Las_deudas_salen_de_las_cuentas_con_saldo_pendiente_en_esa_moneda()
    {
        static AccountDto Account(string name, AccountKind kind, decimal balance, string currency = "EUR", decimal? payment = null, decimal? rate = null, bool active = true) =>
            new(AccountId.New(), name, kind, kind.GroupOf(), currency, balance, active, null, null, null, null, payment, null, rate);

        var debts = DebtPayoffCalculator.FromAccounts(
        [
            Account("Visa", AccountKind.CreditCard, -2000m, rate: 30m),             // sin cuota: se estima (3 % = 60)
            Account("Pequeña", AccountKind.CreditCard, -400m),                     // 3 % = 12 → mínimo 25
            Account("Coche", AccountKind.Loan, -9000m, payment: 300m, rate: 8m),
            Account("Saldada", AccountKind.Loan, 0m, payment: 100m),               // sin saldo pendiente
            Account("En dólares", AccountKind.Loan, -500m, "USD", 50m),
            Account("Cerrada", AccountKind.Loan, -700m, payment: 70m, active: false),
            Account("Nómina", AccountKind.Checking, 1500m),
        ], "EUR");

        Assert.Equal(["Coche", "Pequeña", "Visa"], debts.Select(d => d.Name).ToArray());
        var visa = debts.Single(d => d.Name == "Visa");
        Assert.Equal((2000m, 60m, true, true, 30m), (visa.Balance, visa.MinPayment, visa.MinEstimated, visa.RateKnown, visa.AnnualRate));
        Assert.Equal(25m, debts.Single(d => d.Name == "Pequeña").MinPayment);
        Assert.False(debts.Single(d => d.Name == "Pequeña").RateKnown);
        var car = debts.Single(d => d.Name == "Coche");
        Assert.Equal((300m, false), (car.MinPayment, car.MinEstimated));
    }

    // ---- Asesor con IA ----

    private sealed class FakeAi : IAiClient
    {
        public AiRequest? Last { get; private set; }
        public AiReply Reply { get; set; } = AiReply.Ok("  Prioriza la tarjeta.  ");
        public Task<AiReply> CompleteAsync(AiRequest request, CancellationToken ct = default) { Last = request; return Task.FromResult(Reply); }
        public Task<AiReply> CompleteWithToolsAsync(AiRequest request, IReadOnlyList<AiTool> tools, Func<AiToolCall, CancellationToken, Task<string>> run, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AiModels> ListModelsAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Store(AiConfig config) : IAiSettingsStore
    {
        public Task<AiStored> LoadAsync(CancellationToken ct = default) => Task.FromResult(new AiStored(config, null));
        public Task SaveAsync(AiStored value, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static (IDebtAdvisor Advisor, FakeAi Ai) Advisor(bool chat)
    {
        var ai = new FakeAi();
        var services = new ServiceCollection().AddApplication();
        services.AddSingleton<IAiClient>(ai);
        services.AddSingleton<IAiSettingsStore>(new Store(new AiConfig(true, AiProvider.Compatible, "m", "http://127.0.0.1:1", false, chat)));
        return (services.BuildServiceProvider().CreateScope().ServiceProvider.GetRequiredService<IDebtAdvisor>(), ai);
    }

    [Fact]
    public async Task La_ia_valora_las_estrategias_sin_recibir_nombres_de_cuentas()
    {
        var (advisor, ai) = Advisor(chat: true);
        var comparison = DebtPayoffCalculator.Compare(Two, 100m);

        var advice = await advisor.AdviseAsync(comparison, "EUR");

        Assert.True(advice.Succeeded);
        Assert.Equal("Prioriza la tarjeta.", advice.Text);
        var prompt = ai.Last!.User;
        Assert.DoesNotContain("Tarjeta", prompt);
        Assert.DoesNotContain("Coche", prompt);
        Assert.Contains("Deuda 1", prompt);
        Assert.Contains("Deuda 2", prompt);
        Assert.Contains("24 % anual", prompt);
        Assert.Contains("Avalancha", prompt);
        Assert.Contains("DINERO EXTRA AL MES para acelerar: 100", prompt);
    }

    [Fact]
    public async Task El_prompt_avisa_de_cuotas_estimadas_tasas_desconocidas_y_deudas_que_no_se_saldan()
    {
        var debts = new[] { new DebtInput("X", AccountKind.CreditCard, 10_000m, 0m, 25m, true, false), Debt("Usura", 10_000m, 60m, 100m) };
        var prompt = DebtPrompt.Build(DebtPayoffCalculator.Compare(debts, 0m), "EUR");

        Assert.Contains("(estimada)", prompt);
        Assert.Contains("tasa desconocida", prompt);
        Assert.Contains("NO se salda", prompt);
    }

    [Fact]
    public async Task La_ia_desactivada_sin_deudas_o_con_error_devuelve_un_motivo()
    {
        var comparison = DebtPayoffCalculator.Compare(Two, 0m);

        var (off, _) = Advisor(chat: false);
        Assert.Contains("desactivada", (await off.AdviseAsync(comparison, "EUR")).Error);

        var (on, ai) = Advisor(chat: true);
        Assert.Contains("No hay deudas", (await on.AdviseAsync(DebtPayoffCalculator.Compare([], 0m), "EUR")).Error);

        ai.Reply = AiReply.Fail("Sin conexión.");
        Assert.Equal("Sin conexión.", (await on.AdviseAsync(comparison, "EUR")).Error);

        ai.Reply = AiReply.Ok("   ");
        Assert.Equal("La IA no respondió.", (await on.AdviseAsync(comparison, "EUR")).Error);
    }
}
