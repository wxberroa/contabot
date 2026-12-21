using Contabot.Application.Planning;
using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Tests.YearPlans;

public class YearPlanTests
{
    private static readonly CategoryId Food = CategoryId.New();
    private static readonly CategoryId Rent = CategoryId.New();
    private static readonly CategoryId Fun = CategoryId.New();
    private static readonly PlanCategory[] Categories =
        [new(Food, "Comida", "#10b981"), new(Rent, "Alquiler", null), new(Fun, "Ocio", null)];

    private static YearPlan Build(
        PlanBudget[]? budgets = null, PlanRecurring[]? recurring = null,
        Dictionary<int, decimal>? income = null, Dictionary<(CategoryId?, int), decimal>? expenses = null) =>
        YearPlanCalculator.Build(2026, "EUR", Categories, budgets ?? [], recurring ?? [], income ?? [], expenses ?? []);

    [Fact]
    public void Sin_datos_son_doce_meses_a_cero()
    {
        var plan = Build();

        Assert.Equal(12, plan.Months.Count);
        Assert.All(plan.Months, m => Assert.Equal(0m, m.PlannedExpense + m.ActualExpense + m.PlannedIncome + m.ActualIncome));
        Assert.Empty(plan.Categories);
        Assert.Equal(new DateOnly(2026, 1, 1), plan.Months[0].Start);
        Assert.Equal(new DateOnly(2026, 12, 1), plan.Months[11].Start);
    }

    [Fact]
    public void El_gasto_previsto_usa_el_limite_de_cada_mes_y_suma_los_recurrentes_sin_presupuesto()
    {
        var plan = Build(
            budgets: [new PlanBudget(Food, m => m.Month == 12 ? 300m : 200m)],
            recurring:
            [
                new PlanRecurring(TransactionType.Expense, 800m, Rent, Frequency.Monthly, new DateOnly(2026, 1, 5), null),   // sin presupuesto: suma
                new PlanRecurring(TransactionType.Expense, 50m, Food, Frequency.Monthly, new DateOnly(2026, 1, 9), null),    // ya está en su presupuesto: no suma
            ]);

        Assert.Equal(1000m, plan.Months[0].PlannedExpense);   // 200 + 800
        Assert.Equal(1100m, plan.Months[11].PlannedExpense);  // 300 + 800
        Assert.Equal(12 * 800m + 11 * 200m + 300m, plan.Total.PlannedExpense);

        var food = plan.Categories.Single(c => c.Name == "Comida");
        Assert.Equal(11 * 200m + 300m, food.Planned);
        Assert.Equal(12 * 800m, plan.Categories.Single(c => c.Name == "Alquiler").Planned);
    }

    [Fact]
    public void Los_recurrentes_de_ingreso_respetan_la_frecuencia_y_la_fecha_final()
    {
        var plan = Build(recurring:
        [
            new PlanRecurring(TransactionType.Income, 2000m, null, Frequency.Monthly, new DateOnly(2026, 3, 25), new DateOnly(2026, 8, 31)),
            new PlanRecurring(TransactionType.Income, 1200m, null, Frequency.Yearly, new DateOnly(2026, 6, 30), null),
            new PlanRecurring(TransactionType.Transfer, 999m, null, Frequency.Monthly, new DateOnly(2026, 1, 1), null),   // las transferencias no cuentan
        ]);

        Assert.Equal(0m, plan.Months[1].PlannedIncome);                // febrero: aún no empieza
        Assert.Equal(2000m, plan.Months[2].PlannedIncome);             // marzo
        Assert.Equal(3200m, plan.Months[5].PlannedIncome);             // junio: sueldo + pago anual
        Assert.Equal(0m, plan.Months[8].PlannedIncome);                // septiembre: ya terminó
        Assert.Equal(6 * 2000m + 1200m, plan.Total.PlannedIncome);
        Assert.Equal(0m, plan.Total.PlannedExpense);
    }

    [Fact]
    public void Un_recurrente_que_termina_antes_de_empezar_el_mes_no_cuenta()
    {
        var plan = Build(recurring: [new PlanRecurring(TransactionType.Income, 10m, null, Frequency.Weekly, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 15))]);

        Assert.Equal(3 * 10m, plan.Months[0].PlannedIncome);   // 1, 8 y 15 de enero
        Assert.Equal(0m, plan.Months[1].PlannedIncome);
    }

    [Fact]
    public void Lo_real_sale_de_los_movimientos_y_agrupa_por_categoria_con_sin_categoria()
    {
        var plan = Build(
            budgets: [new PlanBudget(Food, _ => 100m)],
            income: new() { [1] = 2500m, [2] = 2600m },
            expenses: new()
            {
                [(Food, 1)] = 80m, [(Food, 2)] = 130m,
                [(Fun, 2)] = 40m, [(null, 2)] = 15m,
            });

        Assert.Equal(5100m, plan.Total.ActualIncome);
        Assert.Equal(265m, plan.Total.ActualExpense);
        Assert.Equal(5100m - 265m, plan.Total.ActualSavings);
        Assert.Equal(-1200m, plan.Total.PlannedSavings);
        Assert.Equal(185m, plan.Months[1].ActualExpense);

        Assert.Equal(["Comida", "Ocio", "Sin categoría"], plan.Categories.Select(c => c.Name).ToArray());   // ordenadas por importe
        var food = plan.Categories[0];
        Assert.Equal((1200m, 210m, 990m), (food.Planned, food.Actual, food.Difference));
        Assert.Null(plan.Categories[2].CategoryId);
        Assert.Equal(40m, plan.Categories[1].Actual);
    }

    [Fact]
    public void Los_trimestres_suman_sus_tres_meses()
    {
        var plan = Build(budgets: [new PlanBudget(Food, _ => 100m)], income: new() { [4] = 10m, [5] = 20m, [6] = 30m, [7] = 1m });

        var quarters = plan.Quarters();
        Assert.Equal(4, quarters.Count);
        Assert.All(quarters, q => Assert.Equal(3, q.Months));
        Assert.Equal(new DateOnly(2026, 4, 1), quarters[1].Start);
        Assert.Equal(300m, quarters[1].PlannedExpense);
        Assert.Equal(60m, quarters[1].ActualIncome);
        Assert.Equal(1m, quarters[2].ActualIncome);
        Assert.Equal(12, plan.Total.Months);
        Assert.Equal(-300m, quarters[0].PlannedSavings);
    }
}
