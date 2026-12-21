using Contabot.Application.Planning;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;

namespace Contabot.Tests.Domain;

public class HealthTests
{
    private static HealthInputs Inputs(
        decimal income = 3000m, decimal expenses = 2400m, decimal liquid = 14_400m, decimal debt = 0m, decimal payments = 0m,
        decimal netWorth = 500m, int budgets = 0, int over = 0) =>
        new("EUR", income, expenses, liquid, debt, payments, netWorth, budgets, over);

    private static HealthFactor Factor(HealthReport r, string key) => r.Factors.Single(f => f.Key == key);

    [Fact]
    public void Ahorrar_el_veinte_por_ciento_y_tener_seis_meses_es_nota_maxima_en_esos_aspectos()
    {
        var report = FinancialHealthCalculator.Compute(Inputs());

        Assert.Equal(100, Factor(report, "savings").Score);      // (3000-2400)/3000 = 20 %
        Assert.Equal(100, Factor(report, "emergency").Score);    // 14.400 / 2.400 = 6 meses
        Assert.Equal(100, Factor(report, "debt").Score);         // sin deudas
        Assert.Equal(100, Factor(report, "networth").Score);
        Assert.Equal(100, report.Score);
        Assert.Equal(HealthLevel.Excellent, report.Level);
        Assert.Equal(0.2m, Factor(report, "savings").Value);
        Assert.Equal(6m, Factor(report, "emergency").Value);
    }

    [Fact]
    public void Gastar_mas_de_lo_que_entra_no_ahorra_nada_y_sin_colchon_es_fragil()
    {
        var report = FinancialHealthCalculator.Compute(Inputs(income: 2000m, expenses: 2500m, liquid: 100m, netWorth: -300m));

        Assert.Equal(0, Factor(report, "savings").Score);
        Assert.InRange(Factor(report, "emergency").Score, 0, 5);
        Assert.Equal(20, Factor(report, "networth").Score);
        Assert.Equal(HealthLevel.Fragile, report.Level);
        Assert.All(report.Factors.Where(f => f.Score < 100), f => Assert.NotNull(f.Tip));
    }

    [Theory]
    [InlineData(0.05, 100)]   // 5 % del ingreso: por debajo del 10 % bueno
    [InlineData(0.10, 100)]
    [InlineData(0.25, 50)]
    [InlineData(0.40, 0)]
    [InlineData(0.80, 0)]
    public void La_carga_de_deuda_baja_la_nota_entre_el_diez_y_el_cuarenta_por_ciento(double burden, int expected)
    {
        var income = 4000m;
        var report = FinancialHealthCalculator.Compute(Inputs(income: income, debt: 20_000m, payments: income * (decimal)burden));

        Assert.Equal(expected, Factor(report, "debt").Score);
    }

    [Fact]
    public void Los_presupuestos_puntuan_por_los_que_no_se_pasan_y_sin_presupuestos_no_cuentan()
    {
        Assert.Equal(75, Factor(FinancialHealthCalculator.Compute(Inputs(budgets: 4, over: 1)), "budgets").Score);
        Assert.DoesNotContain(FinancialHealthCalculator.Compute(Inputs()).Factors, f => f.Key == "budgets");
    }

    [Fact]
    public void Un_aspecto_sin_datos_no_cuenta_y_los_pesos_se_reparten()
    {
        // Sin ingresos no hay tasa de ahorro ni carga de deuda sobre el ingreso: solo cuentan los demás aspectos.
        var report = FinancialHealthCalculator.Compute(Inputs(income: 0m, expenses: 500m, liquid: 3000m, netWorth: 100m));
        Assert.Equal(["emergency", "debt", "networth"], report.Factors.Select(f => f.Key).ToArray());
        Assert.Equal(100, report.Score);

        // Con deuda pero sin ingreso no se puede medir la carga.
        var indebted = FinancialHealthCalculator.Compute(Inputs(income: 0m, expenses: 500m, liquid: 3000m, debt: 900m, netWorth: 100m));
        Assert.DoesNotContain(indebted.Factors, f => f.Key == "debt");

        // Sin actividad no hay nota, tenga o no deudas.
        var nothing = FinancialHealthCalculator.Compute(Inputs(income: 0m, expenses: 0m, liquid: 0m, debt: 500m, netWorth: 0m));
        Assert.False(nothing.HasData);
        Assert.Null(nothing.Level);
        Assert.Empty(nothing.Factors);
    }

    [Theory]
    [InlineData(100, HealthLevel.Excellent)]
    [InlineData(80, HealthLevel.Excellent)]
    [InlineData(79, HealthLevel.Good)]
    [InlineData(60, HealthLevel.Good)]
    [InlineData(59, HealthLevel.Improvable)]
    [InlineData(40, HealthLevel.Improvable)]
    [InlineData(39, HealthLevel.Fragile)]
    [InlineData(0, HealthLevel.Fragile)]
    public void Los_niveles_se_separan_en_20_40_y_60_puntos(int score, HealthLevel expected) =>
        Assert.Equal(expected, FinancialHealthCalculator.LevelOf(score));

    [Fact]
    public void El_dinero_liquido_y_las_deudas_salen_de_las_cuentas_de_la_moneda()
    {
        static AccountDto A(AccountKind kind, decimal balance, string currency = "EUR", decimal? payment = null, bool active = true) =>
            new(AccountId.New(), kind.ToString(), kind, kind.GroupOf(), currency, balance, active, null, null, null, null, payment, null, 5m);

        var (liquid, debt, payments) = FinancialHealthCalculator.FromAccounts(
        [
            A(AccountKind.Checking, 1000m), A(AccountKind.Savings, 500m), A(AccountKind.Cash, 50m),
            A(AccountKind.Checking, -200m),                         // en descubierto: no suma como líquido
            A(AccountKind.Investment, 9000m),                       // no es líquido
            A(AccountKind.Savings, 700m, "USD"),                    // otra moneda
            A(AccountKind.Checking, 300m, active: false),          // cerrada
            A(AccountKind.Loan, -4000m, payment: 200m),
            A(AccountKind.CreditCard, -1000m),                      // cuota estimada: 3 % = 30
        ], "EUR");

        Assert.Equal(1550m, liquid);
        Assert.Equal(5000m, debt);
        Assert.Equal(230m, payments);
    }
}
