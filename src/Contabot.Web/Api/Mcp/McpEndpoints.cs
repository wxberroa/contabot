using System.Security.Claims;
using Contabot.Application.Abstractions;
using Contabot.Domain.Security;

namespace Contabot.Web.Api.Mcp;

/// <summary>
/// <c>POST /mcp</c>: servidor MCP para asistentes (Claude Desktop, Cursor…). Usa los mismos tokens <c>Bearer ctb_…</c> que la API:
/// cada herramienta exige su permiso, así que un token de solo lectura no puede crear movimientos por esta vía.
/// </summary>
public static class McpEndpoints
{
    public const string Path = "/mcp";
    private const int MaxBodyBytes = 64 * 1024;

    public static IEndpointRouteBuilder MapContabotMcp(this IEndpointRouteBuilder app)
    {
        app.MapPost(Path, async (HttpRequest request, McpToolbox toolbox, Contabot.Application.Updates.IUpdateChecker updates, CancellationToken ct) =>
            {
                if (request.ContentLength > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                using var reader = new StreamReader(request.Body);
                var buffer = new char[MaxBodyBytes + 1];
                var read = await reader.ReadBlockAsync(buffer, ct);
                if (read > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                var granted = request.HttpContext.User.FindAll(ApiAuth.ScopeClaim)
                    .Select(c => ApiScopeNames.Parse(c.Value)).ToHashSet();
                var server = new McpServer(toolbox.Build(), updates.Current.Current);
                var reply = await server.HandleAsync(new string(buffer, 0, read), granted, ct);

                return reply is null
                    ? Results.Accepted()
                    : Results.Content(reply, "application/json");
            })
            .RequireAuthorization(ApiAuth.AnyTokenPolicy)
            .WithTags("MCP")
            .WithSummary("Servidor MCP (JSON-RPC sobre HTTP). Ofrece solo las herramientas que el token permite.");

        // El transporte HTTP de MCP permite un canal de eventos por GET; aquí no hay nada que empujar.
        app.MapGet(Path, () => Results.StatusCode(StatusCodes.Status405MethodNotAllowed))
            .RequireAuthorization(ApiAuth.AnyTokenPolicy);

        return app;
    }
}
