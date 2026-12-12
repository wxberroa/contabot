using Contabot.Application.Queries;
using Contabot.Domain.Receipts;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

internal sealed class ReceiptQueries(ContabotDbContext db) : IReceiptQueries
{
    // La proyección deja fuera la columna Content: listar es barato aunque haya muchos archivos grandes.
    public async Task<IReadOnlyList<ReceiptDto>> ListAsync(TransactionId transactionId, CancellationToken ct = default) =>
        await db.Receipts.AsNoTracking()
            .Where(r => r.TransactionId == transactionId)
            .OrderBy(r => r.UploadedAt)
            .Select(r => new ReceiptDto(r.Id, r.FileName, r.ContentType, r.Size, r.UploadedAt))
            .ToListAsync(ct);

    public Task<ReceiptFileDto?> GetFileAsync(ReceiptId id, CancellationToken ct = default) =>
        db.Receipts.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new ReceiptFileDto(r.FileName, r.ContentType, r.Content))
            .FirstOrDefaultAsync(ct);
}
