using Contabot.Application.Abstractions;
using System.Globalization;
using System.Text;
using Contabot.Domain.Accounts;

namespace Contabot.Application.Import;

public enum ImportFormat
{
    /// <summary>Exportación CSV de Firefly III (se reconoce por sus columnas).</summary>
    Firefly,
    /// <summary>CSV de un banco o una hoja de cálculo: fecha, descripción e importe (negativo = gasto) sobre una cuenta elegida.</summary>
    Generic,
    /// <summary>Extracto OFX/QFX descargado del banco, sobre una cuenta elegida.</summary>
    Ofx,
}

public enum ImportKind
{
    Expense,
    Income,
    Transfer,
    /// <summary>Saldo inicial de una cuenta (solo se usa al crear esa cuenta).</summary>
    Opening,
}

/// <summary>Una fila ya interpretada. <see cref="Own"/> es tu cuenta; <see cref="Other"/> el comercio, la fuente o la otra cuenta.</summary>
public sealed record ImportRow(
    int Line, ImportKind Kind, DateOnly Date, string Description, decimal Amount, string? Currency,
    string Own, AccountKind? OwnKind, string? Other, AccountKind? OtherKind, string? Category,
    decimal? ForeignAmount = null, string? ForeignCurrency = null);

public sealed record ImportError(int Line, string Message);

public sealed record ParsedImport(IReadOnlyList<ImportRow> Rows, IReadOnlyList<ImportError> Errors, int Skipped);

public static class ImportParser
{
    public const int MaxRows = 20_000;

    public static ParsedImport Parse(string csv, ImportFormat format, string? genericAccountName = null)
    {
        if (format == ImportFormat.Ofx) return OfxParser.Parse(csv, genericAccountName);

        var table = Csv.Parse(csv);
        if (table.Count < 2) return new ParsedImport([], [new ImportError(1, Tr.T("El archivo no tiene filas de datos."))], 0);
        if (table.Count - 1 > MaxRows)
            return new ParsedImport([], [new ImportError(1, Tr.T("Demasiadas filas: el máximo por importación es {0:N0}.", MaxRows))], 0);

        var header = table[0].Select(Normalize).ToList();
        return format == ImportFormat.Firefly
            ? ParseFirefly(table, header)
            : ParseGeneric(table, header, genericAccountName);
    }

    // ---- Firefly III -----------------------------------------------------------------------------------------------

    private static ParsedImport ParseFirefly(List<string[]> table, List<string> header)
    {
        string[] required = ["type", "amount", "date", "source_name", "destination_name"];
        var missing = required.Where(r => !header.Contains(r)).ToList();
        if (missing.Count > 0)
            return new ParsedImport([], [new ImportError(1,
                Tr.T("No parece una exportación de Firefly III: faltan las columnas {0}.", string.Join(", ", missing)))], 0);

        int Col(string name) => header.IndexOf(name);
        string Get(string[] row, string name) => Col(name) is var i && i >= 0 && i < row.Length ? row[i].Trim() : string.Empty;

        var rows = new List<ImportRow>();
        var errors = new List<ImportError>();
        var skipped = 0;

        for (var n = 1; n < table.Count; n++)
        {
            var line = n + 1;
            var r = table[n];
            var type = Normalize(Get(r, "type"));
            if (type is "reconciliation") { skipped++; continue; }

            if (!TryDate(Get(r, "date"), out var date)) { errors.Add(new(line, Tr.T("Fecha no válida."))); continue; }
            if (!TryAmount(Get(r, "amount"), out var amount) || amount == 0) { errors.Add(new(line, Tr.T("Importe no válido."))); continue; }
            amount = Math.Abs(amount);

            var currency = NullIfEmpty(Get(r, "currency_code"));
            var description = Get(r, "description");
            var category = NullIfEmpty(Get(r, "category_name"));
            var (source, sourceType) = (Get(r, "source_name"), Get(r, "source_type"));
            var (destination, destinationType) = (Get(r, "destination_name"), Get(r, "destination_type"));
            // Firefly: en una transferencia entre monedas, lo que recibe el destino va en foreign_amount / foreign_currency_code.
            decimal? foreign = TryAmount(Get(r, "foreign_amount"), out var fa) && fa != 0 ? Math.Abs(fa) : null;
            var foreignCurrency = NullIfEmpty(Get(r, "foreign_currency_code"));

            switch (type)
            {
                case "withdrawal" when IsDebtType(destinationType):   // pagar una deuda: transferencia hacia ella
                case "transfer":
                    rows.Add(new(line, ImportKind.Transfer, date, description, amount, currency,
                        source, KindOf(sourceType), destination, KindOf(destinationType), category, foreign, foreignCurrency));
                    break;
                case "withdrawal":
                    rows.Add(new(line, ImportKind.Expense, date, description, amount, currency,
                        source, KindOf(sourceType), destination, null, category));
                    break;
                case "deposit" when IsDebtType(sourceType):           // dinero que sale de una deuda (disposición)
                    rows.Add(new(line, ImportKind.Transfer, date, description, amount, currency,
                        source, KindOf(sourceType), destination, KindOf(destinationType), category, foreign, foreignCurrency));
                    break;
                case "deposit":
                    rows.Add(new(line, ImportKind.Income, date, description, amount, currency,
                        destination, KindOf(destinationType), source, null, category));
                    break;
                case "opening balance":
                    rows.Add(new(line, ImportKind.Opening, date, description, amount, currency,
                        destination, KindOf(destinationType), null, null, null));
                    break;
                default:
                    errors.Add(new(line, Tr.T("Tipo de movimiento no reconocido: «{0}».", Get(r, "type"))));
                    break;
            }
        }
        return new ParsedImport(rows, errors, skipped);
    }

