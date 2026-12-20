using Contabot.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Contabot.Web.Services;
using System.Security.Claims;
using Contabot.Application.Abstractions;
using Contabot.Application.Mobile;
using Contabot.Application.Queries;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Security;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Api;

public static class ApiEndpoints
{
    public const string IdempotencyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapContabotApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").WithTags("Contabot API v1");

        // Público a propósito: una app móvil comprueba aquí que la dirección es un Contabot antes de enviarle credenciales.
        api.MapGet("/server-info", () => ServerInfo.Current)
            .AllowAnonymous()
            .WithSummary("Identifica este servidor como Contabot y su versión de API. No requiere autenticación ni expone datos.");

        api.MapGet("/accounts", async (IFinanceQueries queries, TimeProvider clock, CancellationToken ct) =>
            {
                var statements = (await queries.GetCardStatementsAsync(DateOnly.FromDateTime(clock.GetLocalNow().DateTime), ct))
                    .ToDictionary(s => s.AccountId);
                return (await queries.GetOwnAccountsAsync(ct)).Select(a => ApiAccount.From(a, statements.GetValueOrDefault(a.Id)));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AccountsRead))
            .WithSummary("Cuentas propias con su saldo. Las deudas (tarjetas, préstamos) tienen saldo negativo. Las tarjetas con corte configurado traen su estado (statement).");

        api.MapGet("/accounts/{id:guid}", async (Guid id, IFinanceQueries queries, TimeProvider clock, CancellationToken ct) =>
            {
                if ((await queries.GetOwnAccountsAsync(ct)).FirstOrDefault(a => a.Id.Value == id) is not { } account)
                    return Problem(Error.NotFound("La cuenta no existe."));
                var statement = (await queries.GetCardStatementsAsync(DateOnly.FromDateTime(clock.GetLocalNow().DateTime), ct))
                    .FirstOrDefault(s => s.AccountId.Value == id);
                return Results.Ok(ApiAccount.From(account, statement));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AccountsRead))
            .WithSummary("Una cuenta propia con su saldo y sus condiciones (límite, día de corte, cuota…) y, en tarjetas, lo que falta por pagar del último corte.");

