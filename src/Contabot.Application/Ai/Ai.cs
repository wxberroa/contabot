using Contabot.Application.Abstractions;
using Contabot.Application.Notifications;

namespace Contabot.Application.Ai;

/// <summary>Quién pone la IA. «Compatible» es cualquier servidor con la API de OpenAI: Ollama, LM Studio, vLLM… (modelos locales).</summary>
public enum AiProvider { Anthropic, OpenAi, Gemini, Compatible }

public static class AiProviders
{
    public static string Name(AiProvider p) => p switch
    {
        AiProvider.Anthropic => "Claude (Anthropic)",
        AiProvider.OpenAi => "OpenAI",
        AiProvider.Gemini => "Gemini (Google)",
        _ => "Compatible con OpenAI",
    };

    /// <summary>Modelo pequeño y barato: leer un aviso de una línea no necesita más. Se puede cambiar a mano.</summary>
    public static string DefaultModel(AiProvider p) => p switch
    {
        AiProvider.Anthropic => "claude-haiku-5-5",
        AiProvider.OpenAi => "gpt-4o-mini",
        AiProvider.Gemini => "gemini-2.0-flash",
        _ => "llama3.2",
    };

    public static string DefaultBaseUrl(AiProvider p) => p switch
    {
        AiProvider.Anthropic => "https://api.anthropic.com",
        AiProvider.OpenAi => "https://api.openai.com/v1",
        AiProvider.Gemini => "https://generativelanguage.googleapis.com",
        _ => "http://localhost:11434/v1",
    };

    /// <summary>Los servicios en la nube exigen clave; un servidor local normalmente no.</summary>
    public static bool NeedsKey(AiProvider p) => p != AiProvider.Compatible;
}

/// <summary>Ajustes de IA tal como se muestran: la clave nunca sale de aquí, solo si existe.</summary>
public sealed record AiConfig(bool Enabled, AiProvider Provider, string Model, string? BaseUrl, bool HasKey, bool ChatEnabled = false)
{
    public static AiConfig Off { get; } = new(false, AiProvider.Anthropic, AiProviders.DefaultModel(AiProvider.Anthropic), null, false);
    public bool IsReady => Enabled && (HasKey || !AiProviders.NeedsKey(Provider));
    /// <summary>El chat envía un resumen de las finanzas del hogar al modelo: por eso es un permiso aparte de la IA en general.</summary>
    public bool CanChat => IsReady && ChatEnabled;
}

/// <summary>Lo guardado, con la clave aún cifrada. Solo lo ven la infraestructura y el cliente de IA.</summary>
public sealed record AiStored(AiConfig Config, string? ProtectedKey);

public interface IAiQueries
{
    Task<AiConfig> GetAsync(CancellationToken ct = default);
}

public interface IAiSettingsStore
{
    Task<AiStored> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AiStored value, CancellationToken ct = default);
}

/// <summary>Un turno anterior de la conversación.</summary>
public sealed record AiTurn(bool FromUser, string Text);

/// <param name="Model">Solo para esta consulta; sin valor se usa el modelo guardado en los ajustes.</param>
/// <summary>Una imagen que acompaña a la pregunta (p. ej. la foto de un recibo). <paramref name="MediaType"/>: image/jpeg, image/png o image/webp.</summary>
public sealed record AiImage(string MediaType, byte[] Data);

/// <param name="Image">Solo en <see cref="IAiClient.CompleteAsync"/>: acompaña al último mensaje de la persona.</param>
public sealed record AiRequest(string System, string User, int MaxTokens = 400, IReadOnlyList<AiTurn>? History = null, string? Model = null, AiImage? Image = null);

public sealed record AiReply(bool Succeeded, string? Text, string? Error, IReadOnlyList<ChatChart>? Charts = null, bool ToolsUnsupported = false, IReadOnlyList<string>? ToolsUsed = null, IReadOnlyList<ChatProposal>? Proposals = null, ChatReconciliation? Reconciliation = null)
{
    /// <summary>El modelo o el proveedor no admite herramientas: quien llama puede volver al modo sin ellas.</summary>
    public static AiReply NoTools(string error) => new(false, null, error, null, true);

    public static AiReply Ok(string text) => new(true, text, null);
    public static AiReply Fail(string error) => new(false, null, error);
}

/// <summary>Los modelos que ofrece el proveedor, ya ordenados. <see cref="Default"/> es el de los ajustes.</summary>
public sealed record AiModels(bool Succeeded, IReadOnlyList<string> Models, string? Default, string? Error)
{
    public static AiModels Ok(IReadOnlyList<string> models, string? current) => new(true, models, current, null);
    public static AiModels Fail(string error, string? current = null) => new(false, [], current, error);
}

/// <summary>
/// Un movimiento que el modelo propone registrar a partir de lo que contó la persona. NO está guardado: solo se crea si la
/// persona lo confirma en pantalla. <see cref="Type"/> es «expense» o «income».
/// </summary>
public sealed record ChatProposal(
    string Type, DateOnly Date, decimal Amount, string Currency, Guid AccountId, string AccountName,
    string Payee, string? Description, Guid? CategoryId, string? CategoryName);

/// <summary>Una herramienta que el modelo puede pedir. <see cref="ParametersSchema"/> es un JSON Schema (objeto).</summary>
public sealed record AiTool(string Name, string Description, string ParametersSchema);

public sealed record AiToolCall(string Id, string Name, string Arguments);

/// <summary>Una consulta al modelo elegido. Nunca lanza: un fallo vuelve como <see cref="AiReply"/> con un motivo legible (sin la clave).</summary>
public interface IAiClient
{
    Task<AiReply> CompleteAsync(AiRequest request, CancellationToken ct = default);

