using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Security;
using Contabot.Domain.Transactions;
using Contabot.Web.Services;

namespace Contabot.Web.Api.Mcp;

/// <summary>
/// Las herramientas que Contabot ofrece por MCP. Reutilizan las mismas consultas y comandos que la API REST,
/// de modo que las reglas (monedas, deudas, transferencias) son idénticas y no hay un segundo camino a los datos.
/// </summary>
public sealed class McpToolbox(
    IFinanceQueries finance,
    IStatsQueries stats,
    IBudgetQueries budgets,
    IUpcomingQueries upcoming,
    ICommandHandler<RecordTransactionCommand, RecordedTransaction> record,
    TimeProvider clock)
{
    private static readonly JsonSerializerOptions Output = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    private const string TString = "string";
    private const string TInteger = "integer";
    private const string AccountKey = "accountId";
    private const string CategoryKey = "categoryId";
    private const string CurrencyKey = "currency";

    public IReadOnlyList<McpTool> Build() =>
    [
        new("list_accounts",
            "Lista las cuentas propias con su saldo. Las deudas (tarjetas, préstamos) tienen saldo negativo. Devuelve los ids que necesitan otras herramientas.",
            ApiScope.AccountsRead, Schema(), ListAccountsAsync),
        new("list_categories", "Lista las categorías de gasto con su id.", ApiScope.CategoriesRead, Schema(), ListCategoriesAsync),
        new("list_transactions",
            "Lista movimientos, del más reciente al más antiguo. Filtra por fechas (AAAA-MM-DD), cuenta, categoría o texto; take máx. 200 (por defecto 50).",
            ApiScope.TransactionsRead,
            Schema(("from", TString, "Fecha inicial AAAA-MM-DD"), ("to", TString, "Fecha final AAAA-MM-DD"),
                (AccountKey, TString, "Id de la cuenta"), (CategoryKey, TString, "Id de la categoría"),
                ("search", TString, "Texto a buscar en la descripción o el comercio"), ("take", TInteger, "Cuántos devolver (1-200)"),
                ("skip", TInteger, "Cuántos saltar")),
            ListTransactionsAsync),
        new("get_summary",
            "Resumen de un mes en una divisa: activos, deudas, patrimonio, ingresos, gastos y gasto por categoría.",
            ApiScope.SummaryRead, Schema(("month", TString, "Mes AAAA-MM (por defecto el actual)"), (CurrencyKey, TString, "Código de divisa, p. ej. USD")),
            GetSummaryAsync),
        new("get_budgets",
            "Presupuestos de un mes: límite, gastado y porcentaje por categoría.",
            ApiScope.SummaryRead, Schema(("month", TString, "Mes AAAA-MM (por defecto el actual)"), (CurrencyKey, TString, "Código de divisa")),
            GetBudgetsAsync),
        new("get_upcoming",
            "Próximos pagos: recurrentes que tocan y fechas límite de tarjetas.",
            ApiScope.SummaryRead, Schema(("days", TInteger, "Ventana en días (1-90, por defecto 14)")), GetUpcomingAsync),
        new("get_stats",
            "Estadísticas de los últimos meses: ingresos, gastos, ahorro, patrimonio, categorías y gastos hormiga.",
            ApiScope.StatsRead, Schema(("months", TInteger, "Meses (1-24, por defecto 6)"), (CurrencyKey, TString, "Código de divisa")),
            GetStatsAsync),
        new("create_transaction",
            "Registra un movimiento. type: expense, income o transfer. amount siempre positivo. accountId es tu cuenta " +
            "(origen del gasto/transferencia, destino del ingreso); las transferencias necesitan targetAccountId (pagar una tarjeta es una transferencia a ella).",
            ApiScope.TransactionsWrite,
            Schema(required: ["type", "date", "amount", "accountId"],
                ("type", TString, "expense | income | transfer"), ("date", TString, "Fecha AAAA-MM-DD"), ("amount", "number", "Importe positivo"),
                (AccountKey, TString, "Id de tu cuenta"), ("description", TString, "Descripción"), ("payee", TString, "Comercio o fuente"),
                ("targetAccountId", TString, "Solo transferencias: cuenta destino"), (CategoryKey, TString, "Id de la categoría")),
            CreateTransactionAsync, ReadOnly: false),
    ];

    private async Task<McpToolResult> ListAccountsAsync(JsonElement args, CancellationToken ct)
    {
        var statements = (await finance.GetCardStatementsAsync(Today, ct)).ToDictionary(s => s.AccountId);
        var accounts = (await finance.GetOwnAccountsAsync(ct)).Select(a => ApiAccount.From(a, statements.GetValueOrDefault(a.Id)));
        return Json(accounts);
    }

    private async Task<McpToolResult> ListCategoriesAsync(JsonElement args, CancellationToken ct) =>
        Json((await finance.GetCategoriesAsync(ct)).Select(ApiCategory.From));

    private async Task<McpToolResult> ListTransactionsAsync(JsonElement args, CancellationToken ct)
    {
        var filter = new TransactionFilter(
            Date(args, "from"), Date(args, "to"),
            Guid(args, AccountKey) is { } a ? new AccountId(a) : null,
            Guid(args, CategoryKey) is { } c ? new CategoryId(c) : null,
            Text(args, "search"), Math.Clamp(Int(args, "take") ?? 50, 1, 200), Skip: Math.Max(Int(args, "skip") ?? 0, 0));
        return Json((await finance.GetTransactionsAsync(filter, ct)).Select(ApiTransaction.From));
    }

    private async Task<McpToolResult> GetSummaryAsync(JsonElement args, CancellationToken ct)
    {
        if (!TryMonth(args, out var first, out var failure)) return failure!;
        return Json(ApiSummary.From(await finance.GetDashboardAsync(first, Text(args, CurrencyKey), ct), first));
    }

    private async Task<McpToolResult> GetBudgetsAsync(JsonElement args, CancellationToken ct)
    {
        if (!TryMonth(args, out var first, out var failure)) return failure!;
        var code = Text(args, CurrencyKey) ?? (await finance.GetDashboardAsync(first, null, ct)).Currency;
        return Json(ApiBudgets.From(await budgets.GetAsync(first, code, ct)));
    }

    private async Task<McpToolResult> GetUpcomingAsync(JsonElement args, CancellationToken ct) =>
        Json(ApiUpcoming.From(await upcoming.GetAsync(Today, Math.Clamp(Int(args, "days") ?? 14, 1, 90), ct)));

    private async Task<McpToolResult> GetStatsAsync(JsonElement args, CancellationToken ct) =>
        Json(await stats.GetAsync(new StatsRequest(Today, Math.Clamp(Int(args, "months") ?? 6, 1, 24), Text(args, CurrencyKey), null, null), ct));

    private async Task<McpToolResult> CreateTransactionAsync(JsonElement args, CancellationToken ct)
    {
        if (!Enum.TryParse<TransactionType>(Text(args, "type"), ignoreCase: true, out var type))
            return Fail("type debe ser expense, income o transfer.");
        if (Date(args, "date") is not { } date) return Fail("date es obligatorio con el formato AAAA-MM-DD.");
        if (Decimal(args, "amount") is not { } amount) return Fail("amount es obligatorio y debe ser un número.");
        if (Guid(args, AccountKey) is not { } account) return Fail("accountId es obligatorio (usa list_accounts).");

        var result = await record.HandleAsync(new RecordTransactionCommand(
            type, date, amount, new AccountId(account), Text(args, "description"), Text(args, "payee"),
            Guid(args, "targetAccountId") is { } t ? new AccountId(t) : null,
            Guid(args, CategoryKey) is { } c ? new CategoryId(c) : null, null, null), ct);

        return result.IsFailure
            ? Fail(Loc.OfError(result.Error!))
            : Json(new CreatedTransaction(result.Value.Id.Value, result.Value.Replayed));
    }

    // ---- lectura de argumentos: tolerante con el tipo (los modelos a veces mandan "5" en vez de 5) ----

    private static string? Text(JsonElement a, string name) =>
        a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

    private static DateOnly? Date(JsonElement a, string name) =>
        Text(a, name) is { } s && DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private static Guid? Guid(JsonElement a, string name) =>
        Text(a, name) is { } s && System.Guid.TryParse(s, out var g) ? g : null;

    private static int? Int(JsonElement a, string name) =>
        Number(a, name) is { } n && n == Math.Truncate(n) && Math.Abs(n) < int.MaxValue ? (int)n : null;

    private static decimal? Decimal(JsonElement a, string name) => Number(a, name);

    private static decimal? Number(JsonElement a, string name)
    {
        if (!a.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetDecimal(out var d) ? d : null;
        return v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) ? s : null;
    }

    private bool TryMonth(JsonElement args, out DateOnly first, out McpToolResult? failure)
    {
        failure = null;
        var text = Text(args, "month");
        var target = Today;
        if (text is not null && !DateOnly.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out target))
        {
            first = default;
            failure = Fail("month debe tener el formato AAAA-MM (por ejemplo 2026-12).");
            return false;
        }
        first = new DateOnly(target.Year, target.Month, 1);
        return true;
    }

    private static McpToolResult Json(object value) => new(JsonSerializer.Serialize(value, Output));

    private static McpToolResult Fail(string message) => new(message, IsError: true);

    private static JsonObject Schema(params (string Name, string Type, string Description)[] properties) => Schema([], properties);

    private static JsonObject Schema(string[] required, params (string Name, string Type, string Description)[] properties)
    {
        var props = new JsonObject();
        foreach (var (name, type, description) in properties)
            props[name] = new JsonObject { ["type"] = type, ["description"] = description };
        var schema = new JsonObject { ["type"] = "object", ["properties"] = props };
        if (required.Length > 0) schema["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)).ToArray());
        return schema;
    }
}
