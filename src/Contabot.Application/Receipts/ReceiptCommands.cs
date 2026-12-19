using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Receipts;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Receipts;

public sealed record AttachReceiptCommand(TransactionId TransactionId, string? FileName, byte[] Content);

public sealed record RemoveReceiptCommand(ReceiptId ReceiptId);

internal sealed class AttachReceiptHandler(
    ITransactionRepository transactions,
    IReceiptRepository receipts,
    IUnitOfWork uow,
    TimeProvider clock)
    : ICommandHandler<AttachReceiptCommand, ReceiptId>
{
    public Task<Result<ReceiptId>> HandleAsync(AttachReceiptCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<ReceiptId>(async () =>
        {
            var transaction = await transactions.GetAsync(c.TransactionId, ct);
            if (transaction is null) return Error.NotFound("El movimiento no existe.");

            if (await receipts.CountForAsync(c.TransactionId, ct) >= Receipt.MaxPerTransaction)
                return Error.Validation("Un gasto admite como máximo {0} comprobantes.", Receipt.MaxPerTransaction);

            var receipt = Receipt.Attach(transaction, c.FileName, c.Content, clock.GetUtcNow());
            receipts.Add(receipt);
            await uow.SaveChangesAsync(ct);
            return receipt.Id;
        });
}

internal sealed class RemoveReceiptHandler(IReceiptRepository receipts, IUnitOfWork uow)
    : ICommandHandler<RemoveReceiptCommand, ReceiptId>
{
    public async Task<Result<ReceiptId>> HandleAsync(RemoveReceiptCommand c, CancellationToken ct = default)
    {
        var receipt = await receipts.GetAsync(c.ReceiptId, ct);
        if (receipt is null) return Error.NotFound("El comprobante no existe.");

        receipts.Remove(receipt);
        await uow.SaveChangesAsync(ct);
        return c.ReceiptId;
    }
}
