using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

/// <summary>Envía el movimiento a la papelera: se puede recuperar durante 30 días.</summary>
public sealed record DeleteTransactionCommand(TransactionId TransactionId);

internal sealed class DeleteTransactionHandler(ITransactionRepository transactions, IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<DeleteTransactionCommand, TransactionId>
{
    public async Task<Result<TransactionId>> HandleAsync(DeleteTransactionCommand c, CancellationToken ct = default)
    {
        var transaction = await transactions.GetAsync(c.TransactionId, ct);
        if (transaction is null) return Error.NotFound("El movimiento no existe.");

        transaction.MoveToTrash(clock.GetUtcNow());
        await uow.SaveChangesAsync(ct);
        return c.TransactionId;
    }
}
