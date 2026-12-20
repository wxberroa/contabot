using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Contabot.Application.Ai;
using Contabot.Application.Notifications;

namespace Contabot.Infrastructure.Ai;

/// <summary>
/// Habla con el proveedor elegido (Claude, OpenAI, Gemini o un servidor compatible). Nunca lanza y los errores no llevan la clave
/// ni la URL. Sin <c>IHttpClientFactory</c> a propósito: su registro de peticiones escribiría las direcciones en el log.
/// </summary>
internal sealed class AiClient(IAiSettingsStore store, ISecretProtector protector, HttpClient? http = null) : IAiClient
{
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(45),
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

            using var message = Build(config, key, request);
            using var response = await _http.SendAsync(message, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            return response.IsSuccessStatusCode ? Parse(config.Provider, body) : AiReply.Fail(Describe(response.StatusCode, body));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return AiReply.Fail("Se agotó el tiempo de espera."); }
        catch (HttpRequestException ex) { return AiReply.Fail(Unreachable(ex.HttpRequestError, await SafeBaseUrlAsync())); }
        catch (JsonException) { return AiReply.Fail("La respuesta del proveedor no tiene el formato esperado."); }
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
