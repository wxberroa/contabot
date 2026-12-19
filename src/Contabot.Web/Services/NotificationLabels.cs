using Contabot.Application.Notifications;
using Contabot.Domain.Notifications;

namespace Contabot.Web.Services;

public static class NotificationLabels
{
    public static string Kind(ChannelKind kind) => kind switch
    {
        ChannelKind.Smtp => Loc.Of("Correo (SMTP)"),
        ChannelKind.SmtpRelay => Loc.Of("Correo (SMTP relay)"),
        ChannelKind.Telegram => "Telegram",
        ChannelKind.Webhook => "Webhook",
        ChannelKind.App => Loc.Of("App Android"),
        _ => kind.ToString(),
    };

    public static string Name(NotificationType type) => type switch
    {
        NotificationType.PaymentReminders => Loc.Of("Recordatorio de día de pago"),
        NotificationType.CardDueDates => Loc.Of("Fecha límite de pago de tarjetas"),
        NotificationType.BudgetAlerts => Loc.Of("Presupuestos al 80 % y al 100 %"),
        NotificationType.WeeklySummary => Loc.Of("Resumen semanal"),
        NotificationType.CashFlowAlerts => Loc.Of("Saldo previsto en negativo"),
        _ => type.ToString(),
    };

    public static string Description(NotificationType type) => type switch
    {
        NotificationType.PaymentReminders =>
            Loc.OfF("Recurrentes y suscripciones (gastos y pagos; las cuotas de préstamo, si las tienes como recurrente): 5, 3 y 1 días antes y el propio día, desde las {0}:00.", PaymentReminderRules.SendFromHour),
        NotificationType.CardDueDates =>
            Loc.Of("Tarjetas con deuda: 5, 3 y 1 días antes de la fecha límite de pago y ese mismo día. Usa el día de corte y los días para pagar de cada tarjeta."),
        NotificationType.BudgetAlerts =>
            Loc.Of("Una vez por categoría y mes cuando el gasto llega al 80 % del límite y otra al alcanzarlo."),
        NotificationType.WeeklySummary =>
            Loc.Of("Los lunes: gastos e ingresos de la semana anterior, lo que más gastaste, patrimonio, pagos de los próximos 7 días y presupuestos al límite. Desactivado hasta que lo actives."),
        NotificationType.CashFlowAlerts =>
            Loc.Of("Si con lo ya programado (recurrentes, tarjetas y cuotas) tu dinero disponible quedaría por debajo de cero en los próximos 30 días. Un aviso por cada fecha en que ocurriría."),
        _ => string.Empty,
    };

    /// <summary>Resumen de a dónde envía, sin secretos.</summary>
    public static string Target(Application.Queries.NotificationChannelDto c) => c.Kind switch
    {
        ChannelKind.Smtp or ChannelKind.SmtpRelay =>
            $"{c.Settings.GetValueOrDefault(ChannelSettingKeys.Host)}:{c.Settings.GetValueOrDefault(ChannelSettingKeys.Port)} → {c.Settings.GetValueOrDefault(ChannelSettingKeys.To)}",
        ChannelKind.Telegram => Loc.OfF("Chat {0}", c.Settings.GetValueOrDefault(ChannelSettingKeys.ChatId)),
        ChannelKind.Webhook => Uri.TryCreate(c.Settings.GetValueOrDefault(ChannelSettingKeys.Url), UriKind.Absolute, out var u)
            ? $"{u.Scheme}://{u.Host}{(u.IsDefaultPort ? null : ":" + u.Port)}/…"
            : string.Empty,
        _ => string.Empty,
    };
}
