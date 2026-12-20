using Contabot.Application.Ai;
using Contabot.Application.Statements;
using Contabot.Domain.Security;

namespace Contabot.Web.Api;

/// <summary>
/// Estados de cuenta en PDF para que el chat los concilie (app móvil). El PDF vive en memoria unos minutos; la contraseña solo
/// abre el archivo y no se guarda ni llega al modelo. Mismo permiso que el chat.
/// </summary>
internal static class ApiStatementEndpoints
{
    public sealed record UnlockRequest(string? Password);

    private static object Info(StatementInfo i) => new { id = i.Id, fileName = i.FileName, state = i.State.ToString().ToLowerInvariant(), chunks = i.Chunks, error = i.Error };

    public static RouteGroupBuilder MapStatementEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/statements", async (HttpRequest request, IStatementStore store, string? name, CancellationToken ct) =>
            {
                if (request.ContentLength is > FinanceChatLimits.MaxStatementBytes)
                    return Results.Problem("El archivo pesa más de 15 MB.", statusCode: StatusCodes.Status413PayloadTooLarge);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
                {
                    buffer.Write(chunk, 0, read);
                    if (buffer.Length > FinanceChatLimits.MaxStatementBytes)
                        return Results.Problem("El archivo pesa más de 15 MB.", statusCode: StatusCodes.Status413PayloadTooLarge);
                }
                var info = store.Add(string.IsNullOrWhiteSpace(name) ? "estado.pdf" : name, buffer.ToArray());
                return Results.Ok(Info(info));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AiChat))
            .WithSummary("Sube un estado de cuenta en PDF (el cuerpo es el archivo; ?name= su nombre). Responde id, state (ready, needspassword, wrongpassword, failed), chunks y error. Un PDF con contraseña queda pendiente de POST /statements/{id}/unlock. Dura 30 minutos en memoria.");

        api.MapPost("/statements/{id:guid}/unlock", (Guid id, UnlockRequest body, IStatementStore store) =>
                Results.Ok(Info(store.Unlock(id, body.Password ?? string.Empty))))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AiChat))
            .WithSummary("Abre un estado de cuenta con contraseña. La contraseña solo se usa para abrir el PDF: no se guarda ni se envía a la IA.");

        api.MapDelete("/statements/{id:guid}", (Guid id, IStatementStore store) =>
            {
                store.Remove(id);
                return Results.NoContent();
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AiChat))
            .WithSummary("Descarta un estado de cuenta subido.");

        return api;
    }
}
