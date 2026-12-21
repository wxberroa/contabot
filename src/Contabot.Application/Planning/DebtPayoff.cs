using Contabot.Application.Queries;
using Contabot.Domain.Accounts;

namespace Contabot.Application.Planning;

public enum DebtStrategy
{
    /// <summary>Pagar solo la cuota de cada deuda, sin añadir nada.</summary>
    Minimum,
    /// <summary>Lo que sobra va a la deuda más pequeña; al saldarla, su cuota pasa a la siguiente.</summary>
    Snowball,
    /// <summary>Lo que sobra va a la deuda con el interés más alto; al saldarla, su cuota pasa a la siguiente.</summary>
    Avalanche,
}

/// <param name="MinEstimated">La cuota no estaba configurada y se estimó (3 % del saldo, mínimo 25).</param>
/// <param name="RateKnown">Sin tasa se simula sin intereses: el resultado es optimista.</param>
public sealed record DebtInput(string Name, AccountKind Kind, decimal Balance, decimal AnnualRate, decimal MinPayment, bool MinEstimated, bool RateKnown);

/// <param name="PaidOffMonth">Mes (1 = el próximo) en que queda saldada; 0 si no se salda en el plazo simulado.</param>
public sealed record DebtPayoffLine(string Name, int PaidOffMonth, decimal InterestPaid);

public sealed record DebtPayoffPlan(
    DebtStrategy Strategy, int Months, decimal TotalInterest, decimal TotalPaid, bool PaidOff, IReadOnlyList<DebtPayoffLine> Order);

public sealed record DebtComparison(IReadOnlyList<DebtInput> Debts, decimal Extra, DebtPayoffPlan Minimum, DebtPayoffPlan Snowball, DebtPayoffPlan Avalanche)
{
    /// <summary>Lo que se ahorra de intereses frente a pagar solo las cuotas.</summary>
    public decimal SavedByAvalanche => Minimum.TotalInterest - Avalanche.TotalInterest;
    public decimal SavedBySnowball => Minimum.TotalInterest - Snowball.TotalInterest;
}

/// <summary>
/// Simula mes a mes cómo se saldan varias deudas. Cada mes se devengan los intereses (tasa anual / 12), se paga la cuota de
/// cada deuda y lo que sobra del presupuesto (cuotas de todas + extra) va a la deuda prioritaria según la estrategia.
/// </summary>
public static class DebtPayoffCalculator
{
    public const int MaxMonths = 1200;
    private const decimal Cent = 0.005m;
    private const decimal RunawayFactor = 20m;

    /// <summary>Deudas del hogar en una moneda, a partir de las cuentas: tarjetas, préstamos e hipotecas con saldo pendiente.</summary>
    public static IReadOnlyList<DebtInput> FromAccounts(IEnumerable<AccountDto> accounts, string currency) =>
        [.. accounts
            .Where(a => a.IsActive && a.Group == AccountGroup.Liability && a.Currency == currency && a.SignedBalance < 0)
            .Select(a =>
            {
                var balance = -a.SignedBalance;
                var estimated = a.MonthlyPayment is null or <= 0;
                var min = estimated ? Math.Min(balance, Math.Max(25m, Math.Round(balance * 0.03m, 2))) : a.MonthlyPayment!.Value;
                return new DebtInput(a.Name, a.Kind, balance, a.AnnualRate ?? 0m, min, estimated, a.AnnualRate is not null);
            })
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];

    public static DebtComparison Compare(IReadOnlyList<DebtInput> debts, decimal extra)
    {
        extra = Math.Max(0m, extra);
        return new DebtComparison(debts, extra,
            Simulate(debts, DebtStrategy.Minimum, 0m),
            Simulate(debts, DebtStrategy.Snowball, extra),
            Simulate(debts, DebtStrategy.Avalanche, extra));
    }

    public static DebtPayoffPlan Simulate(IReadOnlyList<DebtInput> debts, DebtStrategy strategy, decimal extra)
    {
        var balance = debts.Select(d => d.Balance).ToArray();
        var interest = new decimal[debts.Count];
        var paidOff = new int[debts.Count];
        var budget = debts.Sum(d => d.MinPayment) + (strategy == DebtStrategy.Minimum ? 0m : Math.Max(0m, extra));
        var totalPaid = 0m;
        var month = 0;
        var runaway = debts.Sum(d => d.Balance) * RunawayFactor; // si la deuda se multiplica así, las cuotas no la alcanzan

        while (month < MaxMonths && balance.Any(b => b > Cent) && balance.Sum() < runaway)
        {
            month++;
            AccrueInterest(debts, balance, interest);
            var left = budget - PayMinimums(debts, balance, ref totalPaid);
            if (strategy != DebtStrategy.Minimum) PayExtra(debts, balance, strategy, left, ref totalPaid);

            for (var i = 0; i < debts.Count; i++)
                if (paidOff[i] == 0 && balance[i] <= Cent) paidOff[i] = month;
        }

        var order = debts.Select((d, i) => new DebtPayoffLine(d.Name, paidOff[i], interest[i]))
            .OrderBy(l => l.PaidOffMonth == 0 ? int.MaxValue : l.PaidOffMonth).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return new DebtPayoffPlan(strategy, month, interest.Sum(), totalPaid, balance.All(b => b <= Cent), order);
    }

    /// <summary>Suma a cada deuda abierta los intereses del mes (tasa anual / 12).</summary>
    private static void AccrueInterest(IReadOnlyList<DebtInput> debts, decimal[] balance, decimal[] interest)
    {
        for (var i = 0; i < debts.Count; i++)
        {
            if (balance[i] <= Cent) continue;
            var charge = Math.Round(balance[i] * debts[i].AnnualRate / 100m / 12m, 2);
            balance[i] += charge;
            interest[i] += charge;
        }
    }

    /// <summary>Paga la cuota de cada deuda abierta y devuelve lo pagado.</summary>
    private static decimal PayMinimums(IReadOnlyList<DebtInput> debts, decimal[] balance, ref decimal totalPaid)
    {
        var paid = 0m;
        for (var i = 0; i < debts.Count; i++)
        {
            if (balance[i] <= Cent) continue;
            var pay = Math.Min(debts[i].MinPayment, balance[i]);
            balance[i] -= pay;
            paid += pay;
        }

        totalPaid += paid;
        return paid;
    }

    /// <summary>Reparte lo que sobra del presupuesto entre las deudas, por orden de prioridad.</summary>
    private static void PayExtra(IReadOnlyList<DebtInput> debts, decimal[] balance, DebtStrategy strategy, decimal left, ref decimal totalPaid)
    {
        foreach (var i in Priority(debts, balance, strategy))
        {
            if (left <= Cent) break;
            var pay = Math.Min(left, balance[i]);
            balance[i] -= pay;
            left -= pay;
            totalPaid += pay;
        }
    }

    private static IEnumerable<int> Priority(IReadOnlyList<DebtInput> debts, decimal[] balance, DebtStrategy strategy)
    {
        var open = Enumerable.Range(0, debts.Count).Where(i => balance[i] > Cent);
        return strategy == DebtStrategy.Snowball
            ? open.OrderBy(i => balance[i]).ThenByDescending(i => debts[i].AnnualRate)
            : open.OrderByDescending(i => debts[i].AnnualRate).ThenBy(i => balance[i]);
    }
}
