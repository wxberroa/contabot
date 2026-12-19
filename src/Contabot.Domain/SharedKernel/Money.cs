namespace Contabot.Domain.SharedKernel;

/// <summary>
/// Importe con divisa. Inmutable, comparable por valor, con un máximo de 2 decimales.
/// Nunca se usa un decimal "suelto" para representar dinero en el dominio.
/// </summary>
public sealed record Money
{
    public decimal Amount { get; }
    public Currency Currency { get; }

    private Money(decimal amount, Currency currency)
    {
        Amount = amount;
        Currency = currency;
    }

    public static Money Of(decimal amount, Currency currency)
    {
        if (decimal.Round(amount, 2) != amount)
            throw new DomainException("Los importes admiten como máximo 2 decimales.");
        return new Money(amount, currency);
    }

    public static Money Zero(Currency currency) => new(0m, currency);

    public bool IsPositive => Amount > 0;
    public bool IsNegative => Amount < 0;
    public bool IsZero => Amount == 0;

    public Money Add(Money other) => new(Amount + SameCurrency(other).Amount, Currency);
    public Money Subtract(Money other) => new(Amount - SameCurrency(other).Amount, Currency);
    public Money Negate() => new(-Amount, Currency);
    public Money Max(Money other) => SameCurrency(other).Amount >= Amount ? other : this;

    public static Money operator +(Money a, Money b) => a.Add(b);
    public static Money operator -(Money a, Money b) => a.Subtract(b);
    public static Money operator -(Money a) => a.Negate();

    private Money SameCurrency(Money other) =>
        other.Currency == Currency
            ? other
            : throw new DomainException("No se pueden combinar importes en {0} y {1}.", Currency, other.Currency);

    public override string ToString() => $"{Amount:0.00} {Currency}";
}
