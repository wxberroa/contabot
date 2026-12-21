using System.Globalization;
using System.Text;

namespace Contabot.Application.Import;

/// <summary>
/// Qué columna del CSV es cada dato. Los nombres son los de la cabecera (sin distinguir mayúsculas ni tildes).
/// El importe viene en una columna firmada (<see cref="Amount"/>), o separado en salidas y entradas
/// (<see cref="Outflow"/> / <see cref="Inflow"/>), o siempre positivo con una columna que dice si es cargo o abono
/// (<see cref="TypeColumn"/>).
/// </summary>
public sealed record ImportMapping(
    string? Date, string? Amount, string? Description = null, string? Payee = null, string? Category = null,
    string? Outflow = null, string? Inflow = null, string? TypeColumn = null, bool MonthFirst = false)
{
    public bool HasAmount => !string.IsNullOrWhiteSpace(Amount) || !string.IsNullOrWhiteSpace(Outflow) || !string.IsNullOrWhiteSpace(Inflow);

    private static readonly string[] DateNames = ["fecha", "date", "fecha operacion", "fecha valor", "fecha de operacion"];
    private static readonly string[] DescriptionNames = ["descripcion", "description", "concepto", "detalle", "movimiento"];
    private static readonly string[] AmountNames = ["importe", "amount", "monto", "cantidad"];
    private static readonly string[] PayeeNames = ["comercio", "beneficiario", "payee", "destinatario", "merchant", "origen", "contraparte"];
    private static readonly string[] CategoryNames = ["categoria", "category"];

    /// <summary>El mapeo por nombres de columna habituales (español e inglés), para un CSV de banco o de hoja de cálculo.</summary>
    public static ImportMapping Guess(IReadOnlyList<string> header)
    {
        string? Find(string[] names) => header.FirstOrDefault(h => names.Contains(ImportParser.Normalize(h)));
        return new ImportMapping(Find(DateNames), Find(AmountNames), Find(DescriptionNames), Find(PayeeNames), Find(CategoryNames));
    }
}

/// <summary>Aplicaciones de las que se puede traer el historial exportado: sus columnas ya vienen mapeadas.</summary>
public enum ImportPreset
{
    /// <summary>Reconoce el archivo por sus columnas; si no es de ninguna app, usa los nombres habituales.</summary>
    Auto,
    Ynab,
    Mint,
    Actual,
    /// <summary>Las columnas las elige la persona.</summary>
    Custom,
}

public static class ImportPresets
{
    private static readonly ImportMapping Ynab = new(
        Date: "Date", Amount: null, Description: "Memo", Payee: "Payee", Category: "Category", Outflow: "Outflow", Inflow: "Inflow");

    private static readonly ImportMapping Mint = new(
        Date: "Date", Amount: "Amount", Description: "Description", Payee: "Original Description", Category: "Category",
        TypeColumn: "Transaction Type", MonthFirst: true);

    private static readonly ImportMapping Actual = new(
        Date: "Date", Amount: "Amount", Description: "Notes", Payee: "Payee", Category: "Category");

    /// <summary>El mapeo de una app, o null si el preset no es una app concreta.</summary>
    public static ImportMapping? Get(ImportPreset preset) => preset switch
    {
        ImportPreset.Ynab => Ynab,
        ImportPreset.Mint => Mint,
        ImportPreset.Actual => Actual,
        _ => null,
    };

    /// <summary>Adivina de qué app es el archivo por sus columnas; null si no reconoce ninguna.</summary>
    public static ImportPreset? Detect(IReadOnlyList<string> header)
    {
        var h = header.Select(ImportParser.Normalize).ToHashSet();
        if (h.Contains("outflow") && h.Contains("inflow")) return ImportPreset.Ynab;
        if (h.Contains("transaction type") && h.Contains("original description")) return ImportPreset.Mint;
        if (h.Contains("payee") && h.Contains("notes") && h.Contains("cleared") && h.Contains("amount")) return ImportPreset.Actual;
        return null;
    }

    /// <summary>El mapeo que se usará: el de la app (elegida o reconocida) o el de nombres habituales.</summary>
    public static ImportMapping Resolve(ImportPreset preset, IReadOnlyList<string> header, ImportMapping? custom)
    {
        if (preset == ImportPreset.Custom && custom is not null) return custom;
        var chosen = preset == ImportPreset.Auto ? Detect(header) ?? ImportPreset.Auto : preset;
        return Get(chosen) ?? ImportMapping.Guess(header);
    }
}
