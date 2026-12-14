using Contabot.Application.Abstractions;
using Contabot.Application.Notifications;

namespace Contabot.Web.Services;

/// <summary>
/// Envía los recordatorios de día de pago (5, 3 y 1 días antes, y el propio día). Corre cada hora y solo actúa a partir
/// de las <see cref="PaymentReminderRules.SendFromHour"/> h locales; lo ya avisado se anota y no se repite.
/// </summary>
public sealed class PaymentReminderWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<PaymentReminderWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Margen para que las migraciones del arranque terminen antes de la primera consulta.
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            if (clock.GetLocalNow().Hour >= PaymentReminderRules.SendFromHour) await RunOnceAsync(stoppingToken);
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<SystemActorFlag>().Enable(); // proceso interno, no una persona
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<SendPaymentRemindersCommand, int>>();
            var result = await handler.HandleAsync(new SendPaymentRemindersCommand(), ct);

            if (result.IsFailure) logger.LogWarning("Recordatorios: {Error}", result.Error!.Message);
            else if (result.Value > 0) logger.LogInformation("Recordatorios: {Count} pagos avisados.", result.Value);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* apagado */ }
        catch (Exception ex)
        {
            logger.LogError(ex, "Recordatorios: falló la ejecución periódica.");
        }
    }
}
