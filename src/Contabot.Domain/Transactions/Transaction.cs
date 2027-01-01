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
    public const int MaxDescriptionLength = 250;
    public DateOnly Date { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public Money Amount { get; private set; } = Money.Zero(Currency.Eur);
    public AccountId SourceAccountId { get; private set; }
    public AccountId DestinationAccountId { get; private set; }
    public CategoryId? CategoryId { get; private set; }

    /// <summary>
    /// Solo en una transferencia entre cuentas propias de monedas distintas: lo que RECIBE el destino, en la moneda del destino
    /// (<see cref="Amount"/> es lo que SALE del origen, en la moneda del origen). La tasa es simplemente uno entre el otro.
    /// </summary>
    public decimal? DestinationAmount { get; private set; }

    /// <summary>Agrupa partes de un mismo pago (p. ej. capital + intereses de una cuota).</summary>
    public Guid? GroupId { get; private set; }

    /// <summary>Movimiento recurrente que lo generó, si vino de uno: permite corregir «todas» sus ocurrencias a la vez.</summary>
    public Guid? RecurringId { get; private set; }

    public TransactionType Type { get; private set; }

    /// <summary>Cuándo se envió a la papelera; null si está activo. Un movimiento en la papelera no cuenta en saldos ni informes.</summary>
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsTrashed => DeletedAt is not null;

    private Transaction() { }

    public static Transaction Record(
        DateOnly date,
        string? description,
        Money amount,
        Account source,
        Account destination,
        CategoryId? categoryId = null,
        Guid? groupId = null,
        decimal? destinationAmount = null)
    {
        Validate(date, amount, source, destination, destinationAmount);

        var transaction = new Transaction
        {
            Id = TransactionId.New(),
            Date = date,
            Description = Clean(description),
            Amount = amount,
            DestinationAmount = destinationAmount,
            SourceAccountId = source.Id,
            DestinationAccountId = destination.Id,
            CategoryId = categoryId,
            GroupId = groupId,
            Type = DeduceType(source, destination),
        };
        transaction.Raise(new TransactionRecorded(transaction.Id, transaction.Type, amount, date));
        return transaction;
    }

    /// <summary>Invariantes que debe cumplir un movimiento al crearse y también al modificarse.</summary>
    internal static void Validate(DateOnly date, Money amount, Account source, Account destination, decimal? destinationAmount = null)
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
        var converts = own.Count == 2 && source.Currency != destination.Currency;
        if (converts)
        {
            // Transferencia entre monedas: sale `amount` del origen y entra `destinationAmount` en el destino.
            if (amount.Currency != source.Currency)
                throw new DomainException("El importe que sale debe estar en la moneda de la cuenta de origen.");
            if (destinationAmount is not { } received || received <= 0)
                throw new DomainException("Indica cuánto recibe la cuenta de destino (o la tasa de cambio).");
            if (decimal.Round(received, 2) != received)
                throw new DomainException("Los importes admiten como máximo 2 decimales.");
        }
        else
        {
            if (own.Any(a => a.Currency != amount.Currency))
                throw new DomainException("El importe debe estar en la divisa de las cuentas.");
            if (destinationAmount is not null)
                throw new DomainException("Solo una transferencia entre cuentas de monedas distintas lleva importe de destino.");
        }

        foreach (var a in own)
            if (a.OpeningDate is { } opened && date < opened)
                throw new DomainException("«{0}» empieza el {1:dd/MM/yyyy}: no puede tener movimientos anteriores a esa fecha.", a.Name, opened);
    }

    /// <summary>
    /// Corrige el movimiento: mismas reglas que al crearlo. No cambia el tipo (gasto, ingreso, transferencia) ni la
    /// moneda; sí la fecha, el importe, el comercio/origen, las cuentas propias, la categoría y la descripción.
    /// </summary>
    public void Amend(DateOnly date, Money amount, string? description, CategoryId? categoryId, Account source, Account destination, decimal? destinationAmount = null)
    {
        Validate(date, amount, source, destination, destinationAmount);
        var text = Clean(description);
        if (DeduceType(source, destination) != Type)
            throw new DomainException("No se puede cambiar el tipo de un movimiento: elimínalo y créalo de nuevo.");
        if (amount.Currency != Amount.Currency)
            throw new DomainException("No se puede cambiar la moneda de un movimiento. Si cambias de cuenta, que sea de la misma moneda.");

        Date = date;
        Amount = amount;
        DestinationAmount = destinationAmount;
        Description = text;
        CategoryId = categoryId;
        SourceAccountId = source.Id;
        DestinationAccountId = destination.Id;
    }

    private static string Clean(string? description)
    {
        var text = (description ?? string.Empty).Trim();
        return text.Length <= MaxDescriptionLength
            ? text
            : throw new DomainException("La descripción admite como máximo {0} caracteres.", MaxDescriptionLength);
    }

    public static TransactionType DeduceType(Account source, Account destination) =>
        source.Group == AccountGroup.External ? TransactionType.Income
        : destination.Group == AccountGroup.External ? TransactionType.Expense
        : TransactionType.Transfer;

    /// <summary>Marca el movimiento como ocurrencia de un movimiento recurrente.</summary>
    public void LinkToRecurring(Guid recurringId) => RecurringId = recurringId;

    /// <summary>Lo envía a la papelera (reversible hasta que se vacíe o caduque).</summary>
    public void MoveToTrash(DateTimeOffset now) => DeletedAt ??= now;

    public void Restore() => DeletedAt = null;

    public void Recategorize(CategoryId? categoryId) => CategoryId = categoryId;

    public void Redescribe(string? description) => Description = Clean(description);

    public void Reschedule(DateOnly date) => Date = date;
}

