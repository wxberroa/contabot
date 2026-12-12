namespace Contabot.Domain.SharedKernel;

/// <summary>Divisa ISO 4217 (3 letras). Objeto de valor.</summary>
public readonly record struct Currency
{
    private readonly string? _code;

    public string Code => _code ?? "EUR";

    private Currency(string code) => _code = code;

    public static Currency Eur => new("EUR");

    public static Currency Of(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length != 3 || !code.Trim().All(char.IsLetter))
            throw new DomainException("La divisa debe ser un código de 3 letras (ISO 4217).");
        return new Currency(code.Trim().ToUpperInvariant());
    }

    public override string ToString() => Code;
}
