using System.Globalization;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Services;

/// <summary>Formato de presentación (importes, tipos, iconos). Solo vive en la interfaz.</summary>
public static class Fmt
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-ES");

    // Catálogo de monedas en memoria (símbolo y decimales). Se carga al arrancar y al cambiarlo desde Monedas.
    // La app es de un solo hogar/instancia: una referencia atómica basta.
    private static volatile IReadOnlyDictionary<string, (string Symbol, int Decimals)> _catalog =
        new Dictionary<string, (string, int)>();

    private static volatile string? _default;

    /// <summary>Moneda predeterminada del hogar (la «de la derecha» al dar una tasa de cambio); null si no hay.</summary>
    public static string? DefaultCurrency => _default;

    public static void Load(IEnumerable<CurrencyDto> currencies)
    {
        var list = currencies.ToList();
        _catalog = list.ToDictionary(c => c.Code, c => (c.Symbol, c.DecimalPlaces));
        _default = list.FirstOrDefault(c => c.IsDefault)?.Code;
    }

    /// <summary>Símbolo de la moneda según el catálogo; si no está, su código.</summary>
    public static string Symbol(string currency) => _catalog.TryGetValue(currency, out var c) ? c.Symbol : currency;

    private static int Decimals(string currency) => _catalog.TryGetValue(currency, out var c) ? c.Decimals : 2;

    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    /// <summary>
    /// Cada moneda se escribe como se escribe en su sitio: el euro, a la española («1.234,56 €»: símbolo detrás, coma
    /// decimal); el resto, como en el Caribe y América («RD$1,234.56», «US$20.00»: símbolo delante, punto decimal).
    /// </summary>
    private static bool SymbolAfter(string currency) => currency == "EUR";

    /// <summary>Importe con signo tipográfico (−), sin símbolo y con los decimales y separadores de su moneda.</summary>
    public static string Num(decimal amount, string currency = "EUR") => Num(amount, Decimals(currency), SymbolAfter(currency));

    private static string Num(decimal amount, int decimals, bool spanish) =>
        (amount < 0 ? "\u2212" : string.Empty) + Math.Abs(amount).ToString("N" + decimals, spanish ? Es : En);

    public static string Money(decimal amount, string currency = "EUR")
    {
        var after = SymbolAfter(currency);
        var number = Num(Math.Abs(amount), Decimals(currency), after);
        var sign = amount < 0 && Math.Round(Math.Abs(amount), Decimals(currency)) != 0 ? "\u2212" : string.Empty;
        return after ? $"{sign}{number} {Symbol(currency)}" : $"{sign}{Symbol(currency)}{number}";
    }

    public static string Abs(decimal amount, string currency = "EUR") => Money(Math.Abs(amount), currency);

    /// <summary>Lee un importe escrito por una persona: acepta «12,50», «12.50» y «1.234,56».</summary>
    public static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0;
        var t = text?.Trim().Replace(" ", string.Empty).Replace("€", string.Empty).Replace("$", string.Empty);
        if (string.IsNullOrEmpty(t)) return false;

        var comma = t.LastIndexOf(',');
        var dot = t.LastIndexOf('.');
        if (comma >= 0 && dot >= 0)
            t = comma > dot ? t.Replace(".", string.Empty).Replace(',', '.') : t.Replace(",", string.Empty);
        else if (comma >= 0)
            t = t.Replace(',', '.');
        else if (dot >= 0 && System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}(\.\d{3})+$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(250)))
            t = t.Replace(".", string.Empty); // «1.234» se entiende como mil doscientos treinta y cuatro

        return decimal.TryParse(t, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Día y mes cortos según el idioma: «18/12» en español, «12/18» en inglés.</summary>
    public static string DayMonth => CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "es" ? "dd/MM" : "MM/dd";

    public static string Kind(AccountKind kind) => kind switch
    {
        AccountKind.Checking => Loc.Of("Cuenta corriente"),
        AccountKind.Savings => Loc.Of("Ahorro"),
        AccountKind.Cash => Loc.Of("Efectivo"),
        AccountKind.Investment => Loc.Of("Inversión"),
        AccountKind.CreditCard => Loc.Of("Tarjeta de crédito"),
        AccountKind.Loan => Loc.Of("Préstamo"),
        AccountKind.Mortgage => Loc.Of("Hipoteca"),
        AccountKind.Expense => Loc.Of("Gasto"),
        AccountKind.Revenue => Loc.Of("Ingreso"),
        _ => kind.ToString(),
    };

    public static string Type(TransactionType type) => type switch
    {
        TransactionType.Expense => Loc.Of("Gasto"),
        TransactionType.Income => Loc.Of("Ingreso"),
        TransactionType.Transfer => Loc.Of("Transferencia"),
        _ => type.ToString(),
    };

    public static string FrequencyLabel(Frequency f) => f switch
    {
        Domain.Recurring.Frequency.Weekly => Loc.Of("Cada semana"),
        Domain.Recurring.Frequency.Monthly => Loc.Of("Cada mes"),
        Domain.Recurring.Frequency.Yearly => Loc.Of("Cada año"),
        _ => f.ToString(),
    };

    public static IEnumerable<AccountKind> OwnKinds { get; } =
    [
        AccountKind.Checking, AccountKind.Savings, AccountKind.Cash, AccountKind.Investment,
        AccountKind.CreditCard, AccountKind.Loan, AccountKind.Mortgage,
    ];

    /// <summary>Número de cuenta para listas: solo los 4 últimos caracteres («•••• 1234»).</summary>
    public static string MaskedNumber(string number) =>
        number.Length <= 4 ? "•••• " + number : "•••• " + number[^4..];

    /// <summary>Etiqueta del campo según el tipo de cuenta; null si el tipo no tiene número (efectivo).</summary>
    public static string? NumberLabel(AccountKind kind) => kind switch
    {
        AccountKind.CreditCard => Loc.Of("Últimos 4 dígitos"),
        AccountKind.Loan or AccountKind.Mortgage => Loc.Of("Nº de préstamo"),
        AccountKind.Cash => null,
        _ => Loc.Of("Nº de cuenta / IBAN"),
    };

    /// <summary>Tamaño de archivo legible: «320 KB», «2,4 MB».</summary>
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{Math.Round(bytes / 1024d)} KB",
        _ => $"{(bytes / 1024d / 1024d).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("es-ES"))} MB",
    };
}
