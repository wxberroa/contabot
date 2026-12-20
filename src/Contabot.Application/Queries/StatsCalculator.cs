using Contabot.Domain.Accounts;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Queries;

/// <summary>Un movimiento ya reducido a lo que necesitan las estadísticas (una sola moneda).</summary>
public sealed record StatTransaction(
    DateOnly Date, decimal Amount, TransactionType Type, AccountId Source, AccountId Destination,
    string DestinationName, string Category);

/// <summary>Cuenta propia activa: con su apertura (ya con signo: las deudas en negativo).</summary>
public sealed record StatAccount(AccountId Id, decimal OpeningSigned, DateOnly? OpeningDate);

/// <summary>
/// Cálculo puro de las estadísticas: sin base de datos ni reloj, para poder probarlo con datos inventados.
/// Convenciones: las transferencias no son ingreso ni gasto; el mes en curso se muestra pero no entra en las medias
/// (un mes a medias las falsearía); y los cambios se comparan contra el periodo anterior de igual duración.
/// </summary>
public static class StatsCalculator
{
    public static string Uncategorized => Abstractions.Tr.T("Sin categoría");
    public const int MaxCategories = 8;
    public const int MaxMicroPayees = 8;

    public static StatsReport Build(
        StatsRequest request, string currency, IReadOnlyList<string> currenciesInUse,
        IReadOnlyList<StatTransaction> transactions, IReadOnlyList<StatAccount> accounts)
    {
        if (request.Days is > 0 and var days)
            return BuildDays(request, Math.Min(days, 366), currency, currenciesInUse, transactions, accounts);

        var months = Math.Clamp(request.Months, 1, 24);
        var today = request.Today;
        var currentMonth = new DateOnly(today.Year, today.Month, 1);

        var activity = transactions.Where(t => t.Type != TransactionType.Transfer).ToList();
        if (activity.Count == 0)
            return Empty(currency, currenciesInUse, months, NetWorthAt(today, transactions, accounts));

        // La serie empieza donde hay datos: no se pintan meses vacíos anteriores al primer movimiento.
        var firstMonth = Month(activity.Min(t => t.Date));
        var start = Max(currentMonth.AddMonths(-months), firstMonth);
        var points = new List<DateOnly>();
        for (var m = start; m <= currentMonth; m = m.AddMonths(1)) points.Add(m);

        var series = points.Select(m =>
        {
            var inMonth = activity.Where(t => Month(t.Date) == m).ToList();
            var asOf = m == currentMonth ? today : m.AddMonths(1).AddDays(-1);
            return new MonthStat(m,
                inMonth.Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount),
                inMonth.Where(t => t.Type == TransactionType.Expense).Sum(t => t.Amount),
                NetWorthAt(asOf, transactions, accounts), m == currentMonth);
        }).ToList();

        // Medias: solo meses completos. Si aún no hay ninguno, el mes en curso (provisional).
        var completed = series.Where(s => !s.InProgress).ToList();
        var provisional = completed.Count == 0;
        var basis = provisional ? series : completed;
        var avgIncome = basis.Average(s => s.Income);
        var avgExpenses = basis.Average(s => s.Expenses);

