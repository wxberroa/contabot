using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Domain.Recurring;

public readonly record struct RecurringTransactionId(Guid Value)
{
    public static RecurringTransactionId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

public enum Frequency
{
    Weekly,
    Monthly,
    Yearly,
}

/// <summary>Calendario de una repetición. El día del mes se toma de la fecha ancla, ajustado a meses cortos.</summary>
public static class Recurrence
{
    /// <summary>Siguiente ocurrencia después de <paramref name="current"/>, sin deriva (31 ene → 28 feb → 31 mar).</summary>
    public static DateOnly Next(Frequency frequency, DateOnly anchor, DateOnly current) => frequency switch
    {
        Frequency.Weekly => current.AddDays(7),
        Frequency.Monthly => Clamp(current.Year, current.Month, anchor.Day, addMonths: 1),
        Frequency.Yearly => Clamp(current.Year + 1, anchor.Month, anchor.Day, addMonths: 0),
        _ => throw new ArgumentOutOfRangeException(nameof(frequency)),
    };

    /// <summary>Primera ocurrencia que cae en <paramref name="from"/> o después.</summary>
    public static DateOnly FirstOnOrAfter(Frequency frequency, DateOnly anchor, DateOnly current, DateOnly from)
    {
        var next = current;
        // Límite de seguridad: nunca más de ~20 años de semanas.
        for (var i = 0; next < from && i < 1100; i++) next = Next(frequency, anchor, next);
        return next;
    }

    /// <summary>Fechas de la repetición entre <paramref name="from"/> y <paramref name="to"/> (ambas incluidas), desde su ancla.</summary>
    public static IEnumerable<DateOnly> Occurrences(Frequency frequency, DateOnly anchor, DateOnly from, DateOnly to)
    {
        var date = anchor;
        // Límite de seguridad: no se recorren más de ~90 años de ocurrencias mensuales.
        for (var i = 0; date <= to && i < 5000; i++)
        {
            if (date >= from) yield return date;
            date = Next(frequency, anchor, date);
        }
    }

    private static DateOnly Clamp(int year, int month, int day, int addMonths)
    {
        var first = new DateOnly(year, month, 1).AddMonths(addMonths);
        return new DateOnly(first.Year, first.Month, Math.Min(day, DateTime.DaysInMonth(first.Year, first.Month)));
    }
}

/// <summary>
/// Plantilla de un movimiento que se repite (alquiler, suscripciones, nómina…). Las ocurrencias vencidas se convierten en
/// movimientos reales; si una falla (p. ej. la cuenta empieza después) se pausa con el motivo, sin perder las ya creadas.
/// </summary>
public sealed class RecurringTransaction : AggregateRoot<RecurringTransactionId>
{
    /// <summary>Tope de ocurrencias por ejecución: evita inundar de movimientos si la fecha inicial está muy atrás.</summary>
    public const int MaxCatchUp = 366;
    public const int MaxDescriptionLength = 200;

    public string Description { get; private set; } = string.Empty;
    public Money Amount { get; private set; } = Money.Zero(Currency.Eur);
    public AccountId SourceAccountId { get; private set; }
    public AccountId DestinationAccountId { get; private set; }
    public CategoryId? CategoryId { get; private set; }
    public Frequency Frequency { get; private set; }
    public TransactionType Type { get; private set; }

    /// <summary>Fecha que fija el día del mes/año de cada ocurrencia.</summary>
    public DateOnly Anchor { get; private set; }
    public DateOnly NextDue { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public bool IsActive { get; private set; } = true;

    /// <summary>Motivo por el que se pausó sola; vacío si todo va bien.</summary>
    public string? LastError { get; private set; }

    private RecurringTransaction() { }

    public static RecurringTransaction Create(
        string? description, Money amount, Account source, Account destination, CategoryId? categoryId,
        Frequency frequency, DateOnly firstDate, DateOnly? endDate)
    {
        var item = new RecurringTransaction { Id = RecurringTransactionId.New() };
        item.Apply(description, amount, source, destination, categoryId, frequency, firstDate, endDate);
        item.Type = Transaction.DeduceType(source, destination);
        return item;
    }

    /// <summary>Cambia la plantilla. El tipo no cambia; la próxima fecha y el calendario se rehacen desde <paramref name="nextDue"/>.</summary>
    public void Amend(
        string? description, Money amount, Account source, Account destination, CategoryId? categoryId,
        Frequency frequency, DateOnly nextDue, DateOnly? endDate)
    {
        if (Transaction.DeduceType(source, destination) != Type)
            throw new DomainException("No se puede cambiar el tipo de un movimiento recurrente: elimínalo y créalo de nuevo.");
        if (amount.Currency != Amount.Currency)
            throw new DomainException("No se puede cambiar la moneda de un movimiento recurrente.");
        Apply(description, amount, source, destination, categoryId, frequency, nextDue, endDate);
    }

    private void Apply(
        string? description, Money amount, Account source, Account destination, CategoryId? categoryId,
        Frequency frequency, DateOnly firstDate, DateOnly? endDate)
    {
        Transaction.Validate(firstDate, amount, source, destination);
        var clean = (description ?? string.Empty).Trim();
        if (clean.Length > MaxDescriptionLength)
            throw new DomainException("La descripción admite como máximo {0} caracteres.", MaxDescriptionLength);
        if (endDate is { } end && end < firstDate)
            throw new DomainException("La fecha final no puede ser anterior a la primera.");

        Description = clean;
        Amount = amount;
        SourceAccountId = source.Id;
        DestinationAccountId = destination.Id;
        CategoryId = categoryId;
        Frequency = frequency;
        Anchor = firstDate;
        NextDue = firstDate;
        EndDate = endDate;
        IsActive = true;
        LastError = null;
    }

    public bool IsDue(DateOnly today) => IsActive && NextDue <= today;

    /// <summary>
    /// Crea los movimientos de las ocurrencias vencidas hasta <paramref name="today"/> y avanza el calendario.
    /// Termina sola al pasar la fecha final; se pausa con <see cref="LastError"/> si una ocurrencia no es válida.
    /// </summary>
    public IReadOnlyList<Transaction> GenerateDue(DateOnly today, Account source, Account destination)
    {
        if (source.Id != SourceAccountId || destination.Id != DestinationAccountId)
            throw new DomainException("Las cuentas no corresponden a este movimiento recurrente.");

        var created = new List<Transaction>();
        while (IsActive && NextDue <= today && created.Count < MaxCatchUp)
        {
            try
            {
                var occurrence = Transaction.Record(NextDue, Description, Amount, source, destination, CategoryId);
                occurrence.LinkToRecurring(Id.Value);
                created.Add(occurrence);
            }
            catch (DomainException ex)
            {
                IsActive = false;
                LastError = $"{NextDue:dd/MM/yyyy}: {ex.Message}";
                break;
            }

            NextDue = Recurrence.Next(Frequency, Anchor, NextDue);
            if (EndDate is { } end && NextDue > end) IsActive = false; // terminó: nada más que generar
        }
        return created;
    }

    /// <summary>Se salta la próxima ocurrencia (no crea el movimiento) y el calendario sigue con la siguiente.</summary>
    public void SkipNext()
    {
        if (!IsActive) throw new DomainException("Reanuda el movimiento recurrente antes de saltar una fecha.");
        NextDue = Recurrence.Next(Frequency, Anchor, NextDue);
        if (EndDate is { } end && NextDue > end) IsActive = false; // era la última: termina
    }

    public void Pause() => IsActive = false;

    /// <summary>Reanuda sin recuperar lo que se saltó: la próxima ocurrencia es la primera desde hoy.</summary>
    public void Resume(DateOnly today)
    {
        if (EndDate is { } end && end < today)
            throw new DomainException("Ya pasó la fecha final: edita la fecha final para reanudarlo.");
        NextDue = Recurrence.FirstOnOrAfter(Frequency, Anchor, NextDue, today);
        IsActive = true;
        LastError = null;
    }
}

public interface IRecurringTransactionRepository
{
    Task<RecurringTransaction?> GetAsync(RecurringTransactionId id, CancellationToken ct = default);
    Task<IReadOnlyList<RecurringTransaction>> ListDueAsync(DateOnly today, CancellationToken ct = default);
    void Add(RecurringTransaction item);
    void Remove(RecurringTransaction item);
}
