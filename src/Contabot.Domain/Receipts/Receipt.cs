using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Domain.Receipts;

public readonly record struct ReceiptId(Guid Value)
{
    public static ReceiptId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

/// <summary>
/// Comprobante (foto o PDF de la factura) de un gasto. Es un agregado propio —no una colección dentro de
/// <see cref="Transaction"/>— para que cargar o listar movimientos nunca arrastre los bytes del archivo.
/// </summary>
public sealed class Receipt : AggregateRoot<ReceiptId>
{
    public const int MaxBytes = 10 * 1024 * 1024;
    public const int MaxPerTransaction = 5;
    private const int MaxNameLength = 120;

    public TransactionId TransactionId { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public int Size { get; private set; }
    public byte[] Content { get; private set; } = [];
    public DateTimeOffset UploadedAt { get; private set; }

    private Receipt() { }

    public static Receipt Attach(Transaction transaction, string? fileName, byte[] content, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(content);

        if (transaction.Type != TransactionType.Expense)
            throw new DomainException("Solo los gastos admiten comprobante.");
        if (content.Length == 0)
            throw new DomainException("El archivo está vacío.");
        if (content.Length > MaxBytes)
            throw new DomainException("El archivo supera el máximo de {0} MB.", MaxBytes / 1024 / 1024);
        var contentType = ReceiptFormat.Detect(content)
            ?? throw new DomainException("Formato no admitido. Usa una foto (JPG, PNG, WebP, HEIC) o un PDF.");

        return new Receipt
        {
            Id = ReceiptId.New(),
            TransactionId = transaction.Id,
            FileName = CleanName(fileName, contentType),
            ContentType = contentType,
            Size = content.Length,
            Content = content,
            UploadedAt = now,
        };
    }

    /// <summary>Solo el nombre (sin rutas ni caracteres de control) y con la extensión que corresponde al contenido.</summary>
    private static string CleanName(string? fileName, string contentType)
    {
        var raw = (fileName ?? string.Empty).Replace('\\', '/');
        raw = raw[(raw.LastIndexOf('/') + 1)..];
        var name = new string(raw.Where(ch => !char.IsControl(ch) && ch != '"').ToArray()).Trim();
        var extension = ReceiptFormat.Extension(contentType);

        if (name.Length == 0) return "comprobante" + extension;
        if (!name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && !HasKnownExtension(name))
            name += extension;
        return name.Length <= MaxNameLength ? name : name[..MaxNameLength];
    }

    private static readonly string[] KnownExtensions = [".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".pdf"];

    private static bool HasKnownExtension(string name) =>
        KnownExtensions
            .Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
}

public interface IReceiptRepository
{
    Task<Receipt?> GetAsync(ReceiptId id, CancellationToken ct = default);
    Task<int> CountForAsync(TransactionId transactionId, CancellationToken ct = default);
    void Add(Receipt receipt);
    void Remove(Receipt receipt);
}
