using System.Globalization;
using System.Text;
using System.Text.Json;
using Contabot.Application.Queries;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Ai;

/// <summary>
/// Las herramientas de solo lectura que el modelo puede pedir. Cada una consulta la base de datos con los permisos de quien
/// pregunta y devuelve texto compacto: el modelo no calcula ni recuerda cifras, las pide. Los textos de terceros (comercios,
/// descripciones) se aplanan y recortan igual que en el resumen.
/// </summary>
public sealed class ChatTools(IFinanceQueries finance, Func<CancellationToken, Task<ChatData>> loadOverview)
{
    private const int MaxRangeDays = 3660;
    private const int PageSize = 1000;
    private const int MaxPages = 5;
    private const int MaxGroups = 40;
    private const int MaxCurrencies = 3;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public IReadOnlyList<AiTool> Definitions { get; } =
    [
        new("resumen_hogar",
            "Foto de hoy: cuentas y saldos, tarjetas (corte y lo que falta por pagar), presupuestos del mes, metas, próximos pagos, ingresos y gastos de los últimos meses y los 60 últimos movimientos. Úsala para saldos, deudas, presupuestos y pagos próximos.",
            """{"type":"object","properties":{}}"""),
        new("gastos",
            "Suma gastos (o ingresos) de cualquier rango de fechas, en total o agrupados. Úsala para cualquier pregunta de «cuánto» gasté o ingresé en un periodo (esta semana, un mes, un año, una categoría…).",
            """
            {"type":"object","properties":{
              "desde":{"type":"string","description":"Primer día, AAAA-MM-DD"},
              "hasta":{"type":"string","description":"Último día incluido, AAAA-MM-DD"},
              "agrupar_por":{"type":"string","enum":["total","dia","semana","mes","categoria","comercio"],"description":"Por defecto total"},
              "tipo":{"type":"string","enum":["gasto","ingreso"],"description":"Por defecto gasto"},
              "moneda":{"type":"string","description":"Código de moneda, p. ej. DOP. Sin valor, todas las que haya (cada una por separado)"},
              "categoria":{"type":"string","description":"Solo movimientos cuya categoría contenga este texto"}
            },"required":["desde","hasta"]}
            """),
        new("buscar_movimientos",
            "Busca movimientos concretos en TODO el historial por texto (comercio, descripción o categoría) y/o fechas. Devuelve los más recientes, con el total y el número de coincidencias.",
            """
            {"type":"object","properties":{
              "texto":{"type":"string","description":"Parte del comercio, la descripción o la categoría"},
              "desde":{"type":"string","description":"AAAA-MM-DD"},
              "hasta":{"type":"string","description":"AAAA-MM-DD"},
              "tipo":{"type":"string","enum":["gasto","ingreso","transferencia","cualquiera"],"description":"Por defecto cualquiera"},
              "maximo":{"type":"integer","description":"Cuántos movimientos listar (1 a 40, por defecto 15)"}
            }}
            """),
    ];

    public async Task<string> RunAsync(AiToolCall call, CancellationToken ct)
    {
        try
        {
            using var args = JsonDocument.Parse(string.IsNullOrWhiteSpace(call.Arguments) ? "{}" : call.Arguments);
            var a = args.RootElement.ValueKind == JsonValueKind.Object ? args.RootElement : default;
            return call.Name switch
            {
                "resumen_hogar" => ChatSnapshot.Render(await loadOverview(ct)),
                "gastos" => await SumAsync(a, ct),
                "buscar_movimientos" => await SearchAsync(a, ct),
                _ => $"Error: no existe la herramienta «{Clean(call.Name)}». Usa solo: resumen_hogar, gastos, buscar_movimientos.",
            };
        }
        catch (JsonException) { return "Error: los argumentos no son un JSON válido."; }
    }

    // -- gastos -----------------------------------------------------------------------------------------------------

