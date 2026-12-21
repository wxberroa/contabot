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

    private const int MaxToolSteps = 10;
    private const int MaxToolResult = 8000;

    public async Task<AiReply> CompleteWithToolsAsync(
        AiRequest request, IReadOnlyList<AiTool> tools, Func<AiToolCall, CancellationToken, Task<string>> run, CancellationToken ct = default)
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

            var model = request.Model ?? config.Model;
            var baseUrl = (config.BaseUrl ?? AiProviders.DefaultBaseUrl(config.Provider)).TrimEnd('/');
            var loop = new ToolLoop(request, tools, run, new List<string>());
            return config.Provider switch
            {
                AiProvider.Anthropic => await AnthropicToolsAsync(loop, baseUrl, model, key!, ct),
                AiProvider.Gemini => await GeminiToolsAsync(loop, baseUrl, model, key!, ct),
                _ => await OpenAiToolsAsync(loop, baseUrl, model, key, ct),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return AiReply.Fail("Se agotó el tiempo de espera."); }
        catch (HttpRequestException ex) { return AiReply.Fail(Unreachable(ex.HttpRequestError, await SafeBaseUrlAsync())); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return AiReply.Fail("La respuesta del proveedor no tiene el formato esperado."); }
    }

    private sealed record ToolLoop(AiRequest Request, IReadOnlyList<AiTool> Tools, Func<AiToolCall, CancellationToken, Task<string>> Run, List<string> Used)
    {
        /// <summary>Ejecuta una petición del modelo y devuelve su resultado, recortado.</summary>
        public async Task<string> ExecuteAsync(AiToolCall call, CancellationToken ct)
        {
            Used.Add(call.Name);
            var result = await Run(call, ct);
            return result.Length > MaxToolResult ? result[..MaxToolResult] + "\n[resultado recortado]" : result;
        }

        public static AiReply TooManySteps() => AiReply.Fail("La consulta necesitó demasiados pasos. Prueba con una pregunta más concreta.");
    }

    /// <summary>El proveedor rechazó las herramientas (modelo que no las admite) y no un fallo cualquiera.</summary>
    private static bool RefusesTools(HttpStatusCode status, string body) =>
        (int)status == 400 && (body.Contains("tool", StringComparison.OrdinalIgnoreCase) || body.Contains("function", StringComparison.OrdinalIgnoreCase));

    // OpenAI, Ollama y compatibles: tool_calls en el mensaje del asistente y mensajes de rol «tool».
    private async Task<AiReply> OpenAiToolsAsync(ToolLoop loop, string baseUrl, string model, string? key, CancellationToken ct)
    {
        var messages = Messages(loop.Request, "user", "assistant", true);
        var defs = new JsonArray(loop.Tools.Select(t => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = JsonNode.Parse(t.ParametersSchema) },
        }).ToArray());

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
                return RefusesTools(response.StatusCode, body) ? AiReply.NoTools(Describe(response.StatusCode, body)) : AiReply.Fail(Describe(response.StatusCode, body));

            using var doc = JsonDocument.Parse(body);
            var msg = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
            var calls = msg.TryGetProperty("tool_calls", out var tc) && tc.ValueKind == JsonValueKind.Array ? tc.EnumerateArray().ToList() : [];
            if (calls.Count == 0)
            {
                var text = msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                return string.IsNullOrWhiteSpace(text) ? AiReply.Fail("El proveedor respondió sin texto.") : AiReply.Ok(text) with { ToolsUsed = loop.Used };
            }

            messages.Add(JsonNode.Parse(msg.GetRawText()));
            foreach (var call in calls)
            {
                var fn = call.GetProperty("function");
                var id = call.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                var name = fn.GetProperty("name").GetString() ?? string.Empty;
                var args = fn.TryGetProperty("arguments", out var a) ? (a.ValueKind == JsonValueKind.String ? a.GetString() : a.GetRawText()) ?? "{}" : "{}";
                var result = await loop.ExecuteAsync(new AiToolCall(id, name, args), ct);
                messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["name"] = name, ["content"] = result });
            }
        }
        return ToolLoop.TooManySteps();
    }

    // Claude: bloques tool_use en la respuesta; la respuesta del usuario lleva bloques tool_result.
    private async Task<AiReply> AnthropicToolsAsync(ToolLoop loop, string baseUrl, string model, string key, CancellationToken ct)
    {
        var messages = Messages(loop.Request, "user", "assistant", false);
        var defs = new JsonArray(loop.Tools.Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name, ["description"] = t.Description, ["input_schema"] = JsonNode.Parse(t.ParametersSchema),
        }).ToArray());

        for (var step = 0; step < MaxToolSteps; step++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/messages")
            {
                Content = JsonContent.Create(new JsonObject
                {
                    ["model"] = model, ["max_tokens"] = Math.Max(loop.Request.MaxTokens, 1024), ["system"] = loop.Request.System,
                    ["messages"] = JsonNode.Parse(messages.ToJsonString()), ["tools"] = JsonNode.Parse(defs.ToJsonString()),
                }),
            };
            message.Headers.Add("x-api-key", key);
            message.Headers.Add("anthropic-version", "2023-06-01");
            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return RefusesTools(response.StatusCode, body) ? AiReply.NoTools(Describe(response.StatusCode, body)) : AiReply.Fail(Describe(response.StatusCode, body));

            using var doc = JsonDocument.Parse(body);
            var content = doc.RootElement.GetProperty("content");
            var uses = content.EnumerateArray().Where(b => b.GetProperty("type").GetString() == "tool_use").ToList();
            if (uses.Count == 0)
            {
                var text = string.Concat(content.EnumerateArray().Where(b => b.GetProperty("type").GetString() == "text").Select(b => b.GetProperty("text").GetString()));
                return string.IsNullOrWhiteSpace(text) ? AiReply.Fail("El proveedor respondió sin texto.") : AiReply.Ok(text.Trim()) with { ToolsUsed = loop.Used };
            }

            messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = JsonNode.Parse(content.GetRawText()) });
            var results = new JsonArray();
            foreach (var use in uses)
            {
                var id = use.GetProperty("id").GetString() ?? string.Empty;
                var name = use.GetProperty("name").GetString() ?? string.Empty;
                var args = use.TryGetProperty("input", out var input) ? input.GetRawText() : "{}";
                results.Add(new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = id, ["content"] = await loop.ExecuteAsync(new AiToolCall(id, name, args), ct) });
            }
            messages.Add(new JsonObject { ["role"] = "user", ["content"] = results });
        }
        return ToolLoop.TooManySteps();
    }

    // Gemini: partes functionCall en la respuesta; la respuesta del usuario lleva partes functionResponse (sin identificador de llamada).
    private async Task<AiReply> GeminiToolsAsync(ToolLoop loop, string baseUrl, string model, string key, CancellationToken ct)
    {
        var contents = new JsonArray(Turns(loop.Request).Select(t => (JsonNode)new JsonObject
        {
            ["role"] = t.FromUser ? "user" : "model",
            ["parts"] = new JsonArray(new JsonObject { ["text"] = t.Text }),
        }).ToArray());
        var declarations = new JsonArray(loop.Tools.Select(t =>
        {
            var decl = new JsonObject { ["name"] = t.Name, ["description"] = t.Description };
            var schema = JsonNode.Parse(t.ParametersSchema)!.AsObject();
            // Sin parámetros, Gemini no admite un objeto vacío: se omite.
            if (schema["properties"] is JsonObject { Count: > 0 }) decl["parameters"] = schema;
            return (JsonNode)decl;
        }).ToArray());

        for (var step = 0; step < MaxToolSteps; step++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent")
            {
                Content = JsonContent.Create(new JsonObject
                {
                    ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = loop.Request.System }) },
                    ["contents"] = JsonNode.Parse(contents.ToJsonString()),
                    ["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = JsonNode.Parse(declarations.ToJsonString()) }),
                    ["generationConfig"] = new JsonObject { ["maxOutputTokens"] = Math.Max(loop.Request.MaxTokens, 1024) },
                }),
            };
            message.Headers.Add("x-goog-api-key", key);
            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return RefusesTools(response.StatusCode, body) ? AiReply.NoTools(Describe(response.StatusCode, body)) : AiReply.Fail(Describe(response.StatusCode, body));

            using var doc = JsonDocument.Parse(body);
            var parts = doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts");
            var calls = parts.EnumerateArray().Where(p => p.TryGetProperty("functionCall", out _)).ToList();
            if (calls.Count == 0)
            {
                var text = string.Concat(parts.EnumerateArray().Where(p => p.TryGetProperty("text", out _)).Select(p => p.GetProperty("text").GetString()));
                return string.IsNullOrWhiteSpace(text) ? AiReply.Fail("El proveedor respondió sin texto.") : AiReply.Ok(text.Trim()) with { ToolsUsed = loop.Used };
            }

            // Se devuelven las partes tal cual (algunos modelos añaden firmas de razonamiento que deben volver).
            contents.Add(new JsonObject { ["role"] = "model", ["parts"] = JsonNode.Parse(parts.GetRawText()) });
            var responses = new JsonArray();
            foreach (var part in calls)
            {
                var call = part.GetProperty("functionCall");
                var name = call.GetProperty("name").GetString() ?? string.Empty;
                var args = call.TryGetProperty("args", out var a) ? a.GetRawText() : "{}";
                var result = await loop.ExecuteAsync(new AiToolCall($"g{step}-{responses.Count}", name, args), ct);
                responses.Add(new JsonObject { ["functionResponse"] = new JsonObject { ["name"] = name, ["response"] = new JsonObject { ["result"] = result } } });
            }
            contents.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
        }
        return ToolLoop.TooManySteps();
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
                        ["messages"] = WithImage(Messages(r, "user", "assistant", false), r.Image, AiProvider.Anthropic),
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
                        ["contents"] = WithImage(GeminiContents(r), r.Image, AiProvider.Gemini),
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
                        ["messages"] = WithImage(Messages(r, "user", "assistant", true), r.Image, AiProvider.OpenAi),
                    }),
                };
                if (key is not null) message.Headers.Authorization = new("Bearer", key);
                break;
        }
        return message;
    }

    /// <summary>
    /// Añade la imagen al último mensaje de la persona con el formato de cada proveedor: Claude y OpenAI llevan una lista de
    /// «partes» en <c>content</c>; Gemini añade una parte <c>inline_data</c> en <c>parts</c>. Sin imagen no cambia nada.
    /// </summary>
    internal static JsonArray WithImage(JsonArray messages, AiImage? image, AiProvider provider)
    {
        if (image is null || messages.Count == 0) return messages;
        var data = Convert.ToBase64String(image.Data);
        var last = (JsonObject)messages[^1]!;

        switch (provider)
        {
            case AiProvider.Gemini:
                ((JsonArray)last["parts"]!).Insert(0, new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = image.MediaType, ["data"] = data } });
                break;
            case AiProvider.Anthropic:
                last["content"] = new JsonArray(
                    new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = image.MediaType, ["data"] = data } },
                    new JsonObject { ["type"] = "text", ["text"] = last["content"]!.GetValue<string>() });
                break;
            default:
                last["content"] = new JsonArray(
                    new JsonObject { ["type"] = "text", ["text"] = last["content"]!.GetValue<string>() },
                    new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{image.MediaType};base64,{data}" } });
                break;
        }
        return messages;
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

    private static JsonArray GeminiContents(AiRequest r)
    {
        var contents = new JsonArray();
        foreach (var t in Turns(r))
            contents.Add(new JsonObject
            {
                ["role"] = t.FromUser ? "user" : "model",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = t.Text }),
            });
        return contents;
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
