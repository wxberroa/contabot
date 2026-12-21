using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Planning;

/// <summary>Un tramo del año (un mes, un trimestre o el año entero) con lo previsto y lo real.</summary>
public sealed record PlanPeriod(
    DateOnly Start, int Months, decimal PlannedIncome, decimal ActualIncome, decimal PlannedExpense, decimal ActualExpense)
{
    public decimal PlannedSavings => PlannedIncome - PlannedExpense;
    public decimal ActualSavings => ActualIncome - ActualExpense;

    public static PlanPeriod Sum(IEnumerable<PlanPeriod> parts)
    {
        var list = parts.ToList();
        return new PlanPeriod(list[0].Start, list.Sum(p => p.Months),
            list.Sum(p => p.PlannedIncome), list.Sum(p => p.ActualIncome),
            list.Sum(p => p.PlannedExpense), list.Sum(p => p.ActualExpense));
    }
}

/// <summary>Una categoría de gasto con lo previsto y lo real del año; <see cref="CategoryId"/> nulo es «sin categoría».</summary>
public sealed record PlanCategoryRow(CategoryId? CategoryId, string Name, string? Color, decimal Planned, decimal Actual)
{
    public decimal Difference => Planned - Actual;
}

/// <summary>Plan de un año en una moneda: 12 meses, con vistas por trimestre y del año completo.</summary>
public sealed record YearPlan(int Year, string Currency, IReadOnlyList<PlanPeriod> Months, IReadOnlyList<PlanCategoryRow> Categories)
{
    public IReadOnlyList<PlanPeriod> Quarters() => [.. Months.Chunk(3).Select(PlanPeriod.Sum)];
    public PlanPeriod Total => PlanPeriod.Sum(Months);
}

/// <summary>Un presupuesto tal como entra al plan: su límite depende del mes.</summary>
public sealed record PlanBudget(CategoryId CategoryId, Func<DateOnly, decimal> LimitFor);

/// <summary>Un movimiento recurrente tal como entra al plan.</summary>
public sealed record PlanRecurring(TransactionType Type, decimal Amount, CategoryId? CategoryId, Frequency Frequency, DateOnly Anchor, DateOnly? EndDate);

public sealed record PlanCategory(CategoryId Id, string Name, string? Color);

/// <summary>
/// Calcula el plan de un año. Lo previsto de gasto es lo presupuestado por categoría más los recurrentes de las categorías
/// sin presupuesto (para no contar dos veces un alquiler que ya está dentro de su presupuesto); lo previsto de ingreso son los
/// recurrentes de ingreso. Lo real sale de los movimientos. Las transferencias no cuentan.
/// </summary>
public static class YearPlanCalculator
{
    public const string NoCategory = "Sin categoría";

    public static YearPlan Build(
        int year, string currency,
        IReadOnlyList<PlanCategory> categories,
        IReadOnlyList<PlanBudget> budgets,
        IReadOnlyList<PlanRecurring> recurring,
        IReadOnlyDictionary<int, decimal> actualIncomeByMonth,
        IReadOnlyDictionary<(CategoryId? Category, int Month), decimal> actualExpenseByCategoryMonth)
    {
        var budgeted = budgets.Select(b => b.CategoryId).ToHashSet();
        // Guid.Empty = sin categoría.
        var plannedByCategory = new Dictionary<Guid, decimal>();
        var actualByCategory = new Dictionary<Guid, decimal>();
        var months = new List<PlanPeriod>(12);

        for (var m = 1; m <= 12; m++)
        {
            var first = new DateOnly(year, m, 1);
            var last = first.AddMonths(1).AddDays(-1);

            var plannedExpense = 0m;
            foreach (var b in budgets)
            {
                var limit = b.LimitFor(first);
                plannedExpense += limit;
                plannedByCategory[b.CategoryId.Value] = plannedByCategory.GetValueOrDefault(b.CategoryId.Value) + limit;
            }

            var (plannedIncome, recurringExpense) = PlanRecurringFor(recurring, budgeted, first, last, plannedByCategory);
            plannedExpense += recurringExpense;
            var actualExpense = ActualExpenseFor(actualExpenseByCategoryMonth, m, actualByCategory);

            months.Add(new PlanPeriod(first, 1, plannedIncome, actualIncomeByMonth.GetValueOrDefault(m), plannedExpense, actualExpense));
        }

        var rows = plannedByCategory.Keys.Concat(actualByCategory.Keys).Distinct()
            .Select(id =>
            {
                var info = id == Guid.Empty ? null : categories.FirstOrDefault(x => x.Id.Value == id);
                return new PlanCategoryRow(info?.Id, info?.Name ?? NoCategory, info?.Color,
                    plannedByCategory.GetValueOrDefault(id), actualByCategory.GetValueOrDefault(id));
            })
            .OrderByDescending(r => Math.Max(r.Planned, r.Actual))
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new YearPlan(year, currency, months, rows);
    }

    /// <summary>Ingreso previsto del mes y gasto previsto de los recurrentes sin presupuesto (suma además por categoría).</summary>
    private static (decimal Income, decimal Expense) PlanRecurringFor(
        IReadOnlyList<PlanRecurring> recurring, HashSet<CategoryId> budgeted, DateOnly first, DateOnly last,
        Dictionary<Guid, decimal> plannedByCategory)
    {
        var income = 0m;
        var expense = 0m;
        foreach (var r in recurring)
        {
            var count = Occurrences(r, first, last);
            if (count == 0) continue;
            var amount = count * r.Amount;
            if (r.Type == TransactionType.Income) income += amount;
            else if (r.Type == TransactionType.Expense && (r.CategoryId is null || !budgeted.Contains(r.CategoryId.Value)))
            {
                expense += amount;
                var key = r.CategoryId?.Value ?? Guid.Empty;
                plannedByCategory[key] = plannedByCategory.GetValueOrDefault(key) + amount;
            }
        }

        return (income, expense);
    }

    /// <summary>Gasto real del mes (suma además por categoría).</summary>
    private static decimal ActualExpenseFor(
        IReadOnlyDictionary<(CategoryId? Category, int Month), decimal> actual, int month, Dictionary<Guid, decimal> actualByCategory)
    {
        var total = 0m;
        foreach (var ((category, m), amount) in actual)
        {
            if (m != month) continue;
            total += amount;
            var key = category?.Value ?? Guid.Empty;
            actualByCategory[key] = actualByCategory.GetValueOrDefault(key) + amount;
        }

        return total;
    }

    private static int Occurrences(PlanRecurring r, DateOnly from, DateOnly to)
    {
        var end = r.EndDate is { } e && e < to ? e : to;
        return end < from ? 0 : Recurrence.Occurrences(r.Frequency, r.Anchor, from, end).Count();
    }
}