    private static bool IsDebtType(string type) => Normalize(type) is "loan" or "debt" or "mortgage";

    private static AccountKind? KindOf(string type) => Normalize(type) switch
    {
        "loan" or "debt" => AccountKind.Loan,
        "mortgage" => AccountKind.Mortgage,
        "cash account" => AccountKind.Cash,
        _ => null,
    };

    // ---- CSV genérico ----------------------------------------------------------------------------------------------

    private static readonly string[] DateNames = ["fecha", "date", "fecha operacion", "fecha valor", "fecha de operacion"];
    private static readonly string[] DescriptionNames = ["descripcion", "description", "concepto", "detalle", "movimiento"];
    private static readonly string[] AmountNames = ["importe", "amount", "monto", "cantidad"];
    private static readonly string[] PayeeNames = ["comercio", "beneficiario", "payee", "destinatario", "merchant", "origen", "contraparte"];
    private static readonly string[] CategoryNames = ["categoria", "category"];

    private static ParsedImport ParseGeneric(List<string[]> table, List<string> header, string? accountName)
    {
        if (string.IsNullOrWhiteSpace(accountName))
            return new ParsedImport([], [new ImportError(1, Tr.T("Elige la cuenta a la que pertenecen los movimientos."))], 0);

        int Find(string[] names) => header.FindIndex(h => names.Contains(h));
        var (dateCol, descCol, amountCol) = (Find(DateNames), Find(DescriptionNames), Find(AmountNames));
        if (dateCol < 0 || amountCol < 0)
            return new ParsedImport([], [new ImportError(1,
                Tr.T("Faltan columnas: hacen falta al menos «fecha» e «importe» (y opcionalmente descripción, comercio y categoría)."))], 0);
        var (payeeCol, categoryCol) = (Find(PayeeNames), Find(CategoryNames));

        static string At(string[] row, int col) => col >= 0 && col < row.Length ? row[col].Trim() : string.Empty;

        var rows = new List<ImportRow>();
        var errors = new List<ImportError>();
        for (var n = 1; n < table.Count; n++)
        {
            var line = n + 1;
            var r = table[n];
            if (!TryDate(At(r, dateCol), out var date)) { errors.Add(new(line, Tr.T("Fecha no válida."))); continue; }
            if (!TryAmount(At(r, amountCol), out var amount) || amount == 0) { errors.Add(new(line, Tr.T("Importe no válido."))); continue; }

            var payee = NullIfEmpty(At(r, payeeCol));
            var description = At(r, descCol);
            rows.Add(new(line, amount < 0 ? ImportKind.Expense : ImportKind.Income, date,
                string.IsNullOrWhiteSpace(description) ? payee ?? string.Empty : description,
                Math.Abs(amount), null, accountName.Trim(), null, payee, null, NullIfEmpty(At(r, categoryCol))));
        }
        return new ParsedImport(rows, errors, 0);
    }

    // ---- Utilidades ------------------------------------------------------------------------------------------------

    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "yyyy/MM/dd", "dd/MM/yy"];

    public static bool TryDate(string? text, out DateOnly date)
    {
        date = default;
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return false;
        // Fecha con hora y zona (ISO 8601): se queda con el día tal como viene escrito, sin convertir de zona.
        if (t.Length > 10 && (t[10] == 'T' || t[10] == ' ')) t = t[..10];
        return DateOnly.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    /// <summary>Acepta «12,50», «12.50», «1.234,56», «1,234.56» y «-12,50».</summary>
    public static bool TryAmount(string? text, out decimal value)
    {
        value = 0;
        var t = text?.Trim().Replace(" ", string.Empty).Replace(" ", string.Empty);
        if (string.IsNullOrEmpty(t)) return false;
        t = t.Trim('€', '$', '£');

        var comma = t.LastIndexOf(',');
        var dot = t.LastIndexOf('.');
        if (comma >= 0 && dot >= 0)
            t = comma > dot ? t.Replace(".", string.Empty).Replace(',', '.') : t.Replace(",", string.Empty);
        else if (comma >= 0)
            t = t.Replace(',', '.');
        else if (dot >= 0 && System.Text.RegularExpressions.Regex.IsMatch(t, @"^-?\d{1,3}(\.\d{3})+$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100)))
            t = t.Replace(".", string.Empty); // «1.234» se entiende como mil doscientos treinta y cuatro

        return decimal.TryParse(t, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out value);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Minúsculas y sin tildes: «Descripción» = «descripcion».</summary>
    private static string Normalize(string s)
    {
        var decomposed = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }
}
