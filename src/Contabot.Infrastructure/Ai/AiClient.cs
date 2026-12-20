using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Contabot.Application.Ai;
using Contabot.Application.Notifications;
using System.Net.Http.Headers;

namespace Contabot.Infrastructure.Ai;

/// <summary>
/// Habla con el proveedor elegido (Claude, OpenAI, Gemini o un servidor compatible). Nunca lanza y los errores no llevan la clave
/// ni la URL. Sin <c>IHttpClientFactory</c> a propósito: su registro de peticiones escribiría las direcciones en el log.
/// </summary>
internal sealed class AiClient(IAiSettingsStore store, ISecretProtector protector, HttpClient? http = null) : IAiClient
{
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(120), // un modelo local puede tardar en cargarse la primera vez
    };

    private readonly HttpClient _http = http ?? Shared;

    public async Task<AiReply> CompleteAsync(AiRequest request, CancellationToken ct = default)
    {
        try
        {
            var stored = await store.LoadAsync(ct);
            var config = stored.Config;
            if (!config.Enabled) return AiReply.Fail("La IA está desactivada.");

            string? key = null;
            if (stored.ProtectedKey is not null)
            {
                key = protector.Unprotect(stored.ProtectedKey);
                if (key is null) return AiReply.Fail("No se puede leer la clave guardada (cambiaron las claves del servidor). Vuelve a escribirla.");
            }
            if (key is null && AiProviders.NeedsKey(config.Provider)) return AiReply.Fail("Falta la clave de API.");

            using var message = Build(config with { Model = request.Model ?? config.Model }, key, request);
            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            return response.IsSuccessStatusCode ? Parse(config.Provider, body) : AiReply.Fail(Describe(response.StatusCode, body));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return AiReply.Fail("Se agotó el tiempo de espera."); }
        catch (HttpRequestException ex) { return AiReply.Fail(Unreachable(ex.HttpRequestError, await SafeBaseUrlAsync())); }
        catch (JsonException) { return AiReply.Fail("La respuesta del proveedor no tiene el formato esperado."); }
    }

    private const int MaxToolSteps = 6;
    private const int MaxToolResult = 8000;

    public async Task<AiReply> CompleteWithToolsAsync(
        AiRequest request, IReadOnlyList<AiTool> tools, Func<AiToolCall, CancellationToken, Task<string>> run, CancellationToken ct = default)
    {
        try
        {
            var stored = await store.LoadAsync(ct);
            var config = stored.Config;
            if (!config.Enabled) return AiReply.Fail("La IA está desactivada.");
            // Por ahora solo el formato de OpenAI (OpenAI, Ollama y compatibles); con Claude y Gemini se responde con el resumen de siempre.
            if (config.Provider is AiProvider.Anthropic or AiProvider.Gemini) return AiReply.NoTools("Este proveedor aún no se usa con herramientas.");

            string? key = null;
            if (stored.ProtectedKey is not null)
            {
                key = protector.Unprotect(stored.ProtectedKey);
                if (key is null) return AiReply.Fail("No se puede leer la clave guardada (cambiaron las claves del servidor). Vuelve a escribirla.");
            }
            if (key is null && AiProviders.NeedsKey(config.Provider)) return AiReply.Fail("Falta la clave de API.");

            var model = request.Model ?? config.Model;
            var baseUrl = (config.BaseUrl ?? AiProviders.DefaultBaseUrl(config.Provider)).TrimEnd('/');
            var messages = Messages(request, "user", "assistant", true);
            var defs = new JsonArray(tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = JsonNode.Parse(t.ParametersSchema) },
            }).ToArray());
            var used = new List<string>();

            for (var step = 0; step < MaxToolSteps; step++)
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions")
                {
                    Content = JsonContent.Create(new JsonObject { ["model"] = model, ["messages"] = JsonNode.Parse(messages.ToJsonString()), ["tools"] = JsonNode.Parse(defs.ToJsonString()) }),
                };
                if (key is not null) message.Headers.Authorization = new("Bearer", key);
                using var response = await _http.SendAsync(message, ct);
                var body = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode)
                {
                    // Ollama: «registry.ollama.ai/library/gemma3 does not support tools» (400).
                    if ((int)response.StatusCode == 400 && body.Contains("tool", StringComparison.OrdinalIgnoreCase)) return AiReply.NoTools(Describe(response.StatusCode, body));
                    return AiReply.Fail(Describe(response.StatusCode, body));
                }

                using var doc = JsonDocument.Parse(body);
                var msg = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
                var calls = msg.TryGetProperty("tool_calls", out var tc) && tc.ValueKind == JsonValueKind.Array ? tc.EnumerateArray().ToList() : [];
                if (calls.Count == 0)
                {
                    var text = msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                    return string.IsNullOrWhiteSpace(text) ? AiReply.Fail("El proveedor respondió sin texto.") : AiReply.Ok(text) with { ToolsUsed = used };
                }

                messages.Add(JsonNode.Parse(msg.GetRawText()));
                foreach (var call in calls)
                {
                    var fn = call.GetProperty("function");
                    var id = call.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                    var name = fn.GetProperty("name").GetString() ?? string.Empty;
                    var args = fn.TryGetProperty("arguments", out var a) ? (a.ValueKind == JsonValueKind.String ? a.GetString() : a.GetRawText()) ?? "{}" : "{}";
                    used.Add(name);
                    var result = await run(new AiToolCall(id, name, args), ct);
                    if (result.Length > MaxToolResult) result = result[..MaxToolResult] + "\n[resultado recortado]";
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["name"] = name, ["content"] = result });
                }
            }
            return AiReply.Fail("La consulta necesitó demasiados pasos. Prueba con una pregunta más concreta.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return AiReply.Fail("Se agotó el tiempo de espera."); }
        catch (HttpRequestException ex) { return AiReply.Fail(Unreachable(ex.HttpRequestError, await SafeBaseUrlAsync())); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return AiReply.Fail("La respuesta del proveedor no tiene el formato esperado."); }
    }

    public async Task<AiModels> ListModelsAsync(CancellationToken ct = default)
    {
        try
        {
            var stored = await store.LoadAsync(ct);
            var config = stored.Config;
            if (!config.Enabled) return AiModels.Fail("La IA está desactivada.", config.Model);

            string? key = null;
            if (stored.ProtectedKey is not null)
            {
                key = protector.Unprotect(stored.ProtectedKey);
                if (key is null) return AiModels.Fail("No se puede leer la clave guardada (cambiaron las claves del servidor). Vuelve a escribirla.", config.Model);
            }
            if (key is null && AiProviders.NeedsKey(config.Provider)) return AiModels.Fail("Falta la clave de API.", config.Model);

            using var message = BuildList(config, key);
            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode) return AiModels.Fail(Describe(response.StatusCode, body), config.Model);

            return AiModels.Ok(ParseModels(config.Provider, body), config.Model);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return AiModels.Fail("Se agotó el tiempo de espera."); }
        catch (HttpRequestException ex) { return AiModels.Fail(Unreachable(ex.HttpRequestError, await SafeBaseUrlAsync())); }
        catch (JsonException) { return AiModels.Fail("La respuesta del proveedor no tiene el formato esperado."); }
    }

    private static HttpRequestMessage BuildList(AiConfig config, string? key)
    {
        var baseUrl = (config.BaseUrl ?? AiProviders.DefaultBaseUrl(config.Provider)).TrimEnd('/');
        HttpRequestMessage message;
        switch (config.Provider)
        {
            case AiProvider.Anthropic:
                message = new(HttpMethod.Get, $"{baseUrl}/v1/models?limit=1000");
                message.Headers.Add("x-api-key", key);
                message.Headers.Add("anthropic-version", "2023-06-01");
                break;
            case AiProvider.Gemini:
                message = new(HttpMethod.Get, $"{baseUrl}/v1beta/models?pageSize=1000");
                message.Headers.Add("x-goog-api-key", key);
                break;
            default:
                message = new(HttpMethod.Get, $"{baseUrl}/models");
                if (key is not null) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                break;
        }
        return message;
    }

    // OpenAI mezcla en su lista modelos de voz, imagen o vectores que no sirven para conversar.
    private static readonly string[] NotChat =
        ["embedding", "whisper", "tts", "dall-e", "moderation", "audio", "realtime", "image", "transcribe", "davinci", "babbage"];

    private static List<string> ParseModels(AiProvider provider, string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        IEnumerable<string?> ids = provider switch
        {
            AiProvider.Gemini => root.TryGetProperty("models", out var models)
                ? models.EnumerateArray()
                    .Where(m => m.TryGetProperty("supportedGenerationMethods", out var methods)
                        && methods.EnumerateArray().Any(x => x.GetString() == "generateContent"))
                    .Select(m => m.GetProperty("name").GetString()?.Replace("models/", ""))
                : [],
            _ => root.TryGetProperty("data", out var data)
                ? data.EnumerateArray().Select(m => m.TryGetProperty("id", out var id) ? id.GetString() : null)
                : [],
        };

        return ids.Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Where(id => provider != AiProvider.OpenAi || !NotChat.Any(x => id.Contains(x, StringComparison.OrdinalIgnoreCase)))
            .Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<string?> SafeBaseUrlAsync()
    {
        try { return (await store.LoadAsync()).Config.BaseUrl; }
        catch (Exception) { return null; }
    }

    /// <summary>Motivo legible de un fallo de red, con la pista de Docker cuando la dirección es «localhost» (el caso más común).</summary>
    internal static string Unreachable(HttpRequestError error, string? baseUrl)
    {
        var reason = error switch
        {
            HttpRequestError.NameResolutionError => "no se encontró ese servidor (revisa el nombre de la dirección)",
            HttpRequestError.SecureConnectionError => "falló la conexión segura (TLS): prueba con http:// o revisa el certificado",
            HttpRequestError.ConnectionError => "nadie responde en esa dirección (¿el servidor está en marcha y el puerto es correcto?)",
            _ => "no se pudo establecer la conexión",
        };
        var local = Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback;
        return local
            ? $"No se pudo conectar: {reason}. Si Contabot corre en Docker, «localhost» es el propio contenedor: usa host.docker.internal (o la IP de la máquina)."
            : $"No se pudo conectar: {reason}.";
    }

    private static HttpRequestMessage Build(AiConfig config, string? key, AiRequest r)
    {
        var baseUrl = (config.BaseUrl ?? AiProviders.DefaultBaseUrl(config.Provider)).TrimEnd('/');
        HttpRequestMessage message;
        switch (config.Provider)
        {
            case AiProvider.Anthropic:
                message = new(HttpMethod.Post, $"{baseUrl}/v1/messages")
                {
                    Content = JsonContent.Create(new JsonObject
                    {
                        ["model"] = config.Model,
                        ["max_tokens"] = r.MaxTokens,
                        ["system"] = r.System,
                        ["messages"] = Messages(r, "user", "assistant", false),
                    }),
                };
                message.Headers.Add("x-api-key", key);
                message.Headers.Add("anthropic-version", "2023-06-01");
                break;

            case AiProvider.Gemini:
                message = new(HttpMethod.Post, $"{baseUrl}/v1beta/models/{Uri.EscapeDataString(config.Model)}:generateContent")
                {
                    Content = JsonContent.Create(new JsonObject
                    {
                        ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = r.System }) },
                        ["contents"] = new JsonArray(Turns(r).Select(t => (JsonNode)new JsonObject
                        {
                            ["role"] = t.FromUser ? "user" : "model",
                            ["parts"] = new JsonArray(new JsonObject { ["text"] = t.Text }),
                        }).ToArray()),
                        ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = r.MaxTokens },
                    }),
                };
                message.Headers.Add("x-goog-api-key", key); // en la cabecera, no en la URL: así no acaba en ningún registro
                break;

            default: // OpenAI y compatibles
                message = new(HttpMethod.Post, $"{baseUrl}/chat/completions")
                {
                    Content = JsonContent.Create(new JsonObject
                    {
                        ["model"] = config.Model,
                        ["messages"] = Messages(r, "user", "assistant", true),
                    }),
                };
                if (key is not null) message.Headers.Authorization = new("Bearer", key);
                break;
        }
        return message;
    }

    /// <summary>Turnos previos más la pregunta actual. Se descartan los que romperían la alternancia usuario/asistente que exigen los proveedores.</summary>
    private static List<AiTurn> Turns(AiRequest r)
    {
        var turns = new List<AiTurn>();
        foreach (var t in r.History ?? [])
            if (!string.IsNullOrWhiteSpace(t.Text) && (turns.Count == 0 ? t.FromUser : turns[^1].FromUser != t.FromUser)) turns.Add(t);
        if (turns.Count > 0 && turns[^1].FromUser) turns.RemoveAt(turns.Count - 1); // una pregunta sin respuesta no se repite
        turns.Add(new AiTurn(true, r.User));
        return turns;
    }

    private static JsonArray Messages(AiRequest r, string user, string assistant, bool withSystem)
    {
        var array = new JsonArray();
        if (withSystem) array.Add(new JsonObject { ["role"] = "system", ["content"] = r.System });
        foreach (var t in Turns(r)) array.Add(new JsonObject { ["role"] = t.FromUser ? user : assistant, ["content"] = t.Text });
        return array;
    }

    private static AiReply Parse(AiProvider provider, string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        string? text = provider switch
        {
            AiProvider.Anthropic => Try(() => root.GetProperty("content")[0].GetProperty("text").GetString()),
            AiProvider.Gemini => Try(() => root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString()),
            _ => Try(() => root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()),
        };
        return string.IsNullOrWhiteSpace(text) ? AiReply.Fail("El proveedor respondió sin texto.") : AiReply.Ok(text);
    }

    private static string? Try(Func<string?> read)
    {
        try { return read(); }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { return null; }
    }

    /// <summary>Motivo legible según el código HTTP, con el mensaje del proveedor (recortado) cuando lo da.</summary>
    private static string Describe(HttpStatusCode status, string body)
    {
        var reason = status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "el proveedor rechazó la clave",
            HttpStatusCode.NotFound => "no existe el modelo o la dirección",
            HttpStatusCode.TooManyRequests => "se alcanzó el límite de uso",
            _ => $"el proveedor respondió {(int)status}",
        };
        var detail = ProviderMessage(body);
        return detail is null ? $"Error: {reason}." : $"Error: {reason} ({detail}).";
    }

    private static string? ProviderMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var error = doc.RootElement.TryGetProperty("error", out var e) ? e : default;
            var text = error.ValueKind switch
            {
                JsonValueKind.Object when error.TryGetProperty("message", out var m) => m.GetString(),
                JsonValueKind.String => error.GetString(),
                _ => null,
            };
            return string.IsNullOrWhiteSpace(text) ? null : text.Length > 160 ? text[..160] + "…" : text;
        }
        catch (JsonException) { return null; }
    }
}
