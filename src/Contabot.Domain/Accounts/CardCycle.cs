namespace Contabot.Domain.Accounts;

/// <summary>
/// Ciclo de una tarjeta: el corte cae el mismo día cada mes (el último día si el mes es más corto) y la fecha límite de
/// pago es el corte más los días que concede el banco. Cálculo puro: no guarda nada.
/// </summary>
public static class CardCycle
{
    public static DateOnly StatementDate(int year, int month, int statementDay) =>
        new(year, month, Math.Min(statementDay, DateTime.DaysInMonth(year, month)));

    /// <summary>Último corte ocurrido hasta <paramref name="today"/> (incluido hoy).</summary>
    public static DateOnly LastStatement(int statementDay, DateOnly today)
    {
        var thisMonth = StatementDate(today.Year, today.Month, statementDay);
        if (thisMonth <= today) return thisMonth;
        var previous = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        return StatementDate(previous.Year, previous.Month, statementDay);
    }

    public static DateOnly NextStatement(int statementDay, DateOnly today)
    {
        var last = LastStatement(statementDay, today);
        var next = new DateOnly(last.Year, last.Month, 1).AddMonths(1);
        return StatementDate(next.Year, next.Month, statementDay);
    }

    /// <summary>
    /// Próxima fecha límite de pago: la del último corte si aún no ha vencido (hoy incluido); si no, la del siguiente.
    /// </summary>
    public static DateOnly NextDueDate(int statementDay, int graceDays, DateOnly today)
    {
        var due = LastStatement(statementDay, today).AddDays(graceDays);
        return due >= today ? due : NextStatement(statementDay, today).AddDays(graceDays);
    }
}
