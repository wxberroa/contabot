using Contabot.Application.Ai;
using Contabot.Domain.Security;

namespace Contabot.Web.Api;

/// <summary>Preguntas a la IA sobre los datos de Contabot, para la app móvil. Mismo permiso, límites y avisos que el chat web.</summary>
internal static class ApiChatEndpoints
{
    public sealed record ChatTurn(bool FromUser, string Text);
    public sealed record ChatRequest(string? Question, List<ChatTurn>? History, string? Model);

    public static RouteGroupBuilder MapChatEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/chat/models", async (IFinanceChat chat, CancellationToken ct) =>
            {
                var models = await chat.ListModelsAsync(ct);
                return Results.Ok(new { succeeded = models.Succeeded, models = models.Models, @default = models.Default, error = models.Error });
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AiChat))
            .WithSummary("Modelos de IA entre los que se puede elegir en el chat, y el predeterminado. succeeded=false con el motivo en error si el chat está desactivado o el proveedor no responde.");

        api.MapPost("/chat", async (ChatRequest body, IFinanceChat chat, CancellationToken ct) =>
            {
                var history = (body.History ?? []).Take(40).Select(t => new AiTurn(t.FromUser, t.Text ?? string.Empty)).ToList();
                var reply = await chat.AskAsync(body.Question ?? string.Empty, history, body.Model, ct);
                return Results.Ok(new { succeeded = reply.Succeeded, text = reply.Text, error = reply.Error });
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AiChat))
            .WithSummary("Pregunta sobre los datos de Contabot. Envía question, el history (turnos anteriores, fromUser/text) y, opcional, model. Responde succeeded, text o error. Los datos salen hacia el proveedor de IA configurado, sin números de cuenta.");

        return api;
    }
}
