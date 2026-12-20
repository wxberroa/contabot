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
public sealed partial class ChatTools(
    IFinanceQueries finance, Func<CancellationToken, Task<ChatData>> loadOverview, DateOnly today,
    Contabot.Application.Statements.IStatementStore? statements = null,
    Func<string, CancellationToken, Task<Contabot.Domain.Categories.CategoryId?>>? categorize = null)
{
    private const int MaxRangeDays = 3660;
    private const int PageSize = 1000;
    private const int MaxPages = 5;
    private const int MaxGroups = 40;
    private const int MaxCurrencies = 3;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Las gráficas que el modelo ha pedido en esta respuesta, con sus datos reales.</summary>
    public List<ChatChart> Charts { get; } = [];

    /// <summary>Movimientos que el modelo propone registrar: nada se guarda hasta que la persona los confirma.</summary>
    public List<ChatProposal> Proposals { get; } = [];

    /// <summary>La conciliación del estado de cuenta de esta respuesta, si se pidió: sus faltantes esperan confirmación.</summary>
    public ChatReconciliation? Reconciliation { get; private set; }

    /// <summary>Las herramientas del estado de cuenta solo se ofrecen cuando la persona adjuntó uno: así el prompt se mantiene corto.</summary>
    public IReadOnlyList<AiTool> Definitions => statements is null ? BaseDefinitions : [.. BaseDefinitions, .. StatementDefinitions];

    private static readonly IReadOnlyList<AiTool> BaseDefinitions =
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
        new("grafica",
            "Dibuja una gráfica REAL en la pantalla del usuario para cualquier rango de fechas. Úsala siempre que pidan una gráfica o un gráfico (también «solo de esta semana», «de enero a marzo»…). Después comenta en una frase lo que muestra.",
            """
            {"type":"object","properties":{
              "serie":{"type":"string","enum":["gastos","ingresos","ingresos_gastos","categorias"],"description":"Qué dibujar. categorias = en qué se fue el gasto"},
              "desde":{"type":"string","description":"Primer día, AAAA-MM-DD"},
              "hasta":{"type":"string","description":"Último día incluido, AAAA-MM-DD"},
              "agrupar_por":{"type":"string","enum":["dia","semana","mes"],"description":"Una columna por día, semana o mes. Por defecto según la longitud del rango"},
              "moneda":{"type":"string","description":"Código de moneda. Sin valor, la más usada en ese rango"}
            },"required":["serie","desde","hasta"]}
            """),
        new("proponer_movimiento",
            "Prepara un gasto o ingreso que la persona cuenta que quiere registrar («gasté 450 en el súper con la Visa»). NO lo guarda: le aparece una tarjeta para que lo confirme. Si falta el importe, el comercio o la cuenta, pregúntaselo antes.",
            """
            {"type":"object","properties":{
              "tipo":{"type":"string","enum":["gasto","ingreso"],"description":"Por defecto gasto"},
              "monto":{"type":"number","description":"Importe en positivo"},
              "comercio":{"type":"string","description":"A quién se pagó (o quién pagó, en un ingreso)"},
              "cuenta":{"type":"string","description":"Nombre de la cuenta o tarjeta usada; opcional si solo hay una"},
              "categoria":{"type":"string","description":"Categoría, si la dijo"},
              "descripcion":{"type":"string","description":"Nota opcional"},
              "fecha":{"type":"string","description":"AAAA-MM-DD; sin valor, hoy"}
            },"required":["monto","comercio"]}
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
                "leer_estado_cuenta" when statements is not null => ReadStatement(a),
                "conciliar_estado" when statements is not null => await ReconcileStatementAsync(a, ct),
                "grafica" => await ChartAsync(a, ct),
                "proponer_movimiento" => await ProposeAsync(a, ct),
                _ => $"Error: no existe la herramienta «{Clean(call.Name)}». Usa solo: {(statements is null ? "resumen_hogar, gastos, grafica, buscar_movimientos, proponer_movimiento" : "resumen_hogar, gastos, grafica, buscar_movimientos, proponer_movimiento, leer_estado_cuenta, conciliar_estado")}.",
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

    // -- proponer_movimiento ----------------------------------------------------------------------------------------

    private const int MaxProposals = 3;

    private async Task<string> ProposeAsync(JsonElement a, CancellationToken ct)
    {
        if (Proposals.Count >= MaxProposals) return "Error: ya hay tres propuestas pendientes; que las confirme o las descarte primero.";
        var income = Str(a, "tipo")?.ToLowerInvariant() is "ingreso" or "ingresos" or "income";
        var amount = Decimal(a, "monto");
        if (amount is not > 0m) return "Error: falta el importe (monto), que debe ser mayor que cero. Pregúntaselo a la persona.";
        var payee = Str(a, "comercio");
        if (payee is null) return "Error: falta el comercio (a quién se pagó). Pregúntaselo a la persona.";
        var date = today;
        if (Str(a, "fecha") is { } f && !Date(f, out date)) return "Error: «fecha» debe ser AAAA-MM-DD.";

        var accounts = (await finance.GetOwnAccountsAsync(ct))
            .Where(x => x.IsActive && x.Kind is not (Contabot.Domain.Accounts.AccountKind.Loan or Contabot.Domain.Accounts.AccountKind.Mortgage)).ToList();
        var names = string.Join(", ", accounts.Select(x => $"«{Clean(x.Name)}»"));
        AccountDto? account;
        if (Str(a, "cuenta") is { } wanted)
        {
            var key = Fold(wanted);
            var hits = accounts.Where(x => Fold(x.Name) == key).ToList();
            if (hits.Count == 0) hits = accounts.Where(x => Fold(x.Name).Contains(key) || key.Contains(Fold(x.Name))).ToList();
            if (hits.Count == 0) return $"Error: no hay ninguna cuenta como «{Clean(wanted)}». Cuentas: {names}. Pregúntale con cuál.";
            if (hits.Count > 1) return $"Error: «{Clean(wanted)}» coincide con varias cuentas: {string.Join(", ", hits.Select(x => $"«{Clean(x.Name)}»"))}. Pregúntale con cuál.";
            account = hits[0];
        }
        else if (accounts.Count == 1) account = accounts[0];
        else return $"Error: falta la cuenta. Cuentas: {names}. Pregúntale con cuál.";

        CategoryDto? category = null;
        if (Str(a, "categoria") is { } cat)
        {
            var key = Fold(cat);
            var all = await finance.GetCategoriesAsync(ct);
            category = all.FirstOrDefault(x => Fold(x.Name) == key) ?? all.FirstOrDefault(x => Fold(x.Name).Contains(key) || key.Contains(Fold(x.Name)));
        }

        Proposals.Add(new ChatProposal(income ? "income" : "expense", date, amount.Value, account.Currency, account.Id.Value, account.Name,
            Clean(payee), Str(a, "descripcion") is { } d ? Clean(d) : null, category?.Id.Value, category?.Name));
        return $"Propuesta preparada y mostrada a la persona, PENDIENTE de que la confirme (todavía NO está guardada): {(income ? "ingreso" : "gasto")} de {Money(amount.Value)} {account.Currency} " +
               $"con «{Clean(payee)}» en la cuenta «{Clean(account.Name)}», {date:yyyy-MM-dd}, categoría {(category is null ? "sin categoría" : Clean(category.Name))}. " +
               "Díselo en una frase y que la confirme en la tarjeta; nunca digas que ya se registró.";
    }

    private static string Fold(string text) =>
        new string(text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant().Trim();

    private static decimal? Decimal(JsonElement a, string name)
    {
        if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var n)) return n;
        return v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString()?.Replace(',', '.'), NumberStyles.Number, Inv, out var m) ? m : null;
    }

    // -- grafica ----------------------------------------------------------------------------------------------------

    private const int MaxPoints = 62;
    private const int MaxChartsPerAnswer = 2;

    private async Task<string> ChartAsync(JsonElement a, CancellationToken ct)
    {
        if (Charts.Count >= MaxChartsPerAnswer) return "Error: ya hay dos gráficas en esta respuesta; comenta las que tienes.";
        if (!Range(a, out var from, out var to, out var error)) return error;
        var serie = Serie(Str(a, "serie"));

        var rows = (await FetchAsync(new TransactionFilter(from, to, Currency: Str(a, "moneda")?.ToUpperInvariant()), ct))
            .Where(t => t.Type is Contabot.Domain.Transactions.TransactionType.Expense or Contabot.Domain.Transactions.TransactionType.Income).ToList();
        if (rows.Count == 0) return $"No hay movimientos entre {from:yyyy-MM-dd} y {to:yyyy-MM-dd}: no se dibujó ninguna gráfica.";
        var currency = Str(a, "moneda")?.ToUpperInvariant() ?? rows.GroupBy(t => t.Currency).OrderByDescending(g => g.Count()).First().Key;
        rows = rows.Where(t => t.Currency == currency).ToList();
        var expenses = rows.Where(t => t.Type == Contabot.Domain.Transactions.TransactionType.Expense).ToList();
        var incomes = rows.Where(t => t.Type == Contabot.Domain.Transactions.TransactionType.Income).ToList();

        ChatChart chart;
        var sb = new StringBuilder();
        if (serie == "categorias")
        {
            var top = expenses.GroupBy(t => Clean(t.CategoryName ?? "sin categoría")).Select(g => (Name: g.Key, Total: g.Sum(t => t.Amount)))
                .OrderByDescending(g => g.Total).Take(8).ToList();
            if (top.Count == 0) return "No hay gastos en ese rango: no se dibujó ninguna gráfica.";
            chart = new ChatChart("rango-categorias", ChatChartKind.Bars, currency, false, [], top.Select(x => x.Name).ToList(), [new("expense", top.Select(x => x.Total).ToList())], false, from, to);
            sb.AppendLine($"Gráfica de gasto por categoría mostrada al usuario ({from:yyyy-MM-dd} a {to:yyyy-MM-dd}, {currency}):");
            foreach (var x in top) sb.AppendLine($"- {x.Name}: {Money(x.Total)}");
        }
        else
        {
            var grain = Str(a, "agrupar_por")?.ToLowerInvariant();
            var days = to.DayNumber - from.DayNumber + 1;
            if (grain is not ("dia" or "semana" or "mes")) grain = days <= 45 ? "dia" : days <= 200 ? "semana" : "mes";
            var buckets = Buckets(from, to, grain);
            // Una sola «semana» para una semana (o un solo «mes» para un mes) no es una gráfica: se baja a días.
            if (buckets.Count < 3 && days <= 45 && grain != "dia") { grain = "dia"; buckets = Buckets(from, to, grain); }
            if (buckets.Count > MaxPoints) return $"Error: con agrupar_por {grain} saldrían {buckets.Count} columnas (máximo {MaxPoints}). Usa una agrupación mayor o un rango menor.";

            decimal[] Sum(List<TransactionDto> list) => buckets.Select(b => list.Where(t => Start(t.Date, grain) == b).Sum(t => t.Amount)).ToArray();
            var series = new List<ChatChartSeries>();
            if (serie is "ingresos" or "ingresos_gastos") series.Add(new("income", Sum(incomes)));
            if (serie is "gastos" or "ingresos_gastos") series.Add(new("expense", Sum(expenses)));
            var inProgress = grain != "dia" && to >= today && Start(today, grain) == buckets[^1];
            chart = new ChatChart($"rango-{serie.Replace('_', '-')}", ChatChartKind.Columns, currency, grain != "mes", buckets, [], series, inProgress, from, to, grain);

            sb.AppendLine($"Gráfica de {serie.Replace('_', ' ')} por {grain} mostrada al usuario ({from:yyyy-MM-dd} a {to:yyyy-MM-dd}, {currency}). Valores:");
            for (var i = 0; i < buckets.Count; i++)
                sb.AppendLine($"- {buckets[i]:yyyy-MM-dd}: " + string.Join(", ", series.Select(s => $"{(s.Role == "income" ? "ingresos" : "gastos")} {Money(s.Values[i])}")));
        }
        Charts.Add(chart);
        sb.AppendLine("Ya se ve en pantalla: no la describas con dibujos; comenta en una frase lo que muestra.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Los modelos pequeños escriben «gastos vs ingresos» o «gasto por categoría»: se interpreta por sus palabras.</summary>
    private static string Serie(string? text)
    {
        var t = text?.ToLowerInvariant() ?? string.Empty;
        if (t.Contains("categor")) return "categorias";
        var income = t.Contains("ingres") || t.Contains("income");
        var spending = t.Contains("gast") || t.Contains("expens") || t.Contains("spend");
        return income && spending ? "ingresos_gastos" : income ? "ingresos" : "gastos";
    }

    private static DateOnly Start(DateOnly d, string grain) => grain switch { "semana" => Monday(d), "mes" => new DateOnly(d.Year, d.Month, 1), _ => d };

    private static List<DateOnly> Buckets(DateOnly from, DateOnly to, string grain)
    {
        var list = new List<DateOnly>();
        for (var b = Start(from, grain); b <= to && list.Count <= MaxPoints; b = grain switch { "semana" => b.AddDays(7), "mes" => b.AddMonths(1), _ => b.AddDays(1) }) list.Add(b);
        return list;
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