        // Periodo anterior de la misma duración (solo meses con datos disponibles).
        var basisStart = basis[0].Month;
        var prevMonths = Enumerable.Range(1, basis.Count).Select(i => basisStart.AddMonths(-i))
            .Where(m => m >= firstMonth).ToList();
        decimal? incomeChange = null, expensesChange = null;
        if (!provisional && prevMonths.Count > 0)
        {
            var prev = activity.Where(t => prevMonths.Contains(Month(t.Date))).ToList();
            incomeChange = Change(avgIncome, prev.Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount) / prevMonths.Count);
            expensesChange = Change(avgExpenses, prev.Where(t => t.Type == TransactionType.Expense).Sum(t => t.Amount) / prevMonths.Count);
        }

        decimal? savingsRate = avgIncome > 0 ? (avgIncome - avgExpenses) / avgIncome : null;

        var netWorth = series[^1].NetWorth;
        var netWorthChange = netWorth - series[0].NetWorth;

        var categories = Categories(activity, series, basis, prevMonths, provisional);
        var micro = Micro(request, activity, series, today, firstMonth, avgExpenses);

        return new StatsReport(currency, currenciesInUse, months, true, provisional, series, avgIncome, avgExpenses,
            incomeChange, expensesChange, savingsRate, netWorth, netWorthChange, categories, micro);
    }

    // ---- Últimos N días ------------------------------------------------------------------------------------

    /// <summary>
    /// Los últimos <paramref name="days"/> días (hoy incluido) frente a los <paramref name="days"/> anteriores. Aquí no hay medias
    /// mensuales: las cifras son el total del periodo, y la serie y las categorías van día a día.
    /// </summary>
    private static StatsReport BuildDays(
        StatsRequest request, int days, string currency, IReadOnlyList<string> currenciesInUse,
        IReadOnlyList<StatTransaction> transactions, IReadOnlyList<StatAccount> accounts)
    {
        var today = request.Today;
        var activity = transactions.Where(t => t.Type != TransactionType.Transfer).ToList();
        if (activity.Count == 0)
            return Empty(currency, currenciesInUse, request.Months, NetWorthAt(today, transactions, accounts)) with { Days = days };

        var start = today.AddDays(-(days - 1));
        var monthToDate = request.MonthToDate && start.Day == 1;
        // Lo que va de mes se compara con el mismo tramo del mes anterior (mismos días, sin pasarse de su último día).
        var prevStart = monthToDate ? start.AddMonths(-1) : start.AddDays(-days);
        var prevEnd = monthToDate ? Min(prevStart.AddDays(days - 1), start.AddDays(-1)) : start.AddDays(-1);
        var firstDate = activity.Min(t => t.Date);

        var current = activity.Where(t => t.Date >= start && t.Date <= today).ToList();
        var previous = activity.Where(t => t.Date >= prevStart && t.Date <= prevEnd).ToList();

        var series = Enumerable.Range(0, days).Select(i =>
        {
            var d = start.AddDays(i);
            var ofDay = current.Where(t => t.Date == d).ToList();
            return new MonthStat(d,
                ofDay.Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount),
                ofDay.Where(t => t.Type == TransactionType.Expense).Sum(t => t.Amount),
                NetWorthAt(d, transactions, accounts), d == today);
        }).ToList();

        var income = series.Sum(s => s.Income);
        var expenses = series.Sum(s => s.Expenses);

        // Solo se compara si hay datos anteriores al periodo: de lo contrario «lo anterior» sería cero por falta de historial.
        decimal? incomeChange = null, expensesChange = null;
        if (firstDate < start)
        {
            incomeChange = Change(income, previous.Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount));
            expensesChange = Change(expenses, previous.Where(t => t.Type == TransactionType.Expense).Sum(t => t.Amount));
        }

        var savingsRate = income > 0 ? (income - expenses) / income : (decimal?)null;
        var netWorth = series[^1].NetWorth;
        var netWorthChange = netWorth - NetWorthAt(start.AddDays(-1), transactions, accounts);

        var categories = DayCategories(current, previous, series, firstDate < start);
        var micro = Micro(request, activity, series, today, firstDate, expenses / days * 30.4375m, days);

        return new StatsReport(currency, currenciesInUse, request.Months, true, false, series, income, expenses,
            incomeChange, expensesChange, savingsRate, netWorth, netWorthChange, categories, micro, days, monthToDate);
    }

    private static List<CategoryTrend> DayCategories(
        List<StatTransaction> current, List<StatTransaction> previous, List<MonthStat> series, bool hasPrevious)
    {
        var expenses = current.Where(t => t.Type == TransactionType.Expense).ToList();
        var previousExpenses = previous.Where(t => t.Type == TransactionType.Expense).ToList();
        var total = expenses.Sum(t => t.Amount);

        var ranked = expenses.GroupBy(t => t.Category)
            .Select(g => new { Name = g.Key, Sum = g.Sum(t => t.Amount) })
            .OrderByDescending(x => x.Sum).ToList();

        List<decimal> Daily(Func<StatTransaction, bool> match) =>
            series.Select(s => expenses.Where(t => t.Date == s.Month && match(t)).Sum(t => t.Amount)).ToList();

        var result = new List<CategoryTrend>();
        foreach (var c in ranked.Take(MaxCategories))
        {
            decimal? before = null, change = null;
            if (hasPrevious)
            {
                before = previousExpenses.Where(t => t.Category == c.Name).Sum(t => t.Amount);
                change = Change(c.Sum, before.Value);
            }
            result.Add(new CategoryTrend(c.Name, c.Sum, total == 0 ? 0 : c.Sum / total, before, change, Daily(t => t.Category == c.Name)));
        }

        if (ranked.Count > MaxCategories)
        {
            var tail = ranked.Skip(MaxCategories).Select(x => x.Name).ToHashSet();
            var sum = ranked.Skip(MaxCategories).Sum(x => x.Sum);
            result.Add(new CategoryTrend("Otras", sum, total == 0 ? 0 : sum / total, null, null, Daily(t => tail.Contains(t.Category))));
        }

        return result;
    }

    // ---- Categorías: ranking, sparkline mensual y cambio frente al periodo anterior ------------------------

    private static List<CategoryTrend> Categories(
        List<StatTransaction> activity, List<MonthStat> series, List<MonthStat> basis, List<DateOnly> prevMonths, bool provisional)
    {
        var expenses = activity.Where(t => t.Type == TransactionType.Expense).ToList();
        var basisSet = basis.Select(b => b.Month).ToHashSet();
        var inBasis = expenses.Where(t => basisSet.Contains(Month(t.Date))).ToList();
        var total = inBasis.Sum(t => t.Amount);

        var ranked = inBasis.GroupBy(t => t.Category)
            .Select(g => new { Name = g.Key, Sum = g.Sum(t => t.Amount) })
            .OrderByDescending(x => x.Sum).ToList();

        var result = new List<CategoryTrend>();
        foreach (var c in ranked.Take(MaxCategories))
        {
            var monthly = series.Select(s => expenses.Where(t => t.Category == c.Name && Month(t.Date) == s.Month).Sum(t => t.Amount)).ToList();
            decimal? previous = null, change = null;
            if (!provisional && prevMonths.Count > 0)
            {
                previous = expenses.Where(t => t.Category == c.Name && prevMonths.Contains(Month(t.Date))).Sum(t => t.Amount) / prevMonths.Count;
                change = Change(c.Sum / basis.Count, previous.Value);
            }
            result.Add(new CategoryTrend(c.Name, c.Sum / basis.Count, total == 0 ? 0 : c.Sum / total, previous, change, monthly));
        }

        // La cola se agrupa: así los porcentajes de las barras siguen sumando el total.
        if (ranked.Count > MaxCategories)
        {
            var tail = ranked.Skip(MaxCategories).Select(x => x.Name).ToHashSet();
            var monthly = series.Select(s => expenses.Where(t => tail.Contains(t.Category) && Month(t.Date) == s.Month).Sum(t => t.Amount)).ToList();
            var sum = ranked.Skip(MaxCategories).Sum(x => x.Sum);
            result.Add(new CategoryTrend("Otras", sum / basis.Count, total == 0 ? 0 : sum / total, null, null, monthly));
        }

        return result;
    }

    // ---- Microgastos ---------------------------------------------------------------------------------------

    private static MicroSummary Micro(
        StatsRequest request, List<StatTransaction> activity, List<MonthStat> series, DateOnly today, DateOnly firstMonth, decimal avgExpenses,
        int? periodDays = null)
    {
        var from = series[0].Month;
        var spending = activity.Where(t => t.Type == TransactionType.Expense && t.Date >= from && t.Date <= today).ToList();
        var auto = request.MicroThreshold is not > 0;
        var threshold = auto ? AutoThreshold(avgExpenses) : request.MicroThreshold!.Value;

        var micro = spending.Where(t => t.Amount <= threshold).ToList();
        var total = micro.Sum(t => t.Amount);
        var spendingTotal = spending.Sum(t => t.Amount);

        // Ritmo por días reales (≥ 30 para no inflarlo con un par de días de datos).
        var days = periodDays ?? Math.Max(30, today.DayNumber - Max(from, firstMonth).DayNumber + 1);
        var monthlyRate = total / days * 30.4375m;
        var annual = total / days * 365m;

        var payees = micro.GroupBy(t => t.DestinationName)
            .Select(g => new
            {
                Name = g.Key, Count = g.Count(), Sum = g.Sum(t => t.Amount),
                Category = g.GroupBy(t => t.Category).OrderByDescending(c => c.Count()).First().Key,
            })
            .Where(x => x.Count >= 2) // lo que se repite: una compra suelta no es un hábito
            .OrderByDescending(x => x.Sum).Take(MaxMicroPayees)
            .Select(x => new MicroPayee(x.Name, x.Category, x.Count, x.Sum, x.Sum / x.Count, x.Sum / days * 365m))
            .ToList();

        var categories = micro.GroupBy(t => t.Category)
            .Select(g => new MicroCategory(g.Key, g.Sum(t => t.Amount), g.Count()))
            .OrderByDescending(c => c.Total).Take(6).ToList();

        // Lunes primero, como se lee un calendario en español.
        var weekdays = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Select(d => new WeekdayStat(d, micro.Count(t => t.Date.DayOfWeek == d), micro.Where(t => t.Date.DayOfWeek == d).Sum(t => t.Amount)))
            .ToList();

        var monthly = series.Select(s => micro.Where(t => periodDays is null ? Month(t.Date) == s.Month : t.Date == s.Month).Sum(t => t.Amount)).ToList();

        return new MicroSummary(threshold, auto, total, micro.Count, spending.Count,
            spendingTotal == 0 ? 0 : total / spendingTotal, monthlyRate, annual, payees, categories, weekdays, monthly);
    }

    /// <summary>
    /// Umbral por defecto: ~1,5 % del gasto mensual medio, redondeado a 1-2-5 × 10ⁿ (20 € si gastas 1.500 €; 50.000 si gastas 3.000.000).
    /// Se adapta a la moneda sin que nadie tenga que pensar en cifras.
    /// </summary>
    public static decimal AutoThreshold(decimal avgMonthlyExpenses)
    {
        var raw = avgMonthlyExpenses * 0.015m;
        if (raw < 1) return 5;
        var exp = (int)Math.Floor(Math.Log10((double)raw));
        var scale = (decimal)Math.Pow(10, exp);
        var steps = new[] { 1m, 2m, 5m, 10m };
        return steps.Select(s => s * scale).MinBy(c => Math.Abs(Math.Log((double)(c / raw))));
    }

    // ---- Patrimonio -----------------------------------------------------------------------------------------

    /// <summary>Patrimonio neto a una fecha: suma de saldos (activos − deudas) de las cuentas activas, con la misma regla del dominio.</summary>
    public static decimal NetWorthAt(DateOnly date, IReadOnlyList<StatTransaction> transactions, IReadOnlyList<StatAccount> accounts)
    {
        var ids = accounts.Select(a => a.Id).ToHashSet();
        var worth = accounts.Where(a => a.OpeningDate is null || a.OpeningDate <= date).Sum(a => a.OpeningSigned);
        foreach (var t in transactions)
        {
            if (t.Date > date) continue;
            if (ids.Contains(t.Destination)) worth += t.Amount;
            if (ids.Contains(t.Source)) worth -= t.Amount;
        }
        return worth;
    }

    private static StatsReport Empty(string currency, IReadOnlyList<string> currencies, int months, decimal netWorth) =>
        new(currency, currencies, months, false, true, [], 0, 0, null, null, null, netWorth, 0, [],
            new MicroSummary(AutoThreshold(0), true, 0, 0, 0, 0, 0, 0, [], [], [], []));

    private static decimal? Change(decimal current, decimal previous) => previous <= 0 ? null : (current - previous) / previous;
    private static DateOnly Month(DateOnly d) => new(d.Year, d.Month, 1);
    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;
    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}