    /// <summary>
    /// Como <see cref="CompleteAsync"/>, pero el modelo puede pedir herramientas: cada petición se ejecuta con <paramref name="run"/>
    /// (su resultado vuelve al modelo) hasta que responde con texto, con un máximo de pasos. Si el modelo o el proveedor no admiten
    /// herramientas, devuelve <see cref="AiReply.ToolsUnsupported"/>. Nunca lanza.
    /// </summary>
    Task<AiReply> CompleteWithToolsAsync(AiRequest request, IReadOnlyList<AiTool> tools, Func<AiToolCall, CancellationToken, Task<string>> run, CancellationToken ct = default);

    /// <summary>Pregunta al proveedor qué modelos ofrece (solo los que sirven para conversar). Nunca lanza.</summary>
    Task<AiModels> ListModelsAsync(CancellationToken ct = default);
}

/// <summary>Con <c>ApiKey</c> vacía se conserva la guardada; <c>ClearKey</c> la borra.</summary>
[RequiresRole(AppRole.Admin)]
public sealed record SaveAiConfigCommand(
    bool Enabled, AiProvider Provider, string Model, string? BaseUrl, string? ApiKey, bool ClearKey, bool ChatEnabled = false);

[RequiresRole(AppRole.Admin)]
public sealed record TestAiConnectionCommand;

internal sealed class SaveAiConfigHandler(IAiSettingsStore store, ISecretProtector protector)
    : ICommandHandler<SaveAiConfigCommand, bool>
{
    public const int MaxKeyLength = 200;
    private const int MaxStoredLength = 400; // columna de la tabla de ajustes

    public async Task<Result<bool>> HandleAsync(SaveAiConfigCommand c, CancellationToken ct = default)
    {
        var model = c.Model?.Trim() ?? string.Empty;
        if (model.Length is 0 or > 100) return Error.Validation("Indica el modelo (hasta 100 caracteres).");

        var baseUrl = string.IsNullOrWhiteSpace(c.BaseUrl) ? null : c.BaseUrl.Trim().TrimEnd('/');
        if (baseUrl is null && c.Provider == AiProvider.Compatible)
            return Error.Validation("Indica la dirección del servidor, por ejemplo http://localhost:11434/v1.");
        if (baseUrl is not null && (baseUrl.Length > 200 || !IsHttpUrl(baseUrl)))
            return Error.Validation("La dirección debe empezar por http:// o https://.");

        var typed = c.ApiKey?.Trim();
        if (!string.IsNullOrEmpty(typed) && (typed.Length > MaxKeyLength || typed.Any(char.IsWhiteSpace)))
            return Error.Validation("La clave no es válida: no puede tener espacios ni pasar de 200 caracteres.");

        var current = await store.LoadAsync(ct);
        var protectedKey = !string.IsNullOrEmpty(typed) ? protector.Protect(typed)
            : c.ClearKey ? null
            : current.ProtectedKey;
        if (protectedKey is { Length: > MaxStoredLength }) return Error.Validation("La clave es demasiado larga.");

        if (c.Enabled && protectedKey is null && AiProviders.NeedsKey(c.Provider))
            return Error.Validation("Para activar la IA con este proveedor hace falta su clave de API.");

        await store.SaveAsync(new AiStored(new AiConfig(c.Enabled, c.Provider, model, baseUrl, protectedKey is not null, c.ChatEnabled), protectedKey), ct);
        return true;
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host);
}

/// <summary>Una pregunta mínima con los ajustes guardados: comprueba la clave, el modelo y la dirección. No envía ningún dato financiero.</summary>
internal sealed class TestAiConnectionHandler(IAiSettingsStore store, IAiClient client)
    : ICommandHandler<TestAiConnectionCommand, string>
{
    public async Task<Result<string>> HandleAsync(TestAiConnectionCommand c, CancellationToken ct = default)
    {
        var config = (await store.LoadAsync(ct)).Config;
        if (!config.IsReady) return Error.Validation("Activa la IA y guarda la clave antes de probar.");

        var reply = await client.CompleteAsync(new AiRequest("Responde solo con la palabra OK.", "Prueba de conexión.", 16), ct);
        if (!reply.Succeeded) return Error.Validation("No se pudo probar la IA: {0}", reply.Error ?? "sin respuesta.");
        return (reply.Text ?? string.Empty).Trim();
    }
}

/// <summary>Preguntas en lenguaje natural sobre los datos de Contabot. Solo lectura: no cambia nada.</summary>
/// <summary>
/// Resultado de conciliar un estado de cuenta con los movimientos de Contabot. <see cref="Missing"/> son los movimientos que el
/// estado trae y Contabot no: NO están guardados, solo se registran cuando la persona los confirma.
/// </summary>
public sealed record ChatReconciliation(
    string AccountName, string Currency, int StatementLines, int Matched,
    IReadOnlyList<ChatProposal> Missing, IReadOnlyList<string> Payments, IReadOnlyList<string> NotOnStatement);

public interface IFinanceChat
{
    /// <param name="history">Turnos anteriores (los más recientes); los datos se vuelven a leer en cada pregunta.</param>
    /// <param name="model">Modelo para esta conversación; sin valor, el predeterminado de los ajustes.</param>
    Task<AiReply> AskAsync(string question, IReadOnlyList<AiTurn> history, string? model = null, CancellationToken ct = default);

    /// <summary>Modelos entre los que se puede elegir en el chat. Solo si el chat está activado.</summary>
    Task<AiModels> ListModelsAsync(CancellationToken ct = default);
}
