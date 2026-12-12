using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Transactions;

public readonly record struct TransactionId(Guid Value)
{
    public static TransactionId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

public enum TransactionType
{
    /// <summary>Entra dinero desde una fuente externa.</summary>
    Income,
    /// <summary>Sale dinero hacia un comercio o destino externo.</summary>
    Expense,
    /// <summary>Movimiento entre cuentas propias (pagar una tarjeta, amortizar un préstamo, ahorrar).</summary>
    Transfer,
}

public sealed record TransactionRecorded(TransactionId TransactionId, TransactionType Type, Money Amount, DateOnly Date)
    : IDomainEvent;

/// <summary>
/// Raíz del agregado Transacción: movimiento origen → destino con importe siempre positivo.
/// Referencia las cuentas por Id (otros agregados) y deduce su tipo de los grupos de las cuentas.
/// </summary>
public sealed class Transaction : AggregateRoot<TransactionId>
{
    public DateOnly Date { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public Money Amount { get; private set; } = Money.Zero(Currency.Eur);
    public AccountId SourceAccountId { get; private set; }
    public AccountId DestinationAccountId { get; private set; }
    public CategoryId? CategoryId { get; private set; }

    /// <summary>Agrupa partes de un mismo pago (p. ej. capital + intereses de una cuota).</summary>
    public Guid? GroupId { get; private set; }

    public TransactionType Type { get; private set; }

    private Transaction() { }

    public static Transaction Record(
        DateOnly date,
        string? description,
        Money amount,
        Account source,
        Account destination,
        CategoryId? categoryId = null,
        Guid? groupId = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);

        if (!amount.IsPositive)
            throw new DomainException("El importe debe ser mayor que cero. El sentido lo marcan origen y destino.");
        if (source.Id == destination.Id)
            throw new DomainException("Origen y destino no pueden ser la misma cuenta.");
        if (source.Group == AccountGroup.External && destination.Group == AccountGroup.External)
            throw new DomainException("Al menos una de las cuentas debe ser tuya.");
        if (source.Kind == AccountKind.Expense)
            throw new DomainException("Una cuenta de gasto solo puede ser destino.");
        if (destination.Kind == AccountKind.Revenue)
            throw new DomainException("Una cuenta de ingreso solo puede ser origen.");

        var own = new[] { source, destination }.Where(a => a.Group != AccountGroup.External).ToList();
        if (own.Any(a => a.Currency != amount.Currency))
            throw new DomainException("El importe debe estar en la divisa de las cuentas. Las conversiones no están soportadas todavía.");

        var transaction = new Transaction
        {
            Id = TransactionId.New(),
            Date = date,
            Description = (description ?? string.Empty).Trim(),
            Amount = amount,
            SourceAccountId = source.Id,
            DestinationAccountId = destination.Id,
            CategoryId = categoryId,
            GroupId = groupId,
            Type = DeduceType(source, destination),
        };
        transaction.Raise(new TransactionRecorded(transaction.Id, transaction.Type, amount, date));
        return transaction;
    }

    public static TransactionType DeduceType(Account source, Account destination) =>
        source.Group == AccountGroup.External ? TransactionType.Income
        : destination.Group == AccountGroup.External ? TransactionType.Expense
        : TransactionType.Transfer;

    public void Recategorize(CategoryId? categoryId) => CategoryId = categoryId;

    public void Redescribe(string? description) => Description = (description ?? string.Empty).Trim();

    public void Reschedule(DateOnly date) => Date = date;
}

public interface ITransactionRepository
{
    Task<Transaction?> GetAsync(TransactionId id, CancellationToken ct = default);
    void Add(Transaction transaction);
    void Remove(Transaction transaction);
}
