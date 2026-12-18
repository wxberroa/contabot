using Contabot.Application.Queries;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Planning;

/// <summary>Próximos pagos: recurrentes que tocan y fechas límite de tarjetas con lo que queda por pagar.</summary>
internal sealed class UpcomingQueries(IRecurringQueries recurring, IFinanceQueries finance) : IUpcomingQueries
{
    public async Task<UpcomingOverview> GetAsync(DateOnly today, int days, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 366);
        var to = today.AddDays(days);
        var items = await recurring.ListAsync(ct);
        var payments = new List<UpcomingPayment>();

        foreach (var item in items.Where(i => i.IsActive && i.Type != TransactionType.Income))
        {
            var from = item.NextDue > today ? item.NextDue : today;
            var last = item.EndDate is { } end && end < to ? end : to;
            var name = string.IsNullOrWhiteSpace(item.Description) ? item.CategoryName ?? "Pago" : item.Description;
            foreach (var date in Recurrence.Occurrences(item.Frequency, item.Anchor, from, last))
                payments.Add(new UpcomingPayment(date, name, item.Amount, item.Currency, UpcomingKind.Recurring,
                    item.Type == TransactionType.Transfer ? item.DestinationName : item.SourceName));
        }

        foreach (var card in await finance.GetCardStatementsAsync(today, ct))
            if (card.ToPay > 0 && card.DueDate <= to)
                payments.Add(new UpcomingPayment(card.DueDate, $"Tarjeta {card.Name}", card.ToPay, card.Currency,
                    UpcomingKind.Card, card.Name, card.IsOverdue));

        return new UpcomingOverview(today, to,
            payments.OrderBy(p => p.Date).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            FixedExpenses.LeftThisMonth(items, today));
    }
}

/// <summary>Sugiere recurrentes a partir de los últimos 14 meses de movimientos.</summary>
internal sealed class RecurringSuggestions(IFinanceQueries finance, IRecurringQueries recurring) : IRecurringSuggestions
{
    private const int PageSize = 1000;
    private const int MaxRows = 20_000;

    public async Task<IReadOnlyList<RecurringSuggestion>> GetAsync(DateOnly today, CancellationToken ct = default)
    {
        var since = today.AddMonths(-14);
        var history = new List<TransactionDto>();
        while (history.Count < MaxRows)
        {
            var page = await finance.GetTransactionsAsync(new TransactionFilter(since, today, Take: PageSize, Skip: history.Count), ct);
            history.AddRange(page);
            if (page.Count < PageSize) break;
        }
        return RecurringDetector.Detect(history, await recurring.ListAsync(ct), today);
    }
}
