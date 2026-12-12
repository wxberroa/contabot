using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Accounts;

/// <summary>Condiciones de una tarjeta de crédito. Objeto de valor.</summary>
public sealed record CreditCardTerms
{
    public Money CreditLimit { get; private set; } = default!;
    public int StatementDay { get; private set; }
    public int PaymentDay { get; private set; }
    public decimal? AnnualRate { get; private set; }

    private CreditCardTerms() { } // EF Core

    private CreditCardTerms(Money creditLimit, int statementDay, int paymentDay, decimal? annualRate)
    {
        CreditLimit = creditLimit;
        StatementDay = statementDay;
        PaymentDay = paymentDay;
        AnnualRate = annualRate;
    }

    public static CreditCardTerms Of(Money creditLimit, int statementDay, int paymentDay, decimal? annualRate = null)
    {
        if (creditLimit.IsNegative) throw new DomainException("El límite no puede ser negativo.");
        if (statementDay is < 1 or > 31) throw new DomainException("El día de corte debe estar entre 1 y 31.");
        if (paymentDay is < 1 or > 31) throw new DomainException("El día de pago debe estar entre 1 y 31.");
        if (annualRate is < 0) throw new DomainException("El interés no puede ser negativo.");
        return new CreditCardTerms(creditLimit, statementDay, paymentDay, annualRate);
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
