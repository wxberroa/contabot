using Contabot.Application.Abstractions;
using Contabot.Application.Recurring;
using Contabot.Application.Transactions;

namespace Contabot.Web.Services;

/// <summary>
/// Convierte en movimientos reales las repeticiones vencidas: al arrancar y después cada media hora.
/// Un fallo en una vuelta no detiene el servicio; se registra y se reintenta en la siguiente.
/// </summary>
public sealed class RecurringWorker(IServiceScopeFactory scopes, ILogger<RecurringWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Margen para que las migraciones del arranque terminen antes de la primera consulta.
        try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            await RunOnceAsync(stoppingToken);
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
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<ProcessDueRecurringCommand, int>>();
            var result = await handler.HandleAsync(new ProcessDueRecurringCommand(), ct);

            if (result.IsFailure) logger.LogWarning("Recurrentes: {Error}", result.Error!.Message);
            else if (result.Value > 0)
                logger.LogInformation("Recurrentes: {Count} movimientos creados.", result.Value);

            var purge = scope.ServiceProvider.GetRequiredService<ICommandHandler<PurgeExpiredTrashCommand, int>>();
            var purged = await purge.HandleAsync(new PurgeExpiredTrashCommand(), ct);
            var expired = purged.IsSuccess ? purged.Value : 0;
            if (expired > 0 && logger.IsEnabled(LogLevel.Information)) logger.LogInformation("Papelera: {Count} movimientos caducados borrados.", expired);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* apagado */ }
        catch (Exception ex)
        {
            logger.LogError(ex, "Recurrentes: falló la ejecución periódica.");
        }
    }
}
