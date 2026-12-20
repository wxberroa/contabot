using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Transactions;

namespace Contabot.Tests.Stats;

public sealed class StatsTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private static readonly AccountId Bank = AccountId.New();
    private static readonly AccountId Card = AccountId.New();
    private static readonly AccountId Shop = AccountId.New();
    private static readonly AccountId Boss = AccountId.New();

    private static readonly StatAccount[] Accounts =
    [
        new(Bank, 1000m, new DateOnly(2026, 8, 1)),
        new(Card, -200m, new DateOnly(2026, 8, 1)), // deuda: ya viene en negativo
    ];

    private static StatTransaction Spend(string date, decimal amount, string payee = "Super", string category = "Comida", AccountId? from = null) =>
        new(DateOnly.Parse(date), amount, TransactionType.Expense, from ?? Bank, Shop, payee, category);

    private static StatTransaction Earn(string date, decimal amount) =>
        new(DateOnly.Parse(date), amount, TransactionType.Income, Boss, Bank, "Nómina", "Nómina");

    private static StatsReport Run(IReadOnlyList<StatTransaction> tx, int months = 3, decimal? threshold = null) =>
        StatsCalculator.Build(new StatsRequest(Today, months, null, threshold), "EUR", ["EUR"], tx, Accounts);

    [Fact]
    public void Sin_movimientos_el_informe_esta_vacio_pero_calcula_el_patrimonio()
    {
        var report = Run([]);
        Assert.False(report.HasData);
        Assert.Equal(800m, report.NetWorth); // 1000 − 200 de la tarjeta
    }

    [Fact]
    public void Las_medias_usan_solo_meses_completos_y_el_mes_en_curso_se_marca()
    {
        var report = Run([
            Earn("2026-09-28", 2000m), Spend("2026-09-10", 1000m),
            Earn("2026-10-28", 2000m), Spend("2026-10-10", 1200m),
            Earn("2026-11-28", 2000m), Spend("2026-11-10", 800m),
            Spend("2026-12-05", 50m), // mes a medias: no debe bajar la media
        ]);

        Assert.Equal(4, report.Series.Count);
        Assert.True(report.Series[^1].InProgress);
        Assert.Equal(1000m, report.AvgExpenses);
        Assert.Equal(2000m, report.AvgIncome);
        Assert.Equal(0.5m, report.SavingsRate);
        Assert.False(report.Provisional);
    }

    [Fact]
    public void Las_transferencias_no_son_ingreso_ni_gasto()
    {
        var report = Run([
            Earn("2026-11-02", 1000m), Spend("2026-11-03", 100m),
            new(new DateOnly(2026, 11, 20), 300m, TransactionType.Transfer, Bank, Card, "Tarjeta", "Pago"),
        ]);

        Assert.Equal(100m, report.AvgExpenses);
        Assert.Equal(1000m, report.AvgIncome);
        // Pagar la tarjeta mueve dinero entre cuentas propias: el patrimonio no cambia por eso.
        Assert.Equal(800m + 1000m - 100m, report.NetWorth);
    }

    [Fact]
    public void Con_solo_el_mes_en_curso_las_medias_son_provisionales()
    {
        var report = Run([Earn("2026-12-01", 1500m), Spend("2026-12-03", 300m)]);
        Assert.True(report.Provisional);
        Assert.Equal(300m, report.AvgExpenses);
        Assert.Null(report.ExpensesChangePercent); // sin periodo anterior no hay cambio que comparar
    }

    [Fact]
    public void El_cambio_se_compara_con_el_periodo_anterior_de_igual_duracion()
    {
        var report = Run([
            Spend("2026-07-10", 100m), Spend("2026-08-10", 100m), Spend("2026-09-10", 100m),   // anterior: 100/mes
            Spend("2026-09-12", 100m), Spend("2026-10-10", 200m), Spend("2026-11-10", 200m),    // actual: ~167/mes
            Spend("2026-10-15", 50m, "Cine", "Ocio"),
        ], months: 3);

        var food = report.Categories.Single(c => c.Name == "Comida");
        Assert.NotNull(food.ChangePercent);
        Assert.True(food.ChangePercent > 0);
        Assert.Equal(1m, report.Categories.Sum(c => c.Share), 3);
    }

    [Fact]
    public void Los_microgastos_se_agrupan_por_comercio_y_proyectan_el_ano()
    {
        var tx = new List<StatTransaction> { Earn("2026-11-01", 3000m), Spend("2026-11-02", 900m, "Alquiler", "Vivienda") };
        for (var i = 1; i <= 20; i++) tx.Add(Spend($"2026-11-{i:00}", 3m, "Cafetería", "Ocio"));
        tx.Add(Spend("2026-11-05", 4m, "Kiosco", "Ocio")); // una sola vez: cuenta en el total pero no es un hábito

        var report = Run(tx, threshold: 5m);
        var micro = report.Micro;

        Assert.False(micro.ThresholdIsAuto);
        Assert.Equal(21, micro.Count);
        Assert.Equal(64m, micro.Total);
        var cafe = Assert.Single(micro.Payees);
        Assert.Equal(("Cafetería", 20, 60m), (cafe.Name, cafe.Count, cafe.Total));
        Assert.True(micro.AnnualProjection > 64m * 6); // ritmo de ~64 por 30 días → ~780 al año
        Assert.Equal(22, micro.ExpenseCount);
        Assert.Equal(7, micro.Weekdays.Count);
        Assert.Equal(21, micro.Weekdays.Sum(w => w.Count));
    }

    [Fact]
    public void El_umbral_automatico_se_adapta_a_la_moneda()
    {
        Assert.Equal(20m, StatsCalculator.AutoThreshold(1500m));
        Assert.Equal(50_000m, StatsCalculator.AutoThreshold(3_000_000m));
        Assert.Equal(5m, StatsCalculator.AutoThreshold(0m));
    }

    [Fact]
    public void Las_lecturas_avisan_si_se_gasta_mas_de_lo_que_se_ingresa()
    {
        var report = Run([Earn("2026-11-01", 1000m), Spend("2026-11-02", 1400m)]);
        var insights = StatsInsights.Build(report, m => m.ToString("0"));

        var first = insights[0];
        Assert.Equal(InsightKind.Watch, first.Kind);
        Assert.Contains("más de lo que ingresas", first.Title);
        Assert.Contains("400", first.Detail);
    }

    [Fact]
    public void Las_lecturas_cubren_ahorro_concentracion_y_microgastos()
    {
        string Money(decimal m) => m.ToString("0");

        // Ahorro alto: se felicita.
        var good = StatsInsights.Build(Run([Earn("2026-11-01", 3000m), Spend("2026-11-02", 900m, "Alquiler", "Vivienda")]), Money);
        Assert.Equal(InsightKind.Good, good[0].Kind);

        // Ahorro bajo pero positivo: informa de cuánto falta para el 20 %.
        var low = StatsInsights.Build(Run([Earn("2026-11-01", 1000m), Spend("2026-11-02", 900m, "Alquiler", "Vivienda")]), Money);
        Assert.Equal(InsightKind.Info, low[0].Kind);

        // Sin ingresos: pide registrarlos; una categoría domina y los microgastos pesan.
        var tx = new List<StatTransaction> { Spend("2026-11-02", 900m, "Alquiler", "Vivienda") };
        for (var i = 1; i <= 20; i++) tx.Add(Spend($"2026-11-{i:00}", 3m, "Cafetería", "Ocio"));
        var none = StatsInsights.Build(Run(tx, threshold: 5m), Money);
        Assert.Contains(none, x => x.Title.Contains("ingresos"));
        Assert.Contains(none, x => x.Title.Contains("Vivienda"));
        Assert.Contains(none, x => x.Title.Contains("microgastos"));
        Assert.Contains(none, x => x.Title.Contains("Cafetería"));

        // En inglés los mismos textos salen traducidos.
        var (c, u) = (System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CultureInfo.CurrentUICulture);
        var previous = Contabot.Application.Abstractions.Tr.Provider;
        Contabot.Application.Abstractions.Tr.Provider = Contabot.Web.Services.Loc.OfF;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            var en = StatsInsights.Build(Run(tx, threshold: 5m), Money);
            Assert.Contains(en, x => x.Title.Contains("small expenses"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = c; System.Globalization.CultureInfo.CurrentUICulture = u;
            Contabot.Application.Abstractions.Tr.Provider = previous;
        }
    }

    private static StatsReport RunDays(IReadOnlyList<StatTransaction> tx, int days) =>
        StatsCalculator.Build(new StatsRequest(Today, Days: days), "EUR", ["EUR"], tx, Accounts);

    [Fact]
    public void Por_dias_se_suma_el_periodo_y_se_compara_con_los_dias_anteriores()
    {
        var report = RunDays([
            Earn("2026-12-10", 1000m),                       // dentro de los últimos 7 días (6–12 dic)
            Spend("2026-12-12", 100m),                       // hoy
            Spend("2026-12-02", 40m),                        // fuera: es de los 7 días anteriores (29 nov–5 dic)
            Spend("2026-12-01", 60m),
        ], 7);

        Assert.Equal(7, report.Days);
        Assert.Equal(7, report.Series.Count);
        Assert.Equal(new DateOnly(2026, 12, 6), report.Series[0].Month);
        Assert.True(report.Series[^1].InProgress);
        Assert.Equal(1000m, report.AvgIncome);              // total del periodo, no media
        Assert.Equal(100m, report.AvgExpenses);
        Assert.False(report.Provisional);
        Assert.Equal(0.9m, report.SavingsRate);
        Assert.Equal(100m, report.Categories.Single().AveragePerMonth);
        Assert.Equal(7, report.Categories.Single().Monthly.Count);
    }

    [Fact]
    public void Por_dias_sin_historial_previo_no_hay_cambio_porcentual()
    {
        var report = RunDays([Spend("2026-12-10", 50m)], 7);
        Assert.Null(report.ExpensesChangePercent);
    }

    [Fact]
    public void Por_dias_el_cambio_compara_con_el_mismo_numero_de_dias_anteriores()
    {
        var report = RunDays([Spend("2026-12-02", 50m), Spend("2026-12-11", 100m)], 7); // anterior: 29 nov–5 dic
        Assert.Equal(1m, report.ExpensesChangePercent); // 50 → 100
    }

    [Fact]
    public void Por_dias_las_lecturas_hablan_del_periodo()
    {
        var report = RunDays([Earn("2026-12-10", 1000m), Spend("2026-12-11", 100m)], 15);
        var insights = StatsInsights.Build(report, v => v.ToString("0"));
        Assert.Contains(insights, i => i.Detail.Contains("15"));
    }

    [Fact]
    public void Lo_que_va_de_mes_se_compara_con_el_mismo_tramo_del_mes_anterior()
    {
        // Hoy es 12 dic: periodo 1–12 dic; comparación 1–12 nov (el 20 nov queda fuera).
        var report = StatsCalculator.Build(new StatsRequest(Today, Days: 12, MonthToDate: true), "EUR", ["EUR"],
            [Spend("2026-11-05", 50m), Spend("2026-11-20", 500m), Spend("2026-12-03", 100m)], Accounts);

        Assert.True(report.MonthToDate);
        Assert.Equal(new DateOnly(2026, 12, 1), report.Series[0].Month);
        Assert.Equal(100m, report.AvgExpenses);
        Assert.Equal(1m, report.ExpensesChangePercent); // 50 → 100
    }

    private static List<StatTransaction> RisingAndFalling()
    {
        var tx = new List<StatTransaction>
        {
            Earn("2026-12-10", 1000m),
            // Periodo (6–12 dic): Comida sube, Ocio baja; hay microgastos de café.
            Spend("2026-12-08", 400m, "Super", "Comida"), Spend("2026-12-09", 50m, "Cine", "Ocio"),
            // Periodo anterior (29 nov–5 dic).
            Spend("2026-12-01", 100m, "Super", "Comida"), Spend("2026-12-02", 300m, "Cine", "Ocio"),
        };
        for (var d = 6; d <= 12; d++) tx.Add(Spend($"2026-12-{d:00}", 3m, "Café", "Cafetería"));
        return tx;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Por_dias_las_lecturas_senalan_lo_que_sube_lo_que_baja_y_los_microgastos(bool monthToDate)
    {
        var report = StatsCalculator.Build(new StatsRequest(Today, Days: 7, MicroThreshold: 5m, MonthToDate: monthToDate), "EUR", ["EUR"], RisingAndFalling(), Accounts);

        var insights = StatsInsights.Build(report, m => m.ToString("0"));

        Assert.Contains(insights, x => x.Title.Contains("Comida") && x.Title.Contains("subido"));
        Assert.Contains(insights, x => x.Title.Contains("Ocio") && x.Title.Contains("bajado"));
        Assert.Contains(insights, x => x.Kind == InsightKind.Good);
    }

    [Fact]
    public void Por_dias_los_microgastos_pesan_en_las_lecturas()
    {
        var tx = new List<StatTransaction> { Earn("2026-12-10", 1000m), Spend("2026-12-08", 100m, "Super", "Comida") };
        for (var d = 6; d <= 12; d++) tx.Add(Spend($"2026-12-{d:00}", 3m, "Café", "Cafetería"));

        var micro = StatsInsights.Build(StatsCalculator.Build(new StatsRequest(Today, Days: 7, MicroThreshold: 5m), "EUR", ["EUR"], tx, Accounts), m => m.ToString("0"));

        Assert.Contains(micro, x => x.Title.Contains("microgastos"));
    }

    [Fact]
    public void Por_dias_se_avisa_si_se_gasta_mas_de_lo_que_se_ingresa_y_si_no_hay_ingresos()
    {
        string Money(decimal m) => m.ToString("0");
        var over = StatsInsights.Build(RunDays([Earn("2026-12-10", 100m), Spend("2026-12-11", 400m)], 7), Money);
        Assert.Equal(InsightKind.Watch, over[0].Kind);
        Assert.Contains("más de lo que ingresas", over[0].Title);

        var noIncome = StatsInsights.Build(RunDays([Spend("2026-12-11", 400m)], 7), Money);
        Assert.Contains(noIncome, x => x.Title.Contains("ingresos"));
        Assert.Contains(noIncome, x => x.Title.Contains("Comida"));                // concentra todo el gasto
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Las_categorias_de_la_cola_se_agrupan_en_otras_por_meses_y_por_dias(bool byDays)
    {
        var tx = new List<StatTransaction> { Earn("2026-12-10", 5000m) };
        for (var i = 1; i <= 11; i++) tx.Add(Spend("2026-12-09", i * 10m, "Tienda", $"Cat{i:00}"));

        var report = byDays ? RunDays(tx, 7) : Run(tx);

        Assert.Equal(StatsCalculator.MaxCategories + 1, report.Categories.Count);
        var other = report.Categories[^1];
        Assert.Equal("Otras", other.Name);
        Assert.Equal(10m + 20m + 30m, other.AveragePerMonth);
    }
}
