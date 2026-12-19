using System.Globalization;
using System.Text;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Notifications;

/// <summary>Un aviso ya enviado y hasta cuándo conviene recordarlo para no repetirlo.</summary>
public sealed record ReminderMark(string Key, DateOnly KeepUntil);

/// <summary>Avisos ya enviados, para no repetir si la aplicación se reinicia o el proceso corre varias veces al día.</summary>
public interface IReminderLog
{
    /// <summary>Claves, de las recibidas, que ya se enviaron.</summary>
    Task<IReadOnlySet<string>> SentAsync(IReadOnlyCollection<string> keys, CancellationToken ct = default);
    /// <summary>Anota los avisos como enviados y olvida los que ya caducaron.</summary>
    Task MarkSentAsync(IReadOnlyCollection<ReminderMark> marks, DateOnly today, CancellationToken ct = default);
}

/// <summary>Recordatorio de pagos recurrentes y de fechas límite de tarjetas (ver <see cref="PaymentReminderRules"/>).</summary>
public sealed record SendPaymentRemindersCommand;
/// <summary>Avisa de los presupuestos que llegan al 80 % o al 100 % de su límite este mes.</summary>
public sealed record SendBudgetAlertsCommand;
/// <summary>Los lunes, resume la semana anterior.</summary>
public sealed record SendWeeklySummaryCommand;
/// <summary>Avisa si el dinero disponible previsto en los próximos 30 días queda en negativo.</summary>
public sealed record SendCashFlowAlertsCommand;

public static class PaymentReminderRules
{
    /// <summary>Días de antelación con aviso; 0 es el propio día del pago.</summary>
    public static readonly int[] DaysBefore = [5, 3, 1, 0];

    /// <summary>Hora local a partir de la cual se envían los avisos del día.</summary>
    public const int SendFromHour = 8;

    /// <summary>Porcentajes del presupuesto que disparan un aviso.</summary>
    public const int BudgetWarnPercent = 80;
    public const int BudgetLimitPercent = 100;
}

/// <summary>Formato común de los textos de aviso.</summary>
internal static class Text
{
    public static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    public static string Amount(decimal amount, string currency) =>
        $"{amount.ToString("N2", CultureInfo.InvariantCulture)} {currency}";

    public static string Day(DateOnly date) => date.ToString("ddd d MMM", CultureInfo.CurrentCulture);
}

internal sealed record PaymentDue(string Key, int DaysBefore, DateOnly Date, string Name, decimal Amount, string Currency, string Detail);

/// <summary>Qué hay que pagar y cuándo: recurrentes (gastos y transferencias) y tarjetas de crédito con deuda.</summary>
internal sealed class PaymentSchedule(IRecurringQueries recurring, IFinanceQueries finance)
{
    public async Task<List<PaymentDue>> RecurringAsync(DateOnly today, IEnumerable<int> daysAhead, CancellationToken ct)
    {
        var days = daysAhead.ToList();
        var result = new List<PaymentDue>();
        foreach (var item in (await recurring.ListAsync(ct)).Where(i => i.IsActive && i.Type != TransactionType.Income))
            foreach (var d in days)
                if (OccursOn(item, today.AddDays(d)))
                    result.Add(Due(item, today.AddDays(d), d));
        return result;
    }

    // Se calcula desde el ancla (no desde «próximo vencimiento»): el día del pago el proceso de recurrentes
    // puede haber registrado ya el movimiento y adelantado esa fecha.
    private static bool OccursOn(RecurringDto item, DateOnly date) =>
        (item.EndDate is not { } end || date <= end)
        && Recurrence.Occurrences(item.Frequency, item.Anchor, date, date).Any();

    private static PaymentDue Due(RecurringDto item, DateOnly date, int daysBefore)
    {
        var name = string.IsNullOrWhiteSpace(item.Description) ? item.CategoryName ?? Tr.T("Pago") : item.Description;
        var detail = item.Type == TransactionType.Transfer ? Tr.T("(a {0})", item.DestinationName) : $"({item.SourceName})";
        return new PaymentDue($"reminder:rec:{item.Id}:{date:yyyyMMdd}:{daysBefore}", daysBefore, date, name, item.Amount, item.Currency, detail);
    }

    /// <summary>
    /// Tarjetas con algo pendiente del último corte cuya fecha límite cae dentro de los días indicados.
    /// El importe es lo que falta por pagar de ese corte, no toda la deuda: lo gastado después va al ciclo siguiente.
    /// </summary>
    public async Task<List<PaymentDue>> CardsAsync(DateOnly today, IEnumerable<int> daysAhead, CancellationToken ct)
    {
        var days = daysAhead.ToHashSet();
        var result = new List<PaymentDue>();
        foreach (var card in await finance.GetCardStatementsAsync(today, ct))
        {
            var d = card.DueDate.DayNumber - today.DayNumber;
            if (card.ToPay > 0 && days.Contains(d))
                result.Add(new PaymentDue($"reminder:card:{card.AccountId}:{card.DueDate:yyyyMMdd}:{d}", d, card.DueDate,
                    Tr.T("Tarjeta {0}", card.Name), card.ToPay, card.Currency, Tr.T("del corte del {0} · fecha límite de pago", Text.Day(card.StatementDate))));
        }
        return result;
    }
}

