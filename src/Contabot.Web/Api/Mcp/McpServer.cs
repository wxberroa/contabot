using System.Text.Json;
using System.Text.Json.Nodes;
using Contabot.Domain.Security;

namespace Contabot.Web.Api.Mcp;

/// <summary>Resultado de ejecutar una herramienta: texto para el modelo y si fue un fallo (el modelo debe poder leerlo y reaccionar).</summary>
public sealed record McpToolResult(string Text, bool IsError = false);

/// <summary>Una herramienta que un cliente MCP puede invocar. Solo se ofrece si el token tiene su permiso.</summary>
public sealed record McpTool(
    string Name,
    string Description,
    ApiScope Scope,
    JsonObject InputSchema,
    Func<JsonElement, CancellationToken, Task<McpToolResult>> Run,
    bool ReadOnly = true);

/// <summary>
/// Servidor MCP mínimo (Model Context Protocol, transporte HTTP «streamable» con respuesta JSON): un cliente como
/// Claude Desktop o Cursor le pregunta por tus finanzas con las mismas llaves y permisos que la API.
/// Solo implementa herramientas; es suficiente para que un asistente consulte y registre movimientos.
/// </summary>
public sealed class McpServer(IReadOnlyList<McpTool> tools, string serverVersion)
{
    public const string LatestProtocol = "2025-06-18";
    private static readonly string[] SupportedProtocols = [LatestProtocol, "2025-03-26", "2024-11-05"];

    private const int ParseError = -32700;
    private const int InvalidRequest = -32600;
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;

    /// <summary>Procesa un mensaje JSON-RPC. Devuelve la respuesta, o <c>null</c> si era una notificación (sin respuesta).</summary>
    public async Task<string?> HandleAsync(string body, IReadOnlySet<ApiScope> granted, CancellationToken ct)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(body); }
        catch (JsonException) { return Error(null, ParseError, "JSON no válido."); }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
                return Error(null, InvalidRequest, "Se esperaba un mensaje JSON-RPC con «method».");

            var hasId = root.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number;
            var method = methodElement.GetString()!;
            var parameters = root.TryGetProperty("params", out var p) ? p : default;

            if (!hasId) return null;   // notificación (initialized, cancelled…): no se responde

            return method switch
            {
                "initialize" => Result(id, Initialize(parameters)),
                "ping" => Result(id, new JsonObject()),
                "tools/list" => Result(id, ListTools(granted)),
                "tools/call" => await CallAsync(id, parameters, granted, ct),
                _ => Error(id, MethodNotFound, $"Método no soportado: {method}"),
            };
        }
    }

    private JsonObject Initialize(JsonElement parameters)
    {
        var requested = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("protocolVersion", out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;
        return new JsonObject
        {
            ["protocolVersion"] = requested is not null && SupportedProtocols.Contains(requested) ? requested : LatestProtocol,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "contabot", ["version"] = serverVersion },
            ["instructions"] = "Contabot: finanzas del hogar. Los importes en un movimiento son positivos; el tipo (expense, income, transfer) indica el sentido. " +
                "Antes de crear un movimiento consulta las cuentas y categorías para usar sus ids.",
        };
    }

    private JsonObject ListTools(IReadOnlySet<ApiScope> granted)
    {
        var list = new JsonArray();
        foreach (var tool in tools.Where(t => granted.Contains(t.Scope)))
            list.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = tool.InputSchema.DeepClone(),
                ["annotations"] = new JsonObject { ["readOnlyHint"] = tool.ReadOnly, ["destructiveHint"] = false },
            });
        return new JsonObject { ["tools"] = list };
    }

    private async Task<string> CallAsync(JsonElement id, JsonElement parameters, IReadOnlySet<ApiScope> granted, CancellationToken ct)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
            return Error(id, InvalidParams, "Falta el nombre de la herramienta.");

        var tool = tools.FirstOrDefault(t => t.Name == nameElement.GetString());
        if (tool is null) return Error(id, InvalidParams, $"Herramienta desconocida: {nameElement.GetString()}");

        // Un token sin el permiso ve la herramienta como inexistente: no se revela qué hay más allá de lo suyo.
        if (!granted.Contains(tool.Scope)) return Error(id, InvalidParams, $"Herramienta desconocida: {tool.Name}");

        var arguments = parameters.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object
            ? a : JsonDocument.Parse("{}").RootElement;

        McpToolResult outcome;
        try { outcome = await tool.Run(arguments, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or KeyNotFoundException or ArgumentException)
        {
            outcome = new McpToolResult($"Argumentos no válidos: {ex.Message}", IsError: true);
        }

        return Result(id, new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = outcome.Text }),
            ["isError"] = outcome.IsError,
        });
    }

    private static string Result(JsonElement id, JsonNode result) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = JsonNode.Parse(id.GetRawText()), ["result"] = result }.ToJsonString();

    private static string Error(JsonElement? id, int code, string message) =>
        new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id is { } i ? JsonNode.Parse(i.GetRawText()) : null,
            ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
        }.ToJsonString();
}