        api.MapGet("/currencies", async (ICurrencyQueries currencies, CancellationToken ct) =>
                (await currencies.ListAsync(ct)).Where(c => c.IsEnabled).Select(ApiCurrency.From))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AccountsRead))
            .WithSummary("Monedas activas con su símbolo y número de decimales.");

        // Cualquier token válido puede preguntar qué permisos tiene: así un cliente adapta su interfaz sin adivinar.
        api.MapGet("/token", async (HttpContext http, UserManager<ApplicationUser> users) =>
            {
                var owner = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
                var language = owner is null ? null : (await users.FindByIdAsync(owner))?.Language;
                return new ApiTokenInfo(
                    http.User.Identity?.Name ?? string.Empty,
                    http.User.FindAll(ApiAuth.ScopeClaim).Select(c => c.Value).Order().ToList(),
                    Languages.IsSupported(language) ? language : null);
            })
            .RequireAuthorization(ApiAuth.AnyTokenPolicy)
            .WithSummary("El nombre del token usado y sus permisos actuales.");

        // Para que la app avise de versiones nuevas sin hablar con nadie más que con tu servidor.
        api.MapGet("/updates", (Contabot.Application.Updates.IUpdateChecker updates) =>
            {
                var u = updates.Current;
                return new ApiUpdates(u.Current, u.LatestServer, u.LatestApp, u.ReleaseUrl, u.ApkUrl);
            })
            .RequireAuthorization(ApiAuth.AnyTokenPolicy)
            .WithSummary("Versión instalada del servidor y últimas publicadas (servidor y APK de Android). Vacías si la comprobación está desactivada o aún no se hizo.");

        api.MapGet("/categories", async (IFinanceQueries queries, CancellationToken ct) =>
                (await queries.GetCategoriesAsync(ct)).Select(ApiCategory.From))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.CategoriesRead))
            .WithSummary("Categorías de gasto.");


        api.MapGet("/transactions", async (
                    IFinanceQueries queries, CancellationToken ct,
                    DateOnly? from, DateOnly? to, Guid? accountId, Guid? categoryId, string? search, int? take, int? skip) =>
                (await queries.GetTransactionsAsync(new TransactionFilter(
                    from, to, accountId is { } a ? new AccountId(a) : null, categoryId is { } c ? new CategoryId(c) : null,
                    search, Math.Clamp(take ?? 100, 1, 500), Skip: Math.Max(skip ?? 0, 0)), ct)).Select(ApiTransaction.From))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsRead))
            .WithSummary("Movimientos, del más reciente al más antiguo, paginados: `take` (máx. 500, por defecto 100) y `skip`. Si devuelve menos de `take`, no hay más.");

        api.MapGet("/transactions/{id:guid}", async (Guid id, IFinanceQueries queries, CancellationToken ct) =>
                (await queries.GetTransactionsAsync(new TransactionFilter(Id: new TransactionId(id), Take: 1), ct)).FirstOrDefault() is { } t
                    ? Results.Ok(ApiTransaction.From(t))
                    : Problem(Error.NotFound("El movimiento no existe.")))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsRead))
            .WithSummary("Un movimiento por su id.");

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
                    string.IsNullOrEmpty(key) ? null : new IdempotencyKey(tokenId, key), body.DestinationAmount), ct);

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

        api.MapPost("/ingest", async (
                    IngestPaymentRequest body,
                    HttpContext http,
                    TimeProvider clock,
                    ICommandHandler<IngestPaymentCommand, RecordedTransaction> ingest,
                    ILogger<ApiAudit> audit,
                    CancellationToken ct) =>
            {
                var tokenId = http.User.FindFirstValue(ApiAuth.TokenIdClaim)!;
                var key = http.Request.Headers[IdempotencyHeader].ToString();
                // Obligatoria: la cola sin conexión del móvil reintenta, y un pago no puede contarse dos veces.
                if (string.IsNullOrEmpty(key))
                    return Problem(Error.Validation("Esta ruta exige la cabecera {0} (p. ej. el id de la notificación).", IdempotencyHeader));
                if (body.Direction is not (null or "expense" or "income"))
                    return Problem(Error.Validation("direction debe ser «expense» o «income»."));

                var date = DateOnly.FromDateTime(body.OccurredAt?.DateTime ?? clock.GetUtcNow().UtcDateTime);
                var result = await ingest.HandleAsync(new IngestPaymentCommand(
                    date, body.Amount, body.Merchant ?? string.Empty, new IdempotencyKey(tokenId, key),
                    body.CardLast4, body.AccountId is { } a ? new AccountId(a) : null, body.Currency, body.Direction == "income", body.AllowDuplicate), ct);

                if (result.IsFailure) return Problem(result.Error!);

                var recorded = result.Value;
                audit.LogInformation("API ingesta: token {TokenId} movimiento {TransactionId} repetido={Replayed}",
                    tokenId, recorded.Id.Value, recorded.Replayed);

                var payload = new CreatedTransaction(recorded.Id.Value, recorded.Replayed);
                if (!recorded.Replayed) return Results.Json(payload, statusCode: StatusCodes.Status201Created);

                http.Response.Headers["Idempotent-Replayed"] = "true";
                return Results.Ok(payload);
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsWrite))
            .WithSummary("Registra un pago detectado en el móvil (notificación, Atajo). La cuenta se resuelve por accountId o por los últimos 4 dígitos de la tarjeta.");

        api.MapManagementEndpoints();
        api.MapReportEndpoints();
        api.MapChatEndpoints();
        api.MapCategorizeEndpoints();
        api.MapStatementEndpoints();

        // Rutas desconocidas dentro de /api: 404 JSON (sin esto caerían en la interfaz y redirigirían al login).
        // Las rutas concretas tienen prioridad sobre este comodín.
        api.Map("/{**rest}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "No encontrado"))
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }

    // «code» (not_found, conflict, validation…) viaja en el cuerpo para que un cliente automático decida sin leer el texto.
    internal static IResult Problem(Error error)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = error.Code };
        // El idioma sale de Accept-Language (sin cabecera, español): el mismo texto que ve la web.
        var message = Loc.OfError(error);
        return error.Code switch
        {
            "not_found" => Results.Problem(message, statusCode: StatusCodes.Status404NotFound, title: Loc.Of("No encontrado"), extensions: extensions),
            "forbidden" => Results.Problem(message, statusCode: StatusCodes.Status403Forbidden, title: Loc.Of("Sin permiso"), extensions: extensions),
            "conflict" or "duplicate" => Results.Problem(message, statusCode: StatusCodes.Status409Conflict, title: Loc.Of("Conflicto"), extensions: extensions),
            _ => Results.Problem(message, statusCode: StatusCodes.Status400BadRequest, title: Loc.Of("Petición no válida"), extensions: extensions),
        };
    }
}

/// <summary>Categoría de log para las operaciones de escritura de la API.</summary>
public sealed class ApiAudit;
