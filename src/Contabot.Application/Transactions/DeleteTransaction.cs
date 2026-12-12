using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

public sealed record DeleteTransactionCommand(TransactionId TransactionId);

internal sealed class DeleteTransactionHandler(ITransactionRepository transactions, IUnitOfWork uow)
    : ICommandHandler<DeleteTransactionCommand, TransactionId>
{
    public async Task<Result<TransactionId>> HandleAsync(DeleteTransactionCommand c, CancellationToken ct = default)
    {
        var transaction = await transactions.GetAsync(c.TransactionId, ct);
        if (transaction is null) return Error.NotFound("El movimiento no existe.");

        transactions.Remove(transaction);
        await uow.SaveChangesAsync(ct);
        return c.TransactionId;
    }
}
