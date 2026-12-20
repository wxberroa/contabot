namespace Contabot.Application.Queries;

/// <param name="Months">Meses completos hacia atrás que se analizan (además del mes en curso).</param>
/// <param name="MicroThreshold">Importe máximo de un «microgasto». <c>null</c> = se calcula según el gasto medio.</param>
/// <param name="MonthToDate">Con <c>Days</c>: el periodo es lo que va del mes (Days = día de hoy) y se compara con el mismo tramo del mes anterior, no con los días inmediatamente previos.</param>
/// <param name="Days">Si se indica, se analizan los últimos N días (hoy incluido) en vez de meses, comparados con los N anteriores.</param>
public sealed record StatsRequest(DateOnly Today, int Months = 6, string? Currency = null, decimal? MicroThreshold = null, int? Days = null, bool MonthToDate = false);

/// <summary>Un punto de la serie: un mes (<c>Month</c> = día 1) o, en el modo por días, un día.</summary>
public sealed record MonthStat(DateOnly Month, decimal Income, decimal Expenses, decimal NetWorth, bool InProgress)
{
    public decimal Net => Income - Expenses;
}

/// <param name="Monthly">Gasto de cada punto de la serie —mes, o día en el modo por días— (mismo orden que <see cref="StatsReport.Series"/>).</param>
/// <param name="ChangePercent">Cambio de la media mensual frente al periodo anterior; <c>null</c> si no hay datos previos.</param>
public sealed record CategoryTrend(
    string Name, decimal AveragePerMonth, decimal Share, decimal? PreviousAverage, decimal? ChangePercent, IReadOnlyList<decimal> Monthly);

public sealed record MicroPayee(string Name, string Category, int Count, decimal Total, decimal Average, decimal AnnualProjection);
public sealed record MicroCategory(string Name, decimal Total, int Count);
public sealed record WeekdayStat(DayOfWeek Day, int Count, decimal Total);

/// <summary>
/// «Gastos hormiga»: compras pequeñas y repetidas que no se notan una a una pero suman. Todas las cifras de ritmo
/// (mensual y anual) se calculan por días transcurridos, así que valen aunque solo haya unas semanas de datos.
/// </summary>
public sealed record MicroSummary(
    decimal Threshold,
    bool ThresholdIsAuto,
    decimal Total,
    int Count,
    int ExpenseCount,
    decimal ShareOfSpending,
    decimal MonthlyRate,
    decimal AnnualProjection,
    IReadOnlyList<MicroPayee> Payees,
    IReadOnlyList<MicroCategory> Categories,
    IReadOnlyList<WeekdayStat> Weekdays,
    IReadOnlyList<decimal> MonthlyTotals)
{
    public decimal ShareOfMovements => ExpenseCount == 0 ? 0 : (decimal)Count / ExpenseCount;
}

public sealed record StatsReport(
    string Currency,
    IReadOnlyList<string> CurrenciesInUse,
    int Months,
    bool HasData,
    /// <summary>Solo hay el mes en curso: las medias son de ese mes y pueden cambiar.</summary>
    bool Provisional,
    IReadOnlyList<MonthStat> Series,
    decimal AvgIncome,
    decimal AvgExpenses,
    decimal? IncomeChangePercent,
    decimal? ExpensesChangePercent,
    decimal? SavingsRate,
    decimal NetWorth,
    decimal NetWorthChange,
    IReadOnlyList<CategoryTrend> Categories,
    MicroSummary Micro,
    /// <summary>Modo por días: N días analizados. Entonces <see cref="AvgIncome"/>, <see cref="AvgExpenses"/> y el gasto de cada categoría son el total del periodo, no una media mensual.</summary>
    int? Days = null,
    bool MonthToDate = false);

public interface IStatsQueries
{
    Task<StatsReport> GetAsync(StatsRequest request, CancellationToken ct = default);
}
