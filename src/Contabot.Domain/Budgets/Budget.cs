using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Budgets;

public readonly record struct BudgetId(Guid Value)
{
    public static BudgetId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

/// <summary>
/// Límite mensual de gasto de una categoría. Se repite cada mes; lo gastado se calcula siempre desde los movimientos,
/// nunca se guarda. Un presupuesto es de una sola moneda (no hay conversión entre divisas).
/// </summary>
public sealed class Budget : AggregateRoot<BudgetId>
{
    public CategoryId CategoryId { get; private set; }
    public Money Limit { get; private set; } = Money.Zero(Currency.Eur);

    private Budget() { }

    public static Budget Create(CategoryId categoryId, Money limit)
    {
        var budget = new Budget { Id = BudgetId.New(), CategoryId = categoryId };
        budget.ChangeLimit(limit);
        return budget;
    }

    public void ChangeLimit(Money limit)
    {
        if (!limit.IsPositive) throw new DomainException("El presupuesto debe ser mayor que cero.");
        Limit = limit;
    }
}

public interface IBudgetRepository
{
    Task<Budget?> GetAsync(BudgetId id, CancellationToken ct = default);
    /// <summary>El presupuesto de esa categoría (a lo sumo uno por categoría y moneda).</summary>
    Task<Budget?> FindAsync(CategoryId categoryId, Currency currency, CancellationToken ct = default);
    void Add(Budget budget);
    void Remove(Budget budget);
}