internal sealed class SendPaymentRemindersHandler(
    PaymentSchedule schedule, INotifier notifier, IReminderLog log, INotificationPreferences preferences, TimeProvider clock)
    : ICommandHandler<SendPaymentRemindersCommand, int>
{
    public async Task<Result<int>> HandleAsync(SendPaymentRemindersCommand command, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var due = new List<PaymentDue>();
        if (await preferences.IsEnabledAsync(NotificationType.PaymentReminders, ct))
            due.AddRange(await schedule.RecurringAsync(today, PaymentReminderRules.DaysBefore, ct));
        if (await preferences.IsEnabledAsync(NotificationType.CardDueDates, ct))
            due.AddRange(await schedule.CardsAsync(today, PaymentReminderRules.DaysBefore, ct));
        if (due.Count == 0) return 0;

        var sent = await log.SentAsync(due.Select(d => d.Key).ToList(), ct);
        var fresh = due.Where(d => !sent.Contains(d.Key)).ToList();
        if (fresh.Count == 0) return 0;

        // Si ningún canal lo recibió (no hay configurados, o todos fallan) no se anota: se reintentará en la próxima vuelta.
        if (await notifier.NotifyAsync(Compose(fresh), ct) == 0) return 0;

        await log.MarkSentAsync(fresh.Select(d => new ReminderMark(d.Key, today.AddDays(7))).ToList(), today, ct);
        return fresh.Count;
    }

    internal static NotificationMessage Compose(IReadOnlyList<PaymentDue> reminders)
    {
        var body = new StringBuilder();
        foreach (var group in reminders.GroupBy(r => r.DaysBefore).OrderBy(g => g.Key))
        {
            if (body.Length > 0) body.AppendLine();
            body.AppendLine(Heading(group.Key, group.First().Date));
            foreach (var r in group.OrderBy(r => r.Name))
                body.AppendLine($"• {r.Name} — {Text.Amount(r.Amount, r.Currency)} {r.Detail}");
        }

        var title = reminders.Any(r => r.DaysBefore == 0) ? Tr.T("Contabot: tienes pagos hoy") : Tr.T("Contabot: próximos pagos");
        return new NotificationMessage(title, body.ToString().TrimEnd(), "upcoming");
    }

    private static string Heading(int days, DateOnly date) => days switch
    {
        0 => Tr.T("HOY"),
        1 => Tr.T("MAÑANA ({0})", Text.Day(date)),
        _ => Tr.T("EN {0} DÍAS ({1})", days, Text.Day(date)),
    };
}

