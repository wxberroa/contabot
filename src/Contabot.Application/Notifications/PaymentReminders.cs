using System.Globalization;
using System.Text;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Notifications;

/// <summary>Preferencias de avisos del hogar. Hoy solo una: los recordatorios de día de pago (activos por defecto).</summary>
public interface INotificationPreferences
{
    Task<bool> PaymentRemindersEnabledAsync(CancellationToken ct = default);
    Task SetPaymentRemindersEnabledAsync(bool enabled, CancellationToken ct = default);
}

/// <summary>Recuerdos ya enviados, para no repetir un aviso si la aplicación se reinicia o el proceso corre varias veces al día.</summary>
public interface IReminderLog
{
    /// <summary>Claves, de las recibidas, que ya se enviaron.</summary>
    Task<IReadOnlySet<string>> SentAsync(IReadOnlyCollection<string> keys, CancellationToken ct = default);
    /// <summary>Anota las claves como enviadas y olvida las de hace más de una semana.</summary>
    Task MarkSentAsync(IReadOnlyCollection<string> keys, DateOnly today, CancellationToken ct = default);
}

[RequiresRole(AppRole.Admin)]
public sealed record SetPaymentRemindersCommand(bool Enabled);

/// <summary>
/// Avisa de los pagos recurrentes (suscripciones, alquiler, cuotas…) que vencen dentro de 5, 3 o 1 días, o que vencen hoy.
/// Devuelve cuántos recordatorios envió. Pensado para ejecutarse cada hora: no repite lo ya avisado.
/// </summary>
public sealed record SendPaymentRemindersCommand;

public static class PaymentReminderRules
{
    /// <summary>Días de antelación con aviso; 0 es el propio día del pago.</summary>
    public static readonly int[] DaysBefore = [5, 3, 1, 0];

    /// <summary>Hora local a partir de la cual se envían los avisos del día.</summary>
    public const int SendFromHour = 8;
}

internal sealed class SetPaymentRemindersHandler(INotificationPreferences preferences)
    : ICommandHandler<SetPaymentRemindersCommand, bool>
{
    public async Task<Result<bool>> HandleAsync(SetPaymentRemindersCommand c, CancellationToken ct = default)
    {
        await preferences.SetPaymentRemindersEnabledAsync(c.Enabled, ct);
        return c.Enabled;
    }
}

internal sealed class SendPaymentRemindersHandler(
    IRecurringQueries recurring, INotifier notifier, IReminderLog log, INotificationPreferences preferences, TimeProvider clock)
    : ICommandHandler<SendPaymentRemindersCommand, int>
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    public async Task<Result<int>> HandleAsync(SendPaymentRemindersCommand command, CancellationToken ct = default)
    {
        if (!await preferences.PaymentRemindersEnabledAsync(ct)) return 0;

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var due = await DueRemindersAsync(today, ct);
        if (due.Count == 0) return 0;

        var sent = await log.SentAsync(due.Select(d => d.Key).ToList(), ct);
        var fresh = due.Where(d => !sent.Contains(d.Key)).ToList();
        if (fresh.Count == 0) return 0;

        // Si ningún canal lo recibió (no hay configurados, o todos fallan) no se anota: se reintentará en la próxima vuelta.
        if (await notifier.NotifyAsync(Compose(fresh), ct) == 0) return 0;

        await log.MarkSentAsync(fresh.Select(d => d.Key).ToList(), today, ct);
        return fresh.Count;
    }

    private async Task<List<Reminder>> DueRemindersAsync(DateOnly today, CancellationToken ct)
    {
        var reminders = new List<Reminder>();
        foreach (var item in await recurring.ListAsync(ct))
        {
            if (!item.IsActive || item.Type == TransactionType.Income) continue;
            foreach (var days in PaymentReminderRules.DaysBefore)
            {
                var date = today.AddDays(days);
                if (item.EndDate is { } end && date > end) continue;
                // Se calcula desde el ancla (no desde «próximo vencimiento»): el día del pago el proceso de recurrentes
                // puede haber registrado ya el movimiento y adelantado esa fecha.
                if (Recurrence.Occurrences(item.Frequency, item.Anchor, date, date).Any())
                    reminders.Add(new Reminder($"reminder:{item.Id}:{date:yyyyMMdd}:{days}", days, date, item));
            }
        }
        return reminders;
    }

    internal static NotificationMessage Compose(IReadOnlyList<Reminder> reminders)
    {
        var body = new StringBuilder();
        foreach (var group in reminders.GroupBy(r => r.DaysBefore).OrderBy(g => g.Key))
        {
            if (body.Length > 0) body.AppendLine();
            body.AppendLine(Heading(group.Key, group.First().Date));
            foreach (var r in group.OrderBy(r => r.Item.Description))
                body.AppendLine($"• {Name(r.Item)} — {r.Item.Amount.ToString("N2", CultureInfo.InvariantCulture)} {r.Item.Currency}"
                                + (r.Item.Type == TransactionType.Transfer ? $" (a {r.Item.DestinationName})" : $" ({r.Item.SourceName})"));
        }

        var today = reminders.Any(r => r.DaysBefore == 0);
        var title = today ? "Contabot: tienes pagos hoy" : "Contabot: próximos pagos";
        return new NotificationMessage(title, body.ToString().TrimEnd());
    }

    private static string Name(RecurringDto item) =>
        string.IsNullOrWhiteSpace(item.Description) ? (item.CategoryName ?? "Pago") : item.Description;

    private static string Heading(int days, DateOnly date) => days switch
    {
        0 => "HOY",
        1 => $"MAÑANA ({date.ToString("ddd d MMM", Spanish)})",
        _ => $"EN {days} DÍAS ({date.ToString("ddd d MMM", Spanish)})",
    };

    internal sealed record Reminder(string Key, int DaysBefore, DateOnly Date, RecurringDto Item);
}
