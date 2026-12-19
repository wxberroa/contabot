using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Accounts;

/// <summary>
/// Condiciones de una tarjeta de crédito. Objeto de valor.
/// No hay un «día de pago» fijo: el banco fija el <b>día de corte</b> y concede unos <b>días para pagar</b> a partir de él
/// (lo decide cada emisor en su contrato; en la práctica unos 20-25). La fecha límite de cada mes se calcula (<see cref="CardCycle"/>).
/// </summary>
public sealed record CreditCardTerms
{
    public Money CreditLimit { get; private set; } = default!;
    public int StatementDay { get; private set; }
    public int GraceDays { get; private set; }
    public decimal? AnnualRate { get; private set; }

    public const int MaxGraceDays = 60;
    /// <summary>Valor habitual para proponer en pantalla; cada banco fija el suyo.</summary>
    public const int TypicalGraceDays = 20;

    private CreditCardTerms() { } // EF Core

    private CreditCardTerms(Money creditLimit, int statementDay, int graceDays, decimal? annualRate)
    {
        CreditLimit = creditLimit;
        StatementDay = statementDay;
        GraceDays = graceDays;
        AnnualRate = annualRate;
    }

    public static CreditCardTerms Of(Money creditLimit, int statementDay, int graceDays, decimal? annualRate = null)
    {
        if (creditLimit.IsNegative) throw new DomainException("El límite no puede ser negativo.");
        if (statementDay is < 1 or > 31) throw new DomainException("El día de corte debe estar entre 1 y 31.");
        if (graceDays is < 1 or > MaxGraceDays) throw new DomainException("Los días para pagar deben estar entre 1 y {0}.", MaxGraceDays);
        if (annualRate is < 0) throw new DomainException("El interés no puede ser negativo.");
        return new CreditCardTerms(creditLimit, statementDay, graceDays, annualRate);
    }
}

/// <summary>
/// Condiciones de un préstamo o hipoteca. Objeto de valor.
/// Además de la cuota y el plazo guarda cómo nació el préstamo (monto original, fecha de inicio, día de pago) para poder
/// calcular la tabla de amortización y compararla con lo que de verdad se ha pagado. Todo lo nuevo es opcional: un préstamo
/// creado solo con cuota y plazo sigue funcionando.
/// </summary>
public sealed record LoanTerms
{
    public Money MonthlyPayment { get; private set; } = default!;
    public int TermMonths { get; private set; }
    public decimal? AnnualRate { get; private set; }
    /// <summary>Lo que te prestaron al principio (no lo que debes hoy, que sale del saldo de la cuenta).</summary>
    public decimal? OriginalPrincipal { get; private set; }
    /// <summary>Día en que se desembolsó el préstamo: la primera cuota cae un mes después.</summary>
    public DateOnly? StartDate { get; private set; }
    /// <summary>Día del mes en que se paga la cuota (1-31). Sin él se usa el día de la fecha de inicio.</summary>
    public int? PaymentDay { get; private set; }

    public const int MaxTermMonths = 1200;

    /// <summary>Fecha de la última cuota, si se conoce el inicio.</summary>
    public DateOnly? EndDate => StartDate is { } start ? LoanSchedule.InstallmentDate(start, PaymentDay, TermMonths) : null;

    private LoanTerms() { } // EF Core

    private LoanTerms(Money monthlyPayment, int termMonths, decimal? annualRate, decimal? originalPrincipal, DateOnly? startDate, int? paymentDay)
    {
        MonthlyPayment = monthlyPayment;
        TermMonths = termMonths;
        AnnualRate = annualRate;
        OriginalPrincipal = originalPrincipal;
        StartDate = startDate;
        PaymentDay = paymentDay;
    }

    public static LoanTerms Of(Money monthlyPayment, int termMonths, decimal? annualRate = null,
        decimal? originalPrincipal = null, DateOnly? startDate = null, int? paymentDay = null)
    {
        if (monthlyPayment.IsNegative) throw new DomainException("La cuota no puede ser negativa.");
        if (termMonths is <= 0 or > MaxTermMonths) throw new DomainException("El plazo debe estar entre 1 y {0} meses.", MaxTermMonths);
        if (annualRate is < 0) throw new DomainException("El interés no puede ser negativo.");
        if (originalPrincipal is <= 0) throw new DomainException("El monto original debe ser mayor que cero.");
        if (paymentDay is < 1 or > 31) throw new DomainException("El día de pago debe estar entre 1 y 31.");
        return new LoanTerms(monthlyPayment, termMonths, annualRate, originalPrincipal, startDate, paymentDay);
    }
}