internal sealed class SendBudgetAlertsHandler(
    IBudgetQueries budgets, INotifier notifier, IReminderLog log, INotificationPreferences preferences, TimeProvider clock)
    : ICommandHandler<SendBudgetAlertsCommand, int>
{
    private sealed record Alert(string Key, int Percent, string Category, decimal Spent, decimal Limit, string Currency);

    public async Task<Result<int>> HandleAsync(SendBudgetAlertsCommand command, CancellationToken ct = default)
    {
        if (!await preferences.IsEnabledAsync(NotificationType.BudgetAlerts, ct)) return 0;

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var month = new DateOnly(today.Year, today.Month, 1);
        var alerts = new List<Alert>();
        foreach (var currency in await budgets.CurrenciesAsync(ct))
            foreach (var line in (await budgets.GetAsync(month, currency, ct)).Budgets.Where(b => b.Limit > 0))
            {
                var percent = Level(line);
                // Un solo aviso por categoría y mes y umbral: si salta directo al 100 % no se manda también el del 80 %.
                if (percent > 0)
                    alerts.Add(new Alert($"reminder:budget:{line.CategoryId}:{currency}:{month:yyyyMM}:{percent}", percent, line.Category, line.Spent, line.Limit, currency));
            }
        if (alerts.Count == 0) return 0;

        var sent = await log.SentAsync(alerts.Select(a => a.Key).ToList(), ct);
        var fresh = alerts.Where(a => !sent.Contains(a.Key)).ToList();
        if (fresh.Count == 0) return 0;

        if (await notifier.NotifyAsync(Compose(fresh), ct) == 0) return 0;

        var keepUntil = month.AddMonths(1).AddDays(3);
        await log.MarkSentAsync(fresh.Select(a => new ReminderMark(a.Key, keepUntil)).ToList(), today, ct);
        return fresh.Count;
    }

    /// <summary>Umbral alcanzado por un presupuesto: 100, 80 o 0 si aún no llega al primero.</summary>
    internal static int Level(BudgetLine line)
    {
        if (line.Spent * 100 >= line.Limit * PaymentReminderRules.BudgetLimitPercent) return PaymentReminderRules.BudgetLimitPercent;
        if (line.Spent * 100 >= line.Limit * PaymentReminderRules.BudgetWarnPercent) return PaymentReminderRules.BudgetWarnPercent;
        return 0;
    }

    private static NotificationMessage Compose(IReadOnlyList<Alert> alerts)
    {
        var body = new StringBuilder();
        foreach (var group in alerts.GroupBy(a => a.Percent).OrderByDescending(g => g.Key))
        {
            if (body.Length > 0) body.AppendLine();
            body.AppendLine(group.Key >= PaymentReminderRules.BudgetLimitPercent ? Tr.T("LÍMITE ALCANZADO") : Tr.T("CERCA DEL LÍMITE ({0} %)", group.Key));
            foreach (var a in group.OrderBy(a => a.Category))
                body.AppendLine(Tr.T("• {0}: {1} de {2} ({3} %)", a.Category, Text.Amount(a.Spent, a.Currency), Text.Amount(a.Limit, a.Currency), Math.Round(a.Spent * 100 / a.Limit)));
        }
        var title = alerts.Any(a => a.Percent >= PaymentReminderRules.BudgetLimitPercent)
            ? Tr.T("Contabot: presupuesto alcanzado") : Tr.T("Contabot: presupuesto casi agotado");
        return new NotificationMessage(title, body.ToString().TrimEnd(), "budgets");
    }
}

internal sealed class SendCashFlowAlertsHandler(
    ICashFlowQueries cashFlow, INotifier notifier, IReminderLog log, INotificationPreferences preferences, TimeProvider clock)
    : ICommandHandler<SendCashFlowAlertsCommand, int>
{
    public const int HorizonDays = 30;

    private sealed record Alert(string Key, string Currency, DateOnly FirstNegative, DateOnly LowDate, decimal Low);

    public async Task<Result<int>> HandleAsync(SendCashFlowAlertsCommand command, CancellationToken ct = default)
    {
        if (!await preferences.IsEnabledAsync(NotificationType.CashFlowAlerts, ct)) return 0;

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var alerts = new List<Alert>();
        var first = await cashFlow.GetAsync(today, HorizonDays, null, ct);
        foreach (var currency in first.Currencies)
        {
            var flow = currency == first.Currency ? first : await cashFlow.GetAsync(today, HorizonDays, currency, ct);
            if (flow.FirstNegative is not { } negative) continue;
            // Una vez por fecha en que ocurriría: si el problema se mueve de día o se arregla y vuelve, avisa de nuevo.
            alerts.Add(new Alert($"reminder:cashflow:{currency}:{negative:yyyyMMdd}", currency, negative, flow.Lowest.Date, flow.Lowest.Balance));
        }
        if (alerts.Count == 0) return 0;

        var sent = await log.SentAsync(alerts.Select(a => a.Key).ToList(), ct);
        var fresh = alerts.Where(a => !sent.Contains(a.Key)).ToList();
        if (fresh.Count == 0) return 0;

        var body = new StringBuilder();
        foreach (var a in fresh.OrderBy(a => a.FirstNegative))
            body.AppendLine(Tr.T("• {0}: tu dinero disponible en {1} quedaría por debajo de cero; el punto más bajo es {2} ({3}).", Text.Day(a.FirstNegative), a.Currency, Text.Amount(a.Low, a.Currency), Text.Day(a.LowDate)));
        body.AppendLine().Append(Tr.T("Mueve dinero a esa cuenta o revisa los pagos de esos días en Flujo de caja."));
        if (await notifier.NotifyAsync(new NotificationMessage(Tr.T("Contabot: saldo previsto en negativo"), body.ToString().TrimEnd(), "home"), ct) == 0) return 0;

        await log.MarkSentAsync(fresh.Select(a => new ReminderMark(a.Key, a.FirstNegative.AddDays(3))).ToList(), today, ct);
        return fresh.Count;
    }
}

