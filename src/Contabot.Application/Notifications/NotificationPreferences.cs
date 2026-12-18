using Contabot.Application.Abstractions;

namespace Contabot.Application.Notifications;

/// <summary>Avisos que Contabot envía por su cuenta. Cada uno se activa o desactiva por separado.</summary>
public enum NotificationType
{
    /// <summary>Pagos recurrentes y suscripciones: 5, 3 y 1 días antes y el día del pago.</summary>
    PaymentReminders = 0,
    /// <summary>Fecha límite de pago de las tarjetas de crédito con deuda: 5, 3 y 1 días antes y el día.</summary>
    CardDueDates = 1,
    /// <summary>Presupuestos de categoría al llegar al 80 % y al 100 % del límite del mes.</summary>
    BudgetAlerts = 2,
    /// <summary>Resumen de la semana anterior, los lunes.</summary>
    WeeklySummary = 3,
    /// <summary>El dinero disponible previsto en los próximos 30 días queda por debajo de cero.</summary>
    CashFlowAlerts = 4,
}

public static class NotificationTypes
{
    /// <summary>Los avisos de dinero que vence o se agota están activos desde el principio; el resumen es opt-in.</summary>
    public static bool DefaultEnabled(NotificationType type) => type != NotificationType.WeeklySummary;
}

/// <summary>Preferencias de avisos del hogar.</summary>
public interface INotificationPreferences
{
    Task<bool> IsEnabledAsync(NotificationType type, CancellationToken ct = default);
    Task SetEnabledAsync(NotificationType type, bool enabled, CancellationToken ct = default);
}

[RequiresRole(AppRole.Admin)]
public sealed record SetNotificationEnabledCommand(NotificationType Type, bool Enabled);

internal sealed class SetNotificationEnabledHandler(INotificationPreferences preferences)
    : ICommandHandler<SetNotificationEnabledCommand, bool>
{
    public async Task<Result<bool>> HandleAsync(SetNotificationEnabledCommand c, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(c.Type)) return Error.Validation("Tipo de aviso no válido.");
        await preferences.SetEnabledAsync(c.Type, c.Enabled, ct);
        return c.Enabled;
    }
}
