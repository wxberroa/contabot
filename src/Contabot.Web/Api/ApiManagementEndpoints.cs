using System.Security.Claims;
using Contabot.Application.Abstractions;
using Contabot.Application.Accounts;
using Contabot.Application.Categories;
using Contabot.Application.Queries;
using Contabot.Application.Transactions;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Institutions;
using Contabot.Domain.Security;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Api;

/// <summary>Gestión de cuentas y de movimientos (editar y eliminar). Cada ruta exige su propio permiso del token.</summary>
internal static class ApiManagementEndpoints
{
    public static RouteGroupBuilder MapManagementEndpoints(this RouteGroupBuilder api)
    {
        // --- Cuentas ---------------------------------------------------------------------------------------------
        api.MapPost("/accounts", async (
                    CreateAccountRequest body, HttpContext http,
                    ICommandHandler<OpenAccountCommand, AccountId> open, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                // La API solo gestiona TUS cuentas; los comercios y fuentes de ingreso se crean solos al registrar movimientos.
                if (body.Kind.GroupOf() == AccountGroup.External)
                    return ApiEndpoints.Problem(Error.Validation("kind debe ser checking, savings, cash, investment, creditCard, loan o mortgage."));

                var result = await open.HandleAsync(new OpenAccountCommand(
                    body.Name ?? string.Empty, body.Kind, body.Currency ?? string.Empty, body.OpeningBalance, body.CreditLimit,
                    body.StatementDay, body.GraceDays, body.MonthlyPayment, body.TermMonths, body.AnnualRate,
                    body.InstitutionId is { } i ? new FinancialInstitutionId(i) : null, body.InstitutionName, body.OpeningDate, body.AccountNumber,
                    body.OriginalPrincipal, body.LoanStartDate, body.PaymentDay), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                audit.LogInformation("API escritura: token {TokenId} cuenta creada {AccountId}", TokenId(http), result.Value.Value);
                return Results.Json(new CreatedAccount(result.Value.Value), statusCode: StatusCodes.Status201Created);
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AccountsWrite))
            .WithSummary("Crea una cuenta propia (corriente, ahorro, efectivo, inversión, tarjeta, préstamo o hipoteca).");

        api.MapPatch("/accounts/{id:guid}", async (
                    Guid id, UpdateAccountRequest body, HttpContext http,
                    IFinanceQueries queries, ICommandHandler<EditAccountCommand, AccountId> edit, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                if ((await queries.GetOwnAccountsAsync(ct)).FirstOrDefault(a => a.Id.Value == id) is not { } current)
                    return ApiEndpoints.Problem(Error.NotFound("La cuenta no existe."));

                var result = await edit.HandleAsync(new EditAccountCommand(
                    current.Id, body.Name ?? current.Name, body.OpeningBalance ?? Math.Abs(current.OpeningBalance),
                    body.OpeningDate ?? current.OpeningDate, body.AccountNumber ?? current.AccountNumber,
                    body.CreditLimit, body.StatementDay, body.GraceDays, body.MonthlyPayment, body.TermMonths, body.AnnualRate,
                    body.InstitutionId is { } i ? new FinancialInstitutionId(i) : current.InstitutionId, body.InstitutionName,
                    body.OriginalPrincipal, body.LoanStartDate, body.PaymentDay), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                audit.LogInformation("API escritura: token {TokenId} cuenta editada {AccountId}", TokenId(http), id);
                var updated = (await queries.GetOwnAccountsAsync(ct)).First(a => a.Id.Value == id);
                return Results.Ok(ApiAccount.From(updated));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AccountsWrite))
            .WithSummary("Corrige una cuenta. Lo que no envíes conserva su valor actual. El tipo y la moneda no cambian.");

        api.MapPut("/accounts/{id:guid}/active", async (
                    Guid id, SetActiveRequest body, HttpContext http,
                    ICommandHandler<SetAccountActiveCommand, AccountId> setActive, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                var result = await setActive.HandleAsync(new SetAccountActiveCommand(new AccountId(id), body.Active), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                audit.LogInformation("API escritura: token {TokenId} cuenta {AccountId} activa={Active}", TokenId(http), id, body.Active);
                return Results.NoContent();
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AccountsWrite))
            .WithSummary("Cierra (active=false) o reabre (active=true) una cuenta. El historial se conserva.");

        // --- Categorías ------------------------------------------------------------------------------------------
        api.MapPost("/categories", async (
                    CreateCategoryRequest body, HttpContext http,
                    ICommandHandler<Contabot.Application.Categories.CreateCategoryCommand, CategoryId> create, IFinanceQueries queries, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                var result = await create.HandleAsync(new Contabot.Application.Categories.CreateCategoryCommand(body.Name ?? string.Empty, body.Color), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                var tokenId = TokenId(http);
                var categoryId = result.Value.Value;
                if (audit.IsEnabled(LogLevel.Information)) audit.LogInformation("API escritura: token {TokenId} categoría creada {CategoryId}", tokenId, categoryId);
                var created = (await queries.GetCategoriesAsync(ct)).First(c => c.Id == result.Value);
                return Results.Json(ApiCategory.From(created), statusCode: StatusCodes.Status201Created);
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.CategoriesWrite))
            .WithSummary("Crea una categoría (`name`, `color` opcional `#RRGGBB`). 409 si ya existe una con ese nombre.");

        api.MapPatch("/categories/{id:guid}", async (
                    Guid id, UpdateCategoryRequest body, HttpContext http,
                    ICommandHandler<Contabot.Application.Categories.UpdateCategoryCommand, CategoryId> update, IFinanceQueries queries, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                if ((await queries.GetCategoriesAsync(ct)).FirstOrDefault(c => c.Id.Value == id) is not { } current)
                    return ApiEndpoints.Problem(Error.NotFound("La categoría no existe."));

                var result = await update.HandleAsync(new Contabot.Application.Categories.UpdateCategoryCommand(current.Id, body.Name ?? current.Name, body.Color ?? current.Color), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                var tokenId = TokenId(http);
                if (audit.IsEnabled(LogLevel.Information)) audit.LogInformation("API escritura: token {TokenId} categoría editada {CategoryId}", tokenId, id);
                return Results.Ok(ApiCategory.From((await queries.GetCategoriesAsync(ct)).First(c => c.Id.Value == id)));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.CategoriesWrite))
            .WithSummary("Cambia el nombre o el color de una categoría; lo que se omite se conserva.");

        api.MapDelete("/categories/{id:guid}", async (
                    Guid id, HttpContext http,
                    ICommandHandler<Contabot.Application.Categories.DeleteCategoryCommand, CategoryId> delete, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                var result = await delete.HandleAsync(new Contabot.Application.Categories.DeleteCategoryCommand(new CategoryId(id)), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                var tokenId = TokenId(http);
                if (audit.IsEnabled(LogLevel.Information)) audit.LogInformation("API escritura: token {TokenId} categoría eliminada {CategoryId}", tokenId, id);
                return Results.NoContent();
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.CategoriesWrite))
            .WithSummary("Elimina una categoría: sus movimientos quedan sin categoría y se borran su presupuesto y sus reglas.");

        // --- Movimientos -----------------------------------------------------------------------------------------
        api.MapPatch("/transactions/{id:guid}", async (
                    Guid id, UpdateTransactionRequest body, HttpContext http,
                    IFinanceQueries queries, ICommandHandler<EditTransactionCommand, TransactionId> edit, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                var found = await queries.GetTransactionsAsync(new TransactionFilter(Id: new TransactionId(id), Take: 1), ct);
                if (found.FirstOrDefault() is not { } t) return ApiEndpoints.Problem(Error.NotFound("El movimiento no existe."));

                // Tu cuenta es el origen de un gasto o transferencia y el destino de un ingreso; el comercio, el otro extremo.
                var (ownAccount, payee, target) = t.Type switch
                {
                    TransactionType.Income => (t.DestinationAccountId, t.SourceName, (AccountId?)null),
                    TransactionType.Expense => (t.SourceAccountId, t.DestinationName, (AccountId?)null),
                    _ => (t.SourceAccountId, (string?)null, (AccountId?)t.DestinationAccountId),
                };

                var result = await edit.HandleAsync(new EditTransactionCommand(
                    t.Id, body.Date ?? t.Date, body.Amount ?? t.Amount,
                    body.AccountId is { } a ? new AccountId(a) : ownAccount,
                    body.Description ?? t.Description, body.Payee ?? payee,
                    body.TargetAccountId is { } ta ? new AccountId(ta) : target,
                    body.CategoryId is { } c ? new CategoryId(c) : t.CategoryId,
                    body.DestinationAmount ?? t.DestinationAmount), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                audit.LogInformation("API escritura: token {TokenId} movimiento editado {TransactionId}", TokenId(http), id);
                var updated = (await queries.GetTransactionsAsync(new TransactionFilter(Id: t.Id, Take: 1), ct)).First();
                return Results.Ok(ApiTransaction.From(updated));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsUpdate))
            .WithSummary("Corrige un movimiento (permiso transactions:update). Lo que no envíes conserva su valor actual. El tipo y la moneda no cambian.");

        api.MapDelete("/transactions/{id:guid}", async (
                    Guid id, HttpContext http,
                    ICommandHandler<DeleteTransactionCommand, TransactionId> delete, ILogger<ApiAudit> audit, CancellationToken ct) =>
            {
                var result = await delete.HandleAsync(new DeleteTransactionCommand(new TransactionId(id)), ct);
                if (result.IsFailure) return ApiEndpoints.Problem(result.Error!);

                audit.LogInformation("API escritura: token {TokenId} movimiento eliminado {TransactionId}", TokenId(http), id);
                return Results.NoContent();
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsDelete))
            .WithSummary("Elimina un movimiento. Es un permiso aparte (transactions:delete) y no se puede deshacer.");

        return api;
    }

    private static string TokenId(HttpContext http) => http.User.FindFirstValue(ApiAuth.TokenIdClaim)!;
}
