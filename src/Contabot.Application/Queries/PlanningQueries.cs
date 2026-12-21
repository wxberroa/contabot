using Contabot.Domain.Budgets;
using Contabot.Domain.Goals;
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

/// <param name="Limit">Límite que vale en ese mes (el propio del mes si lo tiene; si no, el habitual).</param>
/// <param name="Spent">Lo gastado en el mes en esa categoría y moneda (solo gastos).</param>
/// <param name="Carry">Lo que se arrastra de meses anteriores (positivo si sobró, negativo si se pasó); solo con arrastre activo.</param>
/// <param name="MonthOverride">Si ese mes tiene un límite distinto del habitual.</param>
public sealed record BudgetLine(BudgetId? Id, CategoryId CategoryId, string Category, string? Color, decimal Limit, decimal Spent,
    decimal Carry = 0m, bool Rollover = false, bool MonthOverride = false)
{
    /// <summary>Lo disponible este mes: el límite más lo arrastrado.</summary>
    public decimal Available => Limit + Carry;
    public decimal Remaining => Available - Spent;
    public bool IsOver => Limit > 0 && Remaining < 0;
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

public interface IYearPlanQueries
{
    /// <summary>El plan del año en una moneda: previsto (presupuestos y recurrentes) frente a lo real.</summary>
    Task<Contabot.Application.Planning.YearPlan> GetAsync(int year, string currency, CancellationToken ct = default);
}

public sealed record RuleDto(CategoryRuleId Id, string Pattern, CategoryId CategoryId, string CategoryName);

public interface ICategoryRuleQueries
{
    Task<IReadOnlyList<RuleDto>> ListAsync(CancellationToken ct = default);
}

/// <summary>Una categoría con lo que depende de ella: así la pantalla avisa de qué se quedaría sin categoría al borrarla.</summary>
public sealed record CategoryUsageDto(CategoryId Id, string Name, string? Color, int Transactions, int Budgets, int Rules);

public interface ICategoryQueries
{
    Task<IReadOnlyList<CategoryUsageDto>> ListWithUsageAsync(CancellationToken ct = default);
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

public enum CashFlowKind { Recurring, Card, Loan }

/// <summary>Un movimiento previsto sobre tu dinero disponible: <see cref="Amount"/> con signo (entra +, sale −).</summary>
public sealed record CashFlowEvent(DateOnly Date, string Name, decimal Amount, CashFlowKind Kind);

/// <summary>Saldo previsto al final de un día, tras los movimientos de ese día.</summary>
public sealed record CashFlowDay(DateOnly Date, decimal Balance);

/// <summary>
/// Dinero disponible (cuentas corrientes, de ahorro y efectivo) en una moneda, proyectado día a día con lo que ya está previsto:
/// recurrentes, fechas límite de tarjetas y cuotas de préstamos. No adivina gastos variables: es el suelo, no una predicción.
/// </summary>
public sealed record CashFlowOverview(
    string Currency,
    DateOnly From,
    DateOnly To,
    decimal Start,
    IReadOnlyList<CashFlowDay> Days,
    IReadOnlyList<CashFlowEvent> Events,
    IReadOnlyList<string> Currencies)
{
    public decimal End => Days.Count > 0 ? Days[^1].Balance : Start;
    public CashFlowDay Lowest => Days.Count == 0 ? new CashFlowDay(From, Start) : Days.MinBy(d => d.Balance)!;
    /// <summary>Primer día con el saldo por debajo de cero, si lo hay.</summary>
    public DateOnly? FirstNegative => Days.FirstOrDefault(d => d.Balance < 0)?.Date;
    public decimal TotalIn => Events.Where(e => e.Amount > 0).Sum(e => e.Amount);
    public decimal TotalOut => -Events.Where(e => e.Amount < 0).Sum(e => e.Amount);
}

public interface ICashFlowQueries
{
    /// <summary>Proyección de hoy a los próximos <paramref name="days"/> días en una moneda (por defecto, la de más cuentas).</summary>
    Task<CashFlowOverview> GetAsync(DateOnly today, int days, string? currency = null, CancellationToken ct = default);
}

/// <summary>Una meta con su avance ya calculado (cuenta asociada o anotado a mano).</summary>
public sealed record GoalDto(
    GoalId Id,
    string Name,
    string Currency,
    decimal Target,
    decimal Saved,
    DateOnly? TargetDate,
    AccountId? AccountId,
    string? AccountName,
    int? MonthsLeft,
    decimal? MonthlyNeeded)
{
    public decimal Remaining => Math.Max(Target - Saved, 0m);
    public bool IsComplete => Saved >= Target;
    /// <summary>Porcentaje cumplido, de 0 a 100.</summary>
    public int Percent => Target <= 0 ? 0 : (int)Math.Clamp(Math.Floor(Saved / Target * 100m), 0m, 100m);
    public bool IsLinked => AccountId is not null;
    public bool IsLate => !IsComplete && MonthsLeft == 0;
}

public interface IGoalQueries
{
    Task<IReadOnlyList<GoalDto>> ListAsync(DateOnly today, CancellationToken ct = default);
}
