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
        if (graceDays is < 1 or > MaxGraceDays) throw new DomainException($"Los días para pagar deben estar entre 1 y {MaxGraceDays}.");
        if (annualRate is < 0) throw new DomainException("El interés no puede ser negativo.");
        return new CreditCardTerms(creditLimit, statementDay, graceDays, annualRate);
    }
}

/// <summary>Condiciones de un préstamo o hipoteca. Objeto de valor.</summary>
public sealed record LoanTerms
{
    public Money MonthlyPayment { get; private set; } = default!;
    public int TermMonths { get; private set; }
    public decimal? AnnualRate { get; private set; }

    private LoanTerms() { } // EF Core

    private LoanTerms(Money monthlyPayment, int termMonths, decimal? annualRate)
    {
        MonthlyPayment = monthlyPayment;
        TermMonths = termMonths;
        AnnualRate = annualRate;
    }

    public static LoanTerms Of(Money monthlyPayment, int termMonths, decimal? annualRate = null)
    {
        if (monthlyPayment.IsNegative) throw new DomainException("La cuota no puede ser negativa.");
        if (termMonths <= 0) throw new DomainException("El plazo debe ser positivo.");
        if (annualRate is < 0) throw new DomainException("El interés no puede ser negativo.");
        return new LoanTerms(monthlyPayment, termMonths, annualRate);
    }
}
