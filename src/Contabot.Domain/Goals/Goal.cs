using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Goals;

public readonly record struct GoalId(Guid Value)
{
    public static GoalId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

/// <summary>
/// Meta de ahorro: un monto que quieres juntar, con fecha límite opcional. Hay dos formas de medir lo ahorrado:
/// <list type="bullet">
/// <item><b>Cuenta asociada</b>: lo ahorrado es el saldo de esa cuenta (típico de una cuenta de ahorro dedicada a la meta).</item>
/// <item><b>Manual</b>: sin cuenta, lo ahorrado es lo que vas anotando con <see cref="Contribute"/>.</item>
/// </list>
/// El avance se calcula al consultar; nunca se guarda una copia del saldo.
/// </summary>
public sealed class Goal : AggregateRoot<GoalId>
{
    public const int MaxNameLength = 80;

    public string Name { get; private set; } = string.Empty;
    public Money Target { get; private set; } = Money.Zero(Currency.Eur);
    public DateOnly? TargetDate { get; private set; }
    /// <summary>Cuenta cuyo saldo mide el avance. <c>null</c> = manual.</summary>
    public AccountId? AccountId { get; private set; }
    /// <summary>Lo anotado a mano; solo cuenta si no hay cuenta asociada.</summary>
    public Money Saved { get; private set; } = Money.Zero(Currency.Eur);
    public bool IsArchived { get; private set; }

    private Goal() { }

    public static Goal Create(string name, Money target, DateOnly? targetDate, AccountId? accountId)
    {
        var goal = new Goal { Id = GoalId.New(), Saved = Money.Zero(target.Currency) };
        goal.Rename(name);
        goal.ChangeTarget(target, targetDate);
        goal.AccountId = accountId;
        return goal;
    }

    public void Rename(string name)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0) throw new DomainException("La meta necesita un nombre.");
        if (clean.Length > MaxNameLength) throw new DomainException("El nombre admite como máximo {0} caracteres.", MaxNameLength);
        Name = clean;
    }

    public void ChangeTarget(Money target, DateOnly? targetDate)
    {
        if (!target.IsPositive) throw new DomainException("El monto de la meta debe ser mayor que cero.");
        if (Target.Currency != target.Currency && !Saved.IsZero)
            throw new DomainException("No se puede cambiar la moneda de una meta con ahorro anotado.");
        if (Target.Currency != target.Currency) Saved = Money.Zero(target.Currency);
        Target = target;
        TargetDate = targetDate;
    }

    public void LinkAccount(AccountId? accountId) => AccountId = accountId;

    /// <summary>Anota un aporte (positivo) o una retirada (negativo) en la meta manual. No puede quedar por debajo de cero.</summary>
    public void Contribute(Money delta)
    {
        if (AccountId is not null) throw new DomainException("El avance de esta meta sale del saldo de su cuenta: mueve el dinero en la cuenta.");
        if (delta.Currency != Target.Currency) throw new DomainException("El aporte debe estar en la moneda de la meta.");
        if (delta.IsZero) throw new DomainException("El aporte no puede ser cero.");
        var next = Saved + delta;
        if (next.IsNegative) throw new DomainException("No puedes retirar más de lo que has ahorrado en la meta.");
        Saved = next;
    }

    public void Archive() => IsArchived = true;
    public void Restore() => IsArchived = false;
}

public interface IGoalRepository
{
    Task<Goal?> GetAsync(GoalId id, CancellationToken ct = default);
    Task<Goal?> FindByNameAsync(string name, CancellationToken ct = default);
    void Add(Goal goal);
    void Remove(Goal goal);
}

/// <summary>Cuentas del avance de una meta: lo que falta, los meses que quedan y lo que hay que apartar cada mes.</summary>
public static class GoalMath
{
    /// <summary>Meses que quedan hasta la fecha (al menos 1 mientras no haya pasado); 0 si ya pasó.</summary>
    public static int MonthsLeft(DateOnly today, DateOnly targetDate)
    {
        if (targetDate < today) return 0;
        var months = (targetDate.Year - today.Year) * 12 + targetDate.Month - today.Month;
        if (targetDate.Day > today.Day) months++; // el mes en curso no está completo: cuenta como un mes más
        return Math.Max(months, 1);
    }

    /// <summary>Lo que hay que ahorrar cada mes para llegar a tiempo; <c>null</c> sin fecha, ya cumplida o con la fecha vencida.</summary>
    public static decimal? MonthlyNeeded(decimal remaining, DateOnly? targetDate, DateOnly today)
    {
        if (remaining <= 0 || targetDate is not { } date) return null;
        var months = MonthsLeft(today, date);
        return months == 0 ? null : Math.Round(remaining / months, 2, MidpointRounding.AwayFromZero);
    }
}
