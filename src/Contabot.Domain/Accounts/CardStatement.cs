namespace Contabot.Domain.Accounts;

/// <summary>
/// Lo que se debe pagar de una tarjeta en su última fecha límite: la deuda que había al cierre del último corte
/// menos lo abonado desde entonces. Lo gastado después del corte va al ciclo siguiente y no entra aquí.
/// </summary>
public static class CardStatement
{
    /// <param name="debtAtStatement">Deuda (positiva) al cierre del día de corte.</param>
    /// <param name="paidSinceStatement">Entradas en la tarjeta (pagos, devoluciones) después del corte.</param>
    public static decimal ToPay(decimal debtAtStatement, decimal paidSinceStatement) =>
        Math.Max(0m, debtAtStatement - Math.Max(0m, paidSinceStatement));

    /// <summary>Fecha límite del corte indicado.</summary>
    public static DateOnly DueDate(DateOnly statementDate, int graceDays) => statementDate.AddDays(graceDays);

    /// <summary>Con saldo pendiente y la fecha límite ya pasada.</summary>
    public static bool IsOverdue(decimal toPay, DateOnly dueDate, DateOnly today) => toPay > 0 && dueDate < today;
}
