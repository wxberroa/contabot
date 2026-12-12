using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Currencies;

/// <summary>
/// Una divisa del catálogo (código ISO 4217, nombre, símbolo, país, decimales).
/// Solo las divisas activas se ofrecen al abrir cuentas; una es la predeterminada.
/// </summary>
public sealed class CurrencyDefinition : AggregateRoot<Currency>
{
    public string Name { get; private set; } = string.Empty;
    public string Symbol { get; private set; } = string.Empty;

    /// <summary>País o zona principal (informativo).</summary>
    public string Country { get; private set; } = string.Empty;

    /// <summary>Decimales de uso corriente: 2 en la mayoría, 0 en yen, peso chileno, won…</summary>
    public int DecimalPlaces { get; private set; } = 2;

    public bool IsEnabled { get; private set; }
    public bool IsDefault { get; private set; }

    private CurrencyDefinition() { }

    public static CurrencyDefinition Create(Currency code, string name, string symbol, string country, int decimalPlaces = 2)
    {
        var currency = new CurrencyDefinition { Id = code };
        currency.Describe(name, symbol, country, decimalPlaces);
        return currency;
    }

    public void Describe(string name, string symbol, string country, int decimalPlaces)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("La moneda necesita un nombre.");
        if (string.IsNullOrWhiteSpace(symbol)) throw new DomainException("La moneda necesita un símbolo.");
        // El dinero se guarda con 2 decimales (ver Money): más precisión no se podría representar.
        if (decimalPlaces is < 0 or > 2) throw new DomainException("Los decimales de la moneda deben ser 0, 1 o 2.");

        Name = name.Trim();
        Symbol = symbol.Trim();
        Country = (country ?? string.Empty).Trim();
        DecimalPlaces = decimalPlaces;
    }

    public void Enable() => IsEnabled = true;

    public void Disable()
    {
        if (IsDefault) throw new DomainException("La moneda predeterminada no se puede desactivar: elige otra antes.");
        IsEnabled = false;
    }

    public void MakeDefault()
    {
        IsEnabled = true;
        IsDefault = true;
    }

    public void ClearDefault() => IsDefault = false;
}

public interface ICurrencyRepository
{
    Task<CurrencyDefinition?> GetAsync(Currency code, CancellationToken ct = default);
    Task<CurrencyDefinition?> GetDefaultAsync(CancellationToken ct = default);

    /// <summary>¿Hay cuentas abiertas en esta divisa?</summary>
    Task<bool> IsInUseAsync(Currency code, CancellationToken ct = default);

    void Add(CurrencyDefinition currency);
}