    private async Task<string> SumAsync(JsonElement a, CancellationToken ct)
    {
        if (!Range(a, out var from, out var to, out var error)) return error;
        var income = Str(a, "tipo") is "ingreso" or "ingresos";
        var type = income ? TransactionType.Income : TransactionType.Expense;
        var group = Str(a, "agrupar_por")?.ToLowerInvariant() ?? "total";
        var category = Str(a, "categoria");

        var all = (await FetchAsync(new TransactionFilter(from, to, Search: null, Currency: Str(a, "moneda")?.ToUpperInvariant()), ct)).Where(t => t.Type == type);
        if (!string.IsNullOrWhiteSpace(category))
            all = all.Where(t => (t.CategoryName ?? string.Empty).Contains(category, StringComparison.OrdinalIgnoreCase));

        var label = income ? "INGRESOS" : "GASTOS";
        var byCurrency = all.GroupBy(t => t.Currency).OrderByDescending(g => g.Count()).Take(MaxCurrencies).ToList();
        if (byCurrency.Count == 0) return $"{label} del {from:yyyy-MM-dd} al {to:yyyy-MM-dd}: no hay movimientos.";

        var sb = new StringBuilder();
        foreach (var cur in byCurrency)
        {
            sb.AppendLine($"{label} del {from:yyyy-MM-dd} al {to:yyyy-MM-dd} en {cur.Key}: total {Money(cur.Sum(t => t.Amount))} ({cur.Count()} movimientos)");
            if (group == "total") continue;

            IEnumerable<IGrouping<string, TransactionDto>> groups = group switch
            {
                "dia" => cur.GroupBy(t => t.Date.ToString("yyyy-MM-dd")).OrderBy(g => g.Key),
                "semana" => cur.GroupBy(t => "semana del " + Monday(t.Date).ToString("yyyy-MM-dd")).OrderBy(g => g.Key),
                "mes" => cur.GroupBy(t => t.Date.ToString("yyyy-MM")).OrderBy(g => g.Key),
                "categoria" => cur.GroupBy(t => Clean(t.CategoryName ?? "sin categoría")).OrderByDescending(g => g.Sum(t => t.Amount)),
                "comercio" => cur.GroupBy(t => Clean(income ? t.SourceName : t.DestinationName)).OrderByDescending(g => g.Sum(t => t.Amount)),
                _ => [],
            };
            var rows = groups.ToList();
            if (rows.Count == 0) { sb.AppendLine("(agrupar_por no válido: usa total, dia, semana, mes, categoria o comercio)"); continue; }
            foreach (var g in rows.Take(MaxGroups)) sb.AppendLine($"- {g.Key}: {Money(g.Sum(t => t.Amount))} ({g.Count()})");
            if (rows.Count > MaxGroups) sb.AppendLine($"(y {rows.Count - MaxGroups} grupos más)");
        }
        return sb.ToString().TrimEnd();
    }

    // -- buscar_movimientos -----------------------------------------------------------------------------------------

    private async Task<string> SearchAsync(JsonElement a, CancellationToken ct)
    {
        DateOnly? from = null, to = null;
        if (Str(a, "desde") is { } f) { if (!Date(f, out var d)) return "Error: «desde» debe ser AAAA-MM-DD."; from = d; }
        if (Str(a, "hasta") is { } h) { if (!Date(h, out var d)) return "Error: «hasta» debe ser AAAA-MM-DD."; to = d; }
        var max = Math.Clamp(Int(a, "maximo") ?? 15, 1, 40);
        var wanted = Str(a, "tipo")?.ToLowerInvariant() switch
        {
            "gasto" => TransactionType.Expense,
            "ingreso" => TransactionType.Income,
            "transferencia" => TransactionType.Transfer,
            _ => (TransactionType?)null,
        };

        var found = (await FetchAsync(new TransactionFilter(from, to, Search: Str(a, "texto")), ct)).Where(t => wanted is null || t.Type == wanted).ToList();
        if (found.Count == 0) return "No hay movimientos que coincidan.";

        var sb = new StringBuilder();
        sb.AppendLine($"{found.Count} movimientos coinciden{(found.Count >= PageSize * MaxPages ? " (al menos)" : string.Empty)}. " +
            "Suma por moneda: " + string.Join("; ", found.Where(t => t.Type != TransactionType.Transfer).GroupBy(t => t.Currency).Select(g => $"{Money(g.Sum(t => t.Amount))} {g.Key}")));
        sb.AppendLine($"Los {Math.Min(max, found.Count)} más recientes (fecha | descripción | tipo | importe | origen → destino | categoría):");
        foreach (var t in found.OrderByDescending(t => t.Date).Take(max))
            sb.AppendLine($"{t.Date:yyyy-MM-dd} | {Clean(t.Description)} | {t.Type} | {Money(t.Amount)} {t.Currency} | {Clean(t.SourceName)} → {Clean(t.DestinationName)} | {Clean(t.CategoryName ?? "sin categoría")}");
        return sb.ToString().TrimEnd();
    }

    // -- utilidades -------------------------------------------------------------------------------------------------

    private async Task<List<TransactionDto>> FetchAsync(TransactionFilter filter, CancellationToken ct)
    {
        var all = new List<TransactionDto>();
        for (var page = 0; page < MaxPages; page++)
        {
            var rows = await finance.GetTransactionsAsync(filter with { Take = PageSize, Skip = page * PageSize }, ct);
            all.AddRange(rows);
            if (rows.Count < PageSize) break;
        }
        return all;
    }

    private static bool Range(JsonElement a, out DateOnly from, out DateOnly to, out string error)
    {
        from = to = default;
        error = string.Empty;
        if (!Date(Str(a, "desde"), out from) || !Date(Str(a, "hasta"), out to)) { error = "Error: «desde» y «hasta» son obligatorios y deben ser AAAA-MM-DD."; return false; }
        if (to < from) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > MaxRangeDays) { error = "Error: el rango es demasiado largo (máximo 10 años)."; return false; }
        return true;
    }

    private static bool Date(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", Inv, DateTimeStyles.None, out date);

    private static DateOnly Monday(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    private static string? Str(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

    private static int? Int(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : int.TryParse(v.ToString(), out var m) ? m : null
            : null;

    private static string Money(decimal v) => v.ToString("0.##", Inv);
    private static string Clean(string? text) => ChatSnapshot.Clean(text);
}
