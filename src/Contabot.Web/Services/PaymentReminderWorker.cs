using Contabot.Application.Abstractions;
using Contabot.Application.Notifications;

namespace Contabot.Web.Services;

/// <summary>
/// Envía los avisos programados: pagos y tarjetas (5, 3 y 1 días antes y el día), presupuestos (80 % y 100 %) y el resumen
/// semanal de los lunes. Corre cada hora y solo actúa a partir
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
            await NotificationCulture.ApplyAsync(scope.ServiceProvider);
            var sent = 0;
            sent += await RunAsync<SendPaymentRemindersCommand>(scope, new SendPaymentRemindersCommand(), ct);
            sent += await RunAsync<SendBudgetAlertsCommand>(scope, new SendBudgetAlertsCommand(), ct);
            sent += await RunAsync<SendCashFlowAlertsCommand>(scope, new SendCashFlowAlertsCommand(), ct);
            sent += await RunAsync<SendWeeklySummaryCommand>(scope, new SendWeeklySummaryCommand(), ct);
            if (sent > 0) logger.LogInformation("Avisos: {Count} enviados.", sent);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* apagado */ }
        catch (Exception ex)
        {
            logger.LogError(ex, "Avisos: falló la ejecución periódica.");
        }
    }

    private async Task<int> RunAsync<TCommand>(AsyncServiceScope scope, TCommand command, CancellationToken ct)
    {
        var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<TCommand, int>>();
        var result = await handler.HandleAsync(command, ct);
        if (result.IsFailure) logger.LogWarning("{Command}: {Error}", typeof(TCommand).Name, result.Error!.Message);
        return result.IsSuccess ? result.Value : 0;
    }
}
