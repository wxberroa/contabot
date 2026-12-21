using Contabot.Application.Queries;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Planning;

/// <summary>Un día del calendario: lo gastado, cuántos gastos, su intensidad de 0 (nada) a 4 (el día más fuerte del mes) y los gastos en sí.</summary>
public sealed record CalendarDay(DateOnly Date, decimal Spent, int Count, int Level, IReadOnlyList<TransactionDto>? Expenses = null)
{
    /// <summary>Los gastos del día, del más grande al más pequeño.</summary>
    public IReadOnlyList<TransactionDto> Items => Expenses ?? [];
}

/// <summary>Los gastos de un mes en una moneda, día a día. Las transferencias y los ingresos no cuentan.</summary>
public sealed record SpendingMonth(int Year, int Month, string Currency, IReadOnlyList<CalendarDay> Days)
{
    public decimal Total => Days.Sum(d => d.Spent);
    public int ActiveDays => Days.Count(d => d.Spent > 0);
    public decimal DailyAverage => Days.Count == 0 ? 0 : Total / Days.Count;
    public CalendarDay? Peak => Days.Where(d => d.Spent > 0).OrderByDescending(d => d.Spent).ThenBy(d => d.Date).FirstOrDefault();
}

public static class SpendingCalendarBuilder
{
    public const int Levels = 4;

    public static SpendingMonth Build(int year, int month, string currency, IEnumerable<TransactionDto> transactions)
    {
        var spent = transactions
            .Where(t => t.Type == TransactionType.Expense && t.Date.Year == year && t.Date.Month == month
                        && string.Equals(t.Currency, currency, StringComparison.OrdinalIgnoreCase))
            .GroupBy(t => t.Date)
            .ToDictionary(g => g.Key, g => (Total: g.Sum(t => t.Amount), Items: (IReadOnlyList<TransactionDto>)[.. g.OrderByDescending(t => t.Amount)]));

        var peak = spent.Count == 0 ? 0m : spent.Values.Max(v => v.Total);
        var days = Enumerable.Range(1, DateTime.DaysInMonth(year, month))
            .Select(day =>
            {
                var date = new DateOnly(year, month, day);
                var (total, items) = spent.GetValueOrDefault(date);
                return new CalendarDay(date, total, items?.Count ?? 0, LevelOf(total, peak), items);
            })
            .ToList();
        return new SpendingMonth(year, month, currency, days);
    }

    /// <summary>Proporcional al día más fuerte del mes, redondeado hacia arriba: cualquier gasto se ve (nivel 1 como mínimo).</summary>
    public static int LevelOf(decimal spent, decimal peak) =>
        spent <= 0 || peak <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(spent / peak * Levels), 1, Levels);
}

public interface ISpendingCalendars
{
    Task<SpendingMonth> GetAsync(int year, int month, string currency, CancellationToken ct = default);
}

/// <summary>Lee los movimientos del mes por páginas y arma el calendario.</summary>
public sealed class SpendingCalendars(IFinanceQueries finance) : ISpendingCalendars
{
    private const int Page = 1000;

    public async Task<SpendingMonth> GetAsync(int year, int month, string currency, CancellationToken ct = default)
    {
        var from = new DateOnly(year, month, 1);
        var to = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var all = new List<TransactionDto>();
        var skip = 0;
        while (true)
        {
            var rows = await finance.GetTransactionsAsync(new TransactionFilter(from, to, Take: Page, Skip: skip, Currency: currency), ct);
            all.AddRange(rows);
            if (rows.Count < Page) break;
            skip += Page;
        }
        return SpendingCalendarBuilder.Build(year, month, currency, all);
    }
}