/// <summary>Huella de un movimiento para reconocer duplicados al importar.</summary>
public sealed record TransactionKey(DateOnly Date, decimal Amount, AccountId Source, AccountId Destination, string Description);

public interface ITransactionRepository
{
    /// <summary>Huellas de los movimientos entre dos fechas (ambas incluidas).</summary>
    Task<IReadOnlyList<TransactionKey>> ListKeysAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<Transaction?> GetAsync(TransactionId id, CancellationToken ct = default);
    /// <summary>Los movimientos de la papelera que indiques, o todos si no indicas ninguno.</summary>
    Task<IReadOnlyList<Transaction>> ListTrashedAsync(IReadOnlyCollection<TransactionId>? ids = null, CancellationToken ct = default);
    /// <summary>Los de la papelera enviados antes de <paramref name="cutoff"/>.</summary>
    Task<IReadOnlyList<Transaction>> ListTrashedBeforeAsync(DateTimeOffset cutoff, CancellationToken ct = default);
    /// <summary>Varios movimientos a la vez (los que no existan se omiten).</summary>
    Task<IReadOnlyList<Transaction>> ListAsync(IReadOnlyCollection<TransactionId> ids, CancellationToken ct = default);
    /// <summary>Los movimientos que generó un movimiento recurrente.</summary>
    Task<IReadOnlyList<Transaction>> ListByRecurringAsync(Guid recurringId, CancellationToken ct = default);
    /// <summary>
    /// Categoría que ya usas para esa descripción, si hay una claramente dominante (al menos 2 veces y el doble que la siguiente).
    /// </summary>
    Task<CategoryId?> MostUsedCategoryAsync(string description, CancellationToken ct = default);
    /// <summary>Gastos e ingresos sin categoría, los más recientes primero, para poder categorizarlos.</summary>
    Task<IReadOnlyList<Transaction>> ListUncategorizedAsync(int take, CancellationToken ct = default);
    void Add(Transaction transaction);
    void Remove(Transaction transaction);
    /// <summary>Fecha del movimiento más antiguo de la cuenta (como origen o destino); null si no tiene ninguno.</summary>
    Task<DateOnly?> EarliestDateAsync(AccountId accountId, CancellationToken ct = default);
}