internal sealed class SendWeeklySummaryHandler(
    IFinanceQueries finance, IBudgetQueries budgets, PaymentSchedule schedule, INotifier notifier, IReminderLog log,
    INotificationPreferences preferences, TimeProvider clock)
    : ICommandHandler<SendWeeklySummaryCommand, int>
{
    public async Task<Result<int>> HandleAsync(SendWeeklySummaryCommand command, CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        if (today.DayOfWeek != DayOfWeek.Monday) return 0;
        if (!await preferences.IsEnabledAsync(NotificationType.WeeklySummary, ct)) return 0;

        var week = $"{System.Globalization.ISOWeek.GetYear(today.ToDateTime(TimeOnly.MinValue))}W{System.Globalization.ISOWeek.GetWeekOfYear(today.ToDateTime(TimeOnly.MinValue)):00}";
        var key = $"reminder:summary:{week}";
        if ((await log.SentAsync([key], ct)).Contains(key)) return 0;

        var message = await ComposeAsync(today, ct);
        if (await notifier.NotifyAsync(message, ct) == 0) return 0;

        await log.MarkSentAsync([new ReminderMark(key, today.AddDays(21))], today, ct);
        return 1;
    }

    private async Task<NotificationMessage> ComposeAsync(DateOnly today, CancellationToken ct)
    {
        var from = today.AddDays(-7);
        var to = today.AddDays(-1);
        var body = new StringBuilder();

        var currencies = (await finance.GetOwnAccountsAsync(ct)).Where(a => a.IsActive).Select(a => a.Currency).Distinct().Order().ToList();
        foreach (var currency in currencies)
        {
            if (body.Length > 0) body.AppendLine();
            await AppendCurrencyAsync(body, currency, today, ct);
        }

        var upcoming = (await schedule.RecurringAsync(today, Enumerable.Range(0, 8), ct))
            .Concat(await schedule.CardsAsync(today, Enumerable.Range(0, 8), ct)).OrderBy(d => d.Date).ThenBy(d => d.Name).ToList();
        if (upcoming.Count > 0)
        {
            body.AppendLine().AppendLine(Tr.T("PRÓXIMOS 7 DÍAS"));
            foreach (var d in upcoming) body.AppendLine($"• {Text.Day(d.Date)} — {d.Name}: {Text.Amount(d.Amount, d.Currency)}");
        }

        var month = new DateOnly(today.Year, today.Month, 1);
        var near = new List<string>();
        foreach (var currency in await budgets.CurrenciesAsync(ct))
            near.AddRange((await budgets.GetAsync(month, currency, ct)).Budgets
                .Where(b => b.Limit > 0 && b.Spent * 100 >= b.Limit * PaymentReminderRules.BudgetWarnPercent)
                .Select(b => $"{b.Category} {Math.Round(b.Spent * 100 / b.Limit)} %"));
        if (near.Count > 0) body.AppendLine().AppendLine(Tr.T("PRESUPUESTOS AL LÍMITE: ") + string.Join(" · ", near));

        return new NotificationMessage(Tr.T("Contabot: resumen de la semana ({0}–{1})", from.Day, to.ToString("d MMM", CultureInfo.CurrentCulture)), body.ToString().TrimEnd(), "home");
    }

    private async Task AppendCurrencyAsync(StringBuilder body, string currency, DateOnly today, CancellationToken ct)
    {
        var from = today.AddDays(-7);
        var movements = await finance.GetTransactionsAsync(new TransactionFilter(today.AddDays(-14), today.AddDays(-1), Take: 5000, Currency: currency), ct);
        var thisWeek = movements.Where(t => t.Date >= from).ToList();
        var expenses = thisWeek.Where(t => t.Type == TransactionType.Expense).ToList();
        var spent = expenses.Sum(t => t.Amount);
        var spentBefore = movements.Where(t => t.Date < from && t.Type == TransactionType.Expense).Sum(t => t.Amount);
        var earned = thisWeek.Where(t => t.Type == TransactionType.Income).Sum(t => t.Amount);
        var netWorth = (await finance.GetDashboardAsync(today, currency, ct)).NetWorth;

        body.AppendLine(currency);
        body.AppendLine(Tr.T("Gastos: {0}{1}", Text.Amount(spent, currency), Versus(spent, spentBefore)));
        body.AppendLine(Tr.T("Ingresos: {0}", Text.Amount(earned, currency)));

        var top = expenses.GroupBy(t => t.CategoryName ?? Tr.T("Sin categoría")).Select(g => (Name: g.Key, Total: g.Sum(t => t.Amount)))
            .OrderByDescending(g => g.Total).Take(3).ToList();
        if (top.Count > 0) body.AppendLine(Tr.T("Más gastado en: ") + string.Join(" · ", top.Select(t => $"{t.Name} {Text.Amount(t.Total, currency)}")));
        body.AppendLine(Tr.T("Patrimonio: {0}", Text.Amount(netWorth, currency)));
    }

    private static string Versus(decimal now, decimal before)
    {
        if (before <= 0) return string.Empty;
        var sign = now >= before ? "+" : "−";
        return Tr.T(" ({0}{1} % vs. semana anterior)", sign, Math.Round(Math.Abs(now - before) * 100 / before));
    }
}
