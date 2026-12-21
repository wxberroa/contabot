using Contabot.Application.Queries;
using Contabot.Domain.Accounts;

namespace Contabot.Application.Planning;

public enum HealthLevel { Fragile, Improvable, Good, Excellent }

/// <summary>
/// Un aspecto de la salud financiera. <see cref="Score"/> va de 0 a 100; <see cref="Value"/> es la cifra medida (ratio, meses…).
/// <see cref="Tip"/> es el consejo si el aspecto no está al máximo.
/// </summary>
public sealed record HealthFactor(string Key, string Title, int Weight, int Score, decimal Value, string? Tip);

public sealed record HealthReport(string Currency, int? Score, HealthLevel? Level, IReadOnlyList<HealthFactor> Factors)
{
    public bool HasData => Score is not null;
}

/// <summary>Los datos que entran al cálculo, ya en una sola moneda.</summary>
public sealed record HealthInputs(
    string Currency,
    decimal AvgIncome, decimal AvgExpenses,
    decimal LiquidAssets,
    decimal TotalDebt, decimal MonthlyDebtPayments,
    decimal NetWorthChange,
    int BudgetsSet, int BudgetsOver);

/// <summary>
/// Una nota de 0 a 100 con cinco aspectos: tasa de ahorro (30), fondo de emergencia (25), carga de deuda (25),
/// presupuestos cumplidos (10) y evolución del patrimonio (10). Un aspecto sin datos no cuenta y los pesos se reparten
/// entre los demás. Es una guía orientativa, no un consejo financiero.
/// </summary>
public static class FinancialHealthCalculator
{
    public const decimal SavingsTarget = 0.20m;      // ahorrar el 20 % de lo que entra puntúa 100
    public const decimal EmergencyMonthsTarget = 6m; // seis meses de gasto en dinero líquido puntúa 100
    public const decimal DebtBurdenGood = 0.10m;     // cuotas hasta el 10 % del ingreso puntúan 100
    public const decimal DebtBurdenBad = 0.40m;      // desde el 40 % puntúan 0

    public static HealthReport Compute(HealthInputs i)
    {
        // Sin ingresos ni gastos no hay actividad que valorar: «sin deudas» solo no es una nota.
        if (i.AvgIncome <= 0 && i.AvgExpenses <= 0) return new HealthReport(i.Currency, null, null, []);

        var factors = new List<HealthFactor>();

        if (i.AvgIncome > 0)
        {
            var rate = (i.AvgIncome - i.AvgExpenses) / i.AvgIncome;
            factors.Add(new("savings", "Ahorro", 30, Scale(rate, 0m, SavingsTarget), Math.Round(rate, 3),
                "Intenta apartar al menos el 20 % de lo que ingresas: revisa los gastos que más pesan en Estadísticas."));
        }

        if (i.AvgExpenses > 0)
        {
            var months = i.LiquidAssets / i.AvgExpenses;
            factors.Add(new("emergency", "Fondo de emergencia", 25, Scale(months, 0m, EmergencyMonthsTarget), Math.Round(months, 1),
                "Lo ideal es cubrir unos 6 meses de gasto con dinero disponible (cuentas corrientes, de ahorro y efectivo)."));
        }

        if (i.TotalDebt <= 0)
            factors.Add(new("debt", "Deuda", 25, 100, 0m, null));
        else if (i.AvgIncome > 0)
        {
            var burden = i.MonthlyDebtPayments / i.AvgIncome;
            factors.Add(new("debt", "Deuda", 25, 100 - Scale(burden, DebtBurdenGood, DebtBurdenBad), Math.Round(burden, 3),
                "Las cuotas de tus deudas pesan mucho en lo que ingresas: mira la estrategia de deudas para salir antes."));
        }

        if (i.BudgetsSet > 0)
        {
            var kept = (decimal)(i.BudgetsSet - i.BudgetsOver) / i.BudgetsSet;
            factors.Add(new("budgets", "Presupuestos", 10, Scale(kept, 0m, 1m), Math.Round(kept, 3),
                "Algún presupuesto de este mes está pasado: ajústalo o recorta ese gasto."));
        }

        if (i.NetWorthChange != 0 || i.AvgIncome > 0)
            factors.Add(new("networth", "Patrimonio", 10, NetWorthScore(i.NetWorthChange), i.NetWorthChange,
                "Tu patrimonio baja en este periodo: gastas más de lo que entra o la deuda crece."));

        if (factors.Count == 0) return new HealthReport(i.Currency, null, null, []);

        var weight = factors.Sum(f => f.Weight);
        var score = (int)Math.Round(factors.Sum(f => (decimal)f.Score * f.Weight) / weight);
        return new HealthReport(i.Currency, score, LevelOf(score), factors);
    }

    private static int NetWorthScore(decimal change)
    {
        if (change > 0) return 100;
        return change == 0 ? 60 : 20;
    }

    public static HealthLevel LevelOf(int score) => score switch
    {
        >= 80 => HealthLevel.Excellent,
        >= 60 => HealthLevel.Good,
        >= 40 => HealthLevel.Improvable,
        _ => HealthLevel.Fragile,
    };

    /// <summary>Lineal: 0 en <paramref name="zero"/> y 100 en <paramref name="full"/> (valen también los tramos al revés), acotado.</summary>
    private static int Scale(decimal value, decimal zero, decimal full)
    {
        if (full == zero) return 0;
        var t = (value - zero) / (full - zero);
        return (int)Math.Round(Math.Clamp(t, 0m, 1m) * 100m);
    }

    /// <summary>Los datos de las cuentas: dinero líquido y deudas en la moneda dada.</summary>
    public static (decimal Liquid, decimal Debt, decimal Payments) FromAccounts(IEnumerable<AccountDto> accounts, string currency)
    {
        var mine = accounts.Where(a => a.IsActive && a.Currency == currency).ToList();
        var liquid = mine.Where(a => a.Kind is AccountKind.Checking or AccountKind.Savings or AccountKind.Cash).Sum(a => Math.Max(0m, a.SignedBalance));
        var debts = DebtPayoffCalculator.FromAccounts(mine, currency);
        return (liquid, debts.Sum(d => d.Balance), debts.Sum(d => d.MinPayment));
    }
}

public interface IHealthQueries
{
    Task<HealthReport> GetAsync(DateOnly today, string? currency = null, CancellationToken ct = default);
}

internal sealed class HealthQueries(IStatsQueries stats, IFinanceQueries finance, IBudgetQueries budgets) : IHealthQueries
{
    public async Task<HealthReport> GetAsync(DateOnly today, string? currency = null, CancellationToken ct = default)
    {
        var report = await stats.GetAsync(new StatsRequest(today, 6, currency), ct);
        var accounts = await finance.GetOwnAccountsAsync(ct);
        var (liquid, debt, payments) = FinancialHealthCalculator.FromAccounts(accounts, report.Currency);
        var month = await budgets.GetAsync(new DateOnly(today.Year, today.Month, 1), report.Currency, ct);
        var limited = month.Budgets.Where(b => b.Limit > 0).ToList();

        return FinancialHealthCalculator.Compute(new HealthInputs(report.Currency, report.AvgIncome, report.AvgExpenses,
            liquid, debt, payments, report.NetWorthChange, limited.Count, limited.Count(b => b.IsOver)));
    }
}
