using System.Text.RegularExpressions;
using Contabot.Application.Queries;
using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Planning;

/// <summary>
/// Reconoce en el historial los movimientos que ya se repiten (alquiler, suscripciones, nómina…) y aún no están dados de alta
/// como recurrentes. Es puro: recibe movimientos y recurrentes y devuelve sugerencias, sin tocar la base de datos.
/// </summary>
public static class RecurringDetector
{
    /// <summary>Repeticiones mínimas para sugerir algo mensual: con dos coincidencias puede ser casualidad.</summary>
    public const int MinMonthlyOccurrences = 3;
    public const int MinWeeklyOccurrences = 4;

    private static readonly Regex NotLetters = new(@"[^\p{L}\s]+", RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    /// <summary>Clave para agrupar descripciones: sin tildes, mayúsculas, números ni signos («Netflix 12/2026» = «netflix»).</summary>
    public static string Key(string? description) =>
        string.Join(' ', NotLetters.Replace(CategoryRule.Normalize(description), " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static IReadOnlyList<RecurringSuggestion> Detect(
        IEnumerable<TransactionDto> history, IEnumerable<RecurringDto> existing, DateOnly today)
    {
        var known = existing.Select(r => (r.Type, Account: OwnOf(r), Key: Key(r.Description))).ToList();

        var groups = history
            .Where(t => t.Type is TransactionType.Expense or TransactionType.Income && t.Date <= today)
            .Select(t => (Tx: t, Key: Key(string.IsNullOrWhiteSpace(t.Description) ? Payee(t) : t.Description)))
            .Where(x => x.Key.Length >= 3)
            .GroupBy(x => (x.Tx.Type, x.Tx.Currency, Own: OwnId(x.Tx), x.Key));

        var result = new List<RecurringSuggestion>();
        foreach (var g in groups)
        {
            var items = g.Select(x => x.Tx).OrderBy(t => t.Date).ToList();
            if (Analyse(items, today) is not { } cadence) continue;
            if (known.Any(k => k.Type == g.Key.Type && k.Account == g.Key.Own && Overlaps(k.Key, g.Key.Key))) continue;

            var last = items[^1];
            var next = Recurrence.FirstOnOrAfter(cadence.Frequency, last.Date, Recurrence.Next(cadence.Frequency, last.Date, last.Date), today);
            var category = items.Where(t => t.CategoryId is not null).GroupBy(t => t.CategoryId)
                .OrderByDescending(c => c.Count()).ThenByDescending(c => c.Max(t => t.Date)).FirstOrDefault();

            result.Add(new RecurringSuggestion(
                Name: string.IsNullOrWhiteSpace(last.Description) ? Payee(last) : last.Description,
                last.Type, cadence.Frequency, cadence.Amount, last.Currency,
                OwnId(last), OwnName(last), Payee(last),
                category?.Key, category?.First().CategoryName,
                items.Count, last.Date, next));
        }
        return result.OrderBy(s => s.NextDate).ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private sealed record Cadence(Frequency Frequency, decimal Amount);

    private static Cadence? Analyse(List<TransactionDto> items, DateOnly today)
    {
        if (items.Count < MinMonthlyOccurrences) return null;
        var gaps = items.Zip(items.Skip(1), (a, b) => b.Date.DayNumber - a.Date.DayNumber).ToList();
        var amount = Median(items.Select(t => t.Amount));
        if (amount <= 0) return null;

        bool Steady(decimal tolerance) => items.All(t => Math.Abs(t.Amount - amount) <= amount * tolerance);
        double Share(int min, int max) => gaps.Count(g => g >= min && g <= max) / (double)gaps.Count;
        var sinceLast = today.DayNumber - items[^1].Date.DayNumber;

        if (Share(26, 35) >= 0.75 && Steady(0.25m) && sinceLast <= 50)
            return new Cadence(Frequency.Monthly, amount);
        if (items.Count >= MinWeeklyOccurrences && Share(6, 8) >= 0.75 && Steady(0.10m) && sinceLast <= 21)
            return new Cadence(Frequency.Weekly, amount);
        return null;
    }

    private static decimal Median(IEnumerable<decimal> values)
    {
        var sorted = values.Order().ToList();
        var mid = sorted.Count / 2;
        return Math.Round(sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2, 2);
    }

    // El comercio es el otro extremo del movimiento; la cuenta propia es el origen del gasto o el destino del ingreso.
    private static Contabot.Domain.Accounts.AccountId OwnId(TransactionDto t) => t.Type == TransactionType.Expense ? t.SourceAccountId : t.DestinationAccountId;
    private static string OwnName(TransactionDto t) => t.Type == TransactionType.Expense ? t.SourceName : t.DestinationName;
    private static string Payee(TransactionDto t) => t.Type == TransactionType.Expense ? t.DestinationName : t.SourceName;
    private static Contabot.Domain.Accounts.AccountId OwnOf(RecurringDto r) => r.Type == TransactionType.Income ? r.DestinationAccountId : r.SourceAccountId;

    private static bool Overlaps(string existing, string candidate) =>
        existing.Length >= 3 && (existing == candidate || candidate.Contains(existing) || existing.Contains(candidate));
}

/// <summary>Cuánto falta por salir este mes por movimientos recurrentes que aún no se han registrado.</summary>
public static class FixedExpenses
{
    public static IReadOnlyList<FixedLeft> LeftThisMonth(IEnumerable<RecurringDto> recurring, DateOnly today)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var totals = new Dictionary<string, (decimal Amount, int Count)>();

        foreach (var item in recurring.Where(i => i.IsActive && i.Type != TransactionType.Income))
        {
            // Lo ya registrado queda antes de NextDue; lo vencido y aún sin registrar cuenta, porque se creará en minutos.
            var from = item.NextDue > monthStart ? item.NextDue : monthStart;
            var to = item.EndDate is { } end && end < monthEnd ? end : monthEnd;
            var count = Contabot.Domain.Recurring.Recurrence.Occurrences(item.Frequency, item.Anchor, from, to).Count();
            if (count == 0) continue;
            var (amount, n) = totals.GetValueOrDefault(item.Currency);
            totals[item.Currency] = (amount + item.Amount * count, n + count);
        }
        return totals.OrderBy(t => t.Key).Select(t => new FixedLeft(t.Key, t.Value.Amount, t.Value.Count)).ToList();
    }
}
