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

public sealed record RuleDto(CategoryRuleId Id, string Pattern, CategoryId CategoryId, string CategoryName);

public interface ICategoryRuleQueries
{
    Task<IReadOnlyList<RuleDto>> ListAsync(CancellationToken ct = default);
}

public enum UpcomingKind { Recurring, Card }

/// <summary>Un pago próximo: un movimiento recurrente que toca, o la fecha límite de una tarjeta con lo que queda por pagar.</summary>
public sealed record UpcomingPayment(
    DateOnly Date, string Name, decimal Amount, string Currency, UpcomingKind Kind, string? Account, bool IsOverdue = false);

/// <summary>Lo que falta por salir este mes por recurrentes (gastos y pagos de deudas), por moneda.</summary>
public sealed record FixedLeft(string Currency, decimal Amount, int Count);

public sealed record UpcomingOverview(
    DateOnly From, DateOnly To, IReadOnlyList<UpcomingPayment> Payments, IReadOnlyList<FixedLeft> FixedLeftThisMonth);

public interface IUpcomingQueries
{
    /// <summary>Pagos de hoy a los próximos <paramref name="days"/> días, más los vencidos de tarjetas sin pagar.</summary>
    Task<UpcomingOverview> GetAsync(DateOnly today, int days, CancellationToken ct = default);
}

/// <summary>Un movimiento que se repite y aún no es recurrente: sugerido a partir del historial.</summary>
public sealed record RecurringSuggestion(
    string Name, TransactionType Type, Frequency Frequency, decimal Amount, string Currency,
    AccountId AccountId, string AccountName, string? Payee, CategoryId? CategoryId, string? CategoryName,
    int Occurrences, DateOnly LastDate, DateOnly NextDate);

public interface IRecurringSuggestions
{
    Task<IReadOnlyList<RecurringSuggestion>> GetAsync(DateOnly today, CancellationToken ct = default);
}
