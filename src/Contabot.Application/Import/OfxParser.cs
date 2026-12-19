using Contabot.Application.Abstractions;
using System.Net;
using System.Text.RegularExpressions;
using Contabot.Domain.Accounts;

namespace Contabot.Application.Import;

/// <summary>
/// Lee extractos OFX/QFX (los que descargan casi todos los bancos), tanto el formato antiguo (SGML, sin cierres) como el XML.
/// Solo interesan las transacciones (<c>STMTTRN</c>): fecha, importe (negativo = gasto), nombre y nota. Pertenecen a la cuenta elegida.
/// </summary>
internal static class OfxParser
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private static readonly Regex Block = new(@"<STMTTRN>(.*?)(?=</STMTTRN>|<STMTTRN>|</BANKTRANLIST>|</CCSTMTRS>|</STMTRS>|\z)",
        RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.Compiled, Timeout);
    private static readonly Regex Tag = new(@"<(?<name>[A-Za-z0-9.]+)>(?<value>[^<\r\n]*)", RegexOptions.Compiled, Timeout);
    private static readonly Regex Currency = new(@"<CURDEF>\s*(?<c>[A-Za-z]{3})", RegexOptions.IgnoreCase | RegexOptions.Compiled, Timeout);

    public static ParsedImport Parse(string text, string? accountName)
    {
        if (string.IsNullOrWhiteSpace(accountName))
            return Failure(Tr.T("Elige la cuenta a la que pertenecen los movimientos."));
        if (!text.Contains("<OFX", StringComparison.OrdinalIgnoreCase))
            return Failure(Tr.T("No parece un archivo OFX: falta la etiqueta <OFX>."));

        var currency = Currency.Match(text) is { Success: true } m ? m.Groups["c"].Value.ToUpperInvariant() : null;
        var rows = new List<ImportRow>();
        var errors = new List<ImportError>();
        var n = 0;

        foreach (Match block in Block.Matches(text))
        {
            n++;
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match tag in Tag.Matches(block.Groups[1].Value))
                fields.TryAdd(tag.Groups["name"].Value, WebUtility.HtmlDecode(tag.Groups["value"].Value).Trim());

            if (!TryDate(fields.GetValueOrDefault("DTPOSTED"), out var date)) { errors.Add(new(n, Tr.T("Fecha no válida."))); continue; }
            if (!ImportParser.TryAmount(fields.GetValueOrDefault("TRNAMT"), out var amount) || amount == 0) { errors.Add(new(n, Tr.T("Importe no válido."))); continue; }

            var name = Blank(fields.GetValueOrDefault("NAME")) ?? Blank(fields.GetValueOrDefault("PAYEE"));
            var memo = Blank(fields.GetValueOrDefault("MEMO"));
            var description = memo is not null && name is not null && !memo.Contains(name, StringComparison.OrdinalIgnoreCase)
                ? $"{name} · {memo}" : memo ?? name ?? string.Empty;

            rows.Add(new ImportRow(n, amount < 0 ? ImportKind.Expense : ImportKind.Income, date, description, Math.Abs(amount),
                currency, accountName.Trim(), null, name, null, null));
        }

        if (n == 0) return Failure(Tr.T("El archivo OFX no contiene movimientos."));
        return new ParsedImport(rows, errors, 0);
    }

    /// <summary>OFX escribe la fecha como AAAAMMDD, a veces seguida de hora y zona (20261105120000[-4:AST]).</summary>
    private static bool TryDate(string? value, out DateOnly date)
    {
        date = default;
        if (value is null || value.Length < 8 || value.AsSpan(0, 8).ContainsAnyExceptInRange('0', '9')) return false;
        return DateOnly.TryParseExact(value[..8], "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out date);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static ParsedImport Failure(string message) => new([], [new ImportError(1, message)], 0);
}
