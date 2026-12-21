using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Budgets;

public readonly record struct BudgetId(Guid Value)
{
    public static BudgetId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

/// <summary>Límite de un mes concreto que sustituye al límite habitual (p. ej. diciembre con más gasto).</summary>
public sealed class BudgetMonthLimit
{
    public DateOnly Month { get; private set; }
    public decimal Amount { get; private set; }

    private BudgetMonthLimit() { }

    internal BudgetMonthLimit(DateOnly month, decimal amount)
    {
        Month = month;
        Amount = amount;
    }

    internal void Change(decimal amount) => Amount = amount;
}

/// <summary>
/// Límite mensual de gasto de una categoría. Se repite cada mes, salvo los meses con un límite propio; lo gastado se
/// calcula siempre desde los movimientos, nunca se guarda. Con <see cref="Rollover"/>, lo que sobra (o se pasa) de cada
/// mes se suma al siguiente, contando desde <see cref="StartMonth"/>. Un presupuesto es de una sola moneda.
/// </summary>
public sealed class Budget : AggregateRoot<BudgetId>
{
    private readonly List<BudgetMonthLimit> _monthLimits = [];

    public CategoryId CategoryId { get; private set; }
    public Money Limit { get; private set; } = Money.Zero(Currency.Eur);

    /// <summary>Si lo que sobra o se pasa de un mes se arrastra al siguiente.</summary>
    public bool Rollover { get; private set; }

    /// <summary>Primer mes (día 1) desde el que cuenta el arrastre: no se arrastra nada anterior a que existiera el presupuesto.</summary>
    public DateOnly StartMonth { get; private set; }

    public IReadOnlyList<BudgetMonthLimit> MonthLimits => _monthLimits;

    private Budget() { }

    public static Budget Create(CategoryId categoryId, Money limit, DateOnly? startMonth = null, bool rollover = false)
    {
        var budget = new Budget
        {
            Id = BudgetId.New(),
            CategoryId = categoryId,
            Rollover = rollover,
            StartMonth = FirstOfMonth(startMonth ?? DateOnly.FromDateTime(DateTime.UtcNow)),
        };
        budget.ChangeLimit(limit);
        return budget;
    }

    public void ChangeLimit(Money limit)
    {
        if (!limit.IsPositive) throw new DomainException("El presupuesto debe ser mayor que cero.");
        Limit = limit;
    }

    public void SetRollover(bool rollover) => Rollover = rollover;

    /// <summary>El límite que vale en ese mes: el propio del mes si lo tiene y, si no, el habitual.</summary>
    public decimal LimitFor(DateOnly month)
    {
        var first = FirstOfMonth(month);
        return _monthLimits.FirstOrDefault(m => m.Month == first)?.Amount ?? Limit.Amount;
    }

    public bool HasMonthLimit(DateOnly month) => _monthLimits.Any(m => m.Month == FirstOfMonth(month));

    /// <summary>Fija un límite solo para ese mes (no cambia el habitual).</summary>
    public void SetMonthLimit(DateOnly month, decimal amount)
    {
        if (amount <= 0) throw new DomainException("El presupuesto debe ser mayor que cero.");
        var first = FirstOfMonth(month);
        if (_monthLimits.FirstOrDefault(m => m.Month == first) is { } existing) existing.Change(amount);
        else _monthLimits.Add(new BudgetMonthLimit(first, amount));
    }

    /// <summary>Quita el límite propio de ese mes: vuelve a valer el habitual.</summary>
    public bool ClearMonthLimit(DateOnly month)
    {
        var first = FirstOfMonth(month);
        return _monthLimits.RemoveAll(m => m.Month == first) > 0;
    }

    public static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);
}

public interface IBudgetRepository
{
    Task<Budget?> GetAsync(BudgetId id, CancellationToken ct = default);
    /// <summary>El presupuesto de esa categoría (a lo sumo uno por categoría y moneda).</summary>
    Task<Budget?> FindAsync(CategoryId categoryId, Currency currency, CancellationToken ct = default);
    /// <summary>Todos los presupuestos de una moneda.</summary>
    Task<IReadOnlyList<Budget>> ListAsync(Currency currency, CancellationToken ct = default);
    void Add(Budget budget);
    void Remove(Budget budget);
}
