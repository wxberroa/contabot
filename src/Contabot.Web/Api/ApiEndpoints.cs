using System.Security.Claims;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Security;

namespace Contabot.Web.Api;

public static class ApiEndpoints
{
    public const string IdempotencyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapContabotApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").WithTags("Contabot API v1");

        api.MapGet("/accounts", async (IFinanceQueries queries, CancellationToken ct) =>
                (await queries.GetOwnAccountsAsync(ct)).Select(ApiAccount.From))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AccountsRead))
            .WithSummary("Cuentas propias con su saldo. Las deudas (tarjetas, préstamos) tienen saldo negativo.");

        api.MapGet("/categories", async (IFinanceQueries queries, CancellationToken ct) =>
                (await queries.GetCategoriesAsync(ct)).Select(ApiCategory.From))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.CategoriesRead))
            .WithSummary("Categorías de gasto.");

        api.MapGet("/transactions", async (
                    IFinanceQueries queries, CancellationToken ct,
                    DateOnly? from, DateOnly? to, Guid? accountId, Guid? categoryId, string? search, int? take) =>
                (await queries.GetTransactionsAsync(new TransactionFilter(
                    from, to, accountId is { } a ? new AccountId(a) : null, categoryId is { } c ? new CategoryId(c) : null,
                    search, Math.Clamp(take ?? 100, 1, 500)), ct)).Select(ApiTransaction.From))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsRead))
            .WithSummary("Movimientos, del más reciente al más antiguo (máximo 500).");

        api.MapPost("/transactions", async (
                    CreateTransactionRequest body,
                    HttpContext http,
                    ICommandHandler<RecordTransactionCommand, RecordedTransaction> record,
                    ILogger<ApiAudit> audit,
                    CancellationToken ct) =>
            {
                var tokenId = http.User.FindFirstValue(ApiAuth.TokenIdClaim)!;
                var key = http.Request.Headers[IdempotencyHeader].ToString();

                var result = await record.HandleAsync(new RecordTransactionCommand(
                    body.Type, body.Date, body.Amount, new AccountId(body.AccountId), body.Description, body.Payee,
                    body.TargetAccountId is { } t ? new AccountId(t) : null,
                    body.CategoryId is { } c ? new CategoryId(c) : null,
                    string.IsNullOrEmpty(key) ? null : new IdempotencyKey(tokenId, key)), ct);

                if (result.IsFailure) return Problem(result.Error!);

                var recorded = result.Value;
                audit.LogInformation("API escritura: token {TokenId} movimiento {TransactionId} ({Type}) repetido={Replayed}",
                    tokenId, recorded.Id.Value, body.Type, recorded.Replayed);

                var payload = new CreatedTransaction(recorded.Id.Value, recorded.Replayed);
                if (!recorded.Replayed) return Results.Json(payload, statusCode: StatusCodes.Status201Created);

                http.Response.Headers["Idempotent-Replayed"] = "true";
                return Results.Ok(payload);
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsWrite))
            .WithSummary("Crea un movimiento. Envía la cabecera Idempotency-Key para poder reintentar sin duplicar.");

        // Rutas desconocidas dentro de /api: 404 JSON (sin esto caerían en la interfaz y redirigirían al login).
        // Las rutas concretas tienen prioridad sobre este comodín.
        api.Map("/{**rest}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "No encontrado"))
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }

    private static IResult Problem(Error error) => error.Code switch
    {
        "not_found" => Results.Problem(error.Message, statusCode: StatusCodes.Status404NotFound, title: "No encontrado"),
        "forbidden" => Results.Problem(error.Message, statusCode: StatusCodes.Status403Forbidden, title: "Sin permiso"),
        "conflict" => Results.Problem(error.Message, statusCode: StatusCodes.Status409Conflict, title: "Conflicto"),
        _ => Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest, title: "Petición no válida"),
    };
}

/// <summary>Categoría de log para las operaciones de escritura de la API.</summary>
public sealed class ApiAudit;
