namespace Contabot.Domain.Accounts;

/// <summary>Una cuota de la tabla de amortización.</summary>
public sealed record LoanInstallment(int Number, DateOnly Date, decimal Payment, decimal Interest, decimal Principal, decimal Balance);

/// <summary>
/// Resultado de proyectar un préstamo. <see cref="PaysOff"/> es falso si la cuota no cubre ni los intereses
/// (la deuda nunca baja): en ese caso <see cref="Rows"/> llega solo hasta <see cref="LoanSchedule.MaxMonths"/>.
/// </summary>
public sealed record LoanProjection(IReadOnlyList<LoanInstallment> Rows, decimal TotalInterest, bool PaysOff)
{
    public DateOnly? PayoffDate => PaysOff && Rows.Count > 0 ? Rows[^1].Date : null;
    public int Months => Rows.Count;
    public decimal TotalPaid => Rows.Sum(r => r.Payment);
}

/// <summary>
/// Cálculo de préstamos con cuota fija (sistema francés), el habitual en bancos: interés mensual = saldo × tasa anual / 12,
/// redondeado a céntimos en cada cuota; la última cuota ajusta lo que queda. Es una aproximación: el banco puede contar los
/// días reales entre cuotas o añadir seguros y comisiones, así que la cuota de su estado de cuenta puede diferir unos céntimos.
/// Servicio de dominio puro: sin acceso a datos.
/// </summary>
public static class LoanSchedule
{
    /// <summary>Tope de cuotas a simular (100 años): evita bucles cuando la cuota no alcanza para pagar.</summary>
    public const int MaxMonths = 1200;

    /// <summary>Cuota fija que amortiza <paramref name="principal"/> en <paramref name="months"/> cuotas a esa tasa anual (%).</summary>
    public static decimal Payment(decimal principal, decimal? annualRate, int months)
    {
        if (principal <= 0 || months <= 0) return 0m;
        var i = (annualRate ?? 0m) / 100m / 12m;
        if (i == 0m) return Math.Round(principal / months, 2, MidpointRounding.AwayFromZero);
        var factor = Math.Pow(1.0 + (double)i, months);
        return Math.Round(principal * (decimal)((double)i * factor / (factor - 1.0)), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Fecha de la cuota número <paramref name="n"/> (1 = un mes después del inicio) en el día de pago, ajustado a fin de mes.</summary>
    public static DateOnly InstallmentDate(DateOnly start, int? paymentDay, int n)
    {
        var month = new DateOnly(start.Year, start.Month, 1).AddMonths(n);
        var day = Math.Min(paymentDay ?? start.Day, DateTime.DaysInMonth(month.Year, month.Month));
        return new DateOnly(month.Year, month.Month, day);
    }

    /// <summary>Próxima fecha de pago desde hoy (incluido), dado el día del mes.</summary>
    public static DateOnly NextPaymentDate(DateOnly today, int paymentDay)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, Math.Min(paymentDay, DateTime.DaysInMonth(today.Year, today.Month)));
        if (thisMonth >= today) return thisMonth;
        var next = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        return new DateOnly(next.Year, next.Month, Math.Min(paymentDay, DateTime.DaysInMonth(next.Year, next.Month)));
    }

    /// <summary>
    /// Tabla de amortización desde un saldo y una fecha de primera cuota. <paramref name="extra"/> se suma a cada cuota
    /// (para simular «¿y si pago X más al mes?»). <paramref name="maxMonths"/> limita las cuotas (p. ej. el plazo contratado).
    /// </summary>
    public static LoanProjection Project(decimal balance, decimal? annualRate, decimal payment, DateOnly firstDate,
        int? paymentDay = null, decimal extra = 0m, int? maxMonths = null)
    {
        var rows = new List<LoanInstallment>();
        var rate = (annualRate ?? 0m) / 100m / 12m;
        var totalInterest = 0m;
        var cap = Math.Min(maxMonths ?? MaxMonths, MaxMonths);
        var due = payment + Math.Max(extra, 0m);
        var day = paymentDay ?? firstDate.Day;
        var anchor = new DateOnly(firstDate.Year, firstDate.Month, 1);

        // Sin cuota, o con una que no cubre los intereses del primer mes, la deuda nunca se salda.
        if (balance <= 0m) return new LoanProjection(rows, 0m, true);
        if (due <= 0m || (rate > 0m && due <= Math.Round(balance * rate, 2, MidpointRounding.AwayFromZero)))
            return new LoanProjection(rows, 0m, false);

        for (var n = 1; n <= cap && balance > 0m; n++)
        {
            var interest = Math.Round(balance * rate, 2, MidpointRounding.AwayFromZero);
            var pay = Math.Min(due, balance + interest);
            var principal = pay - interest;
            balance = Math.Round(balance - principal, 2, MidpointRounding.AwayFromZero);
            totalInterest += interest;
            var month = anchor.AddMonths(n - 1);
            var date = new DateOnly(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));
            rows.Add(new LoanInstallment(n, date, pay, interest, principal, balance));
        }
        return new LoanProjection(rows, totalInterest, balance <= 0m);
    }

    /// <summary>Lo que debería quedar por pagar según la tabla original después de las cuotas con fecha hasta <paramref name="today"/>.</summary>
    public static decimal ScheduledBalance(LoanProjection original, decimal principal, DateOnly today) =>
        original.Rows.LastOrDefault(r => r.Date <= today)?.Balance ?? principal;
}
