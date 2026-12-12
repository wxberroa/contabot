using Contabot.Domain.Receipts;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Queries;

/// <summary>Metadatos de un comprobante: nunca incluye los bytes, que se piden solo al abrirlo.</summary>
public sealed record ReceiptDto(ReceiptId Id, string FileName, string ContentType, int Size, DateTimeOffset UploadedAt);

public sealed record ReceiptFileDto(string FileName, string ContentType, byte[] Content);

public interface IReceiptQueries
{
    Task<IReadOnlyList<ReceiptDto>> ListAsync(TransactionId transactionId, CancellationToken ct = default);
    Task<ReceiptFileDto?> GetFileAsync(ReceiptId id, CancellationToken ct = default);
}
