using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Planning;

/// <summary>
/// Proyecta el dinero disponible. «Disponible» = cuentas corrientes, de ahorro y efectivo activas de una moneda
/// (las inversiones no se cuentan: no son dinero que puedas gastar mañana).
/// Las tarjetas y los préstamos que ya tienen un recurrente de pago no se cuentan dos veces.
/// </summary>
internal sealed class CashFlowQueries(IFinanceQueries finance, IRecurringQueries recurring) : ICashFlowQueries
{
    private static readonly AccountKind[] Liquid = [AccountKind.Checking, AccountKind.Savings, AccountKind.Cash];

    public async Task<CashFlowOverview> GetAsync(DateOnly today, int days, string? currency = null, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 7, 366);
        var to = today.AddDays(days);
        var own = (await finance.GetOwnAccountsAsync(ct)).Where(a => a.IsActive).ToList();

        var currencies = own.Where(a => Liquid.Contains(a.Kind)).Select(a => a.Currency).Distinct().Order().ToList();
        var code = currency?.Trim().ToUpperInvariant();
        if (code is null || !currencies.Contains(code))
            code = own.Where(a => Liquid.Contains(a.Kind)).GroupBy(a => a.Currency)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).FirstOrDefault() ?? "EUR";

        var liquid = own.Where(a => Liquid.Contains(a.Kind) && a.Currency == code).ToList();
        var liquidIds = liquid.Select(a => a.Id).ToHashSet();
        var start = liquid.Sum(a => a.SignedBalance);

        var items = (await recurring.ListAsync(ct)).Where(i => i.IsActive && i.Currency == code).ToList();
        var events = new List<CashFlowEvent>();

        foreach (var item in items)
        {
            var delta = (liquidIds.Contains(item.DestinationAccountId) ? item.Amount : 0m)
                      - (liquidIds.Contains(item.SourceAccountId) ? item.Amount : 0m);
            if (delta == 0m) continue;
            var from = item.NextDue > today ? item.NextDue : today; // lo vencido sin registrar se crea en minutos: cuenta desde hoy
            var last = item.EndDate is { } end && end < to ? end : to;
            var name = string.IsNullOrWhiteSpace(item.Description) ? item.CategoryName ?? "Recurrente" : item.Description;
            foreach (var date in Recurrence.Occurrences(item.Frequency, item.Anchor, from, last))
                events.Add(new CashFlowEvent(date, name, delta, CashFlowKind.Recurring));
        }

        // Cuentas de deuda que ya se pagan con un recurrente: no se añaden aparte su fecha límite ni su cuota.
        var paidByRecurring = items.Where(i => i.Type == TransactionType.Transfer && liquidIds.Contains(i.SourceAccountId))
            .Select(i => i.DestinationAccountId).ToHashSet();

        foreach (var card in await finance.GetCardStatementsAsync(today, ct))
        {
            if (card.Currency != code || card.ToPay <= 0 || paidByRecurring.Contains(card.AccountId) || card.DueDate > to) continue;
            events.Add(new CashFlowEvent(card.DueDate < today ? today : card.DueDate, $"Tarjeta {card.Name}", -card.ToPay, CashFlowKind.Card));
        }

        foreach (var loan in own.Where(a => a.Kind is AccountKind.Loan or AccountKind.Mortgage && a.Currency == code))
        {
            var debt = Math.Max(0m, -loan.SignedBalance);
            if (debt <= 0 || loan.MonthlyPayment is not { } fee || fee <= 0 || paidByRecurring.Contains(loan.Id)) continue;
            if ((loan.LoanPaymentDay ?? loan.LoanStartDate?.Day) is not { } day) continue; // sin día de pago no se puede fechar la cuota
            var plan = LoanSchedule.Project(debt, loan.AnnualRate, fee, LoanSchedule.NextPaymentDate(today, day), day);
            foreach (var row in plan.Rows.TakeWhile(r => r.Date <= to))
                events.Add(new CashFlowEvent(row.Date, $"Cuota {loan.Name}", -row.Payment, CashFlowKind.Loan));
        }

        events = events.OrderBy(e => e.Date).ThenBy(e => e.Amount < 0).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        var series = new List<CashFlowDay>(days + 1);
        var balance = start;
        for (var d = today; d <= to; d = d.AddDays(1))
        {
            balance += events.Where(e => e.Date == d).Sum(e => e.Amount);
            series.Add(new CashFlowDay(d, balance));
        }

        return new CashFlowOverview(code, today, to, start, series, events, currencies);
    }
}
