using Contabot.Domain.Budgets;
using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;
using Contabot.Domain.Accounts;

namespace Contabot.Application.Queries;

public sealed record RecurringDto(
    RecurringTransactionId Id,
    string Description,
    decimal Amount,
    string Currency,
    TransactionType Type,
    AccountId SourceAccountId,
    string SourceName,
    AccountId DestinationAccountId,
    string DestinationName,
    CategoryId? CategoryId,
    string? CategoryName,
    Frequency Frequency,
    DateOnly NextDue,
    DateOnly? EndDate,
    bool IsActive,
    string? LastError,
    DateOnly Anchor);

public interface IRecurringQueries
{
    Task<IReadOnlyList<RecurringDto>> ListAsync(CancellationToken ct = default);
}

/// <param name="Spent">Lo gastado en el mes en esa categoría y moneda (solo gastos).</param>
public sealed record BudgetLine(BudgetId? Id, CategoryId CategoryId, string Category, string? Color, decimal Limit, decimal Spent)
{
    public decimal Remaining => Limit - Spent;
    public bool IsOver => Limit > 0 && Spent > Limit;
}

/// <summary>Presupuestos de un mes y moneda, más el gasto de las categorías que aún no tienen presupuesto.</summary>
public sealed record BudgetOverview(
    string Currency,
    DateOnly Month,
    IReadOnlyList<BudgetLine> Budgets,
    IReadOnlyList<BudgetLine> Unbudgeted);

public interface IBudgetQueries
{
    Task<BudgetOverview> GetAsync(DateOnly month, string currency, CancellationToken ct = default);
    /// <summary>Monedas con alguna cuenta propia, para elegir en qué moneda se presupuesta.</summary>
    Task<IReadOnlyList<string>> CurrenciesAsync(CancellationToken ct = default);
}
