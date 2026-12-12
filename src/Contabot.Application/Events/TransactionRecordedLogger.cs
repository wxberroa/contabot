using Contabot.Application.Abstractions;
using Contabot.Domain.Transactions;
using Microsoft.Extensions.Logging;

namespace Contabot.Application.Events;

/// <summary>Reacción de ejemplo a un evento de dominio. Aquí irán después avisos de presupuesto, etc.</summary>
internal sealed partial class TransactionRecordedLogger(ILogger<TransactionRecordedLogger> logger)
    : IDomainEventHandler<TransactionRecorded>
{
    public Task HandleAsync(TransactionRecorded e, CancellationToken ct = default)
    {
        LogRecorded(e.TransactionId.Value, e.Type, e.Amount.Amount, e.Amount.Currency.Code);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Movimiento {Id} registrado: {Type} de {Amount} {Currency}")]
    private partial void LogRecorded(Guid id, TransactionType type, decimal amount, string currency);
}
