using Contabot.Application.Abstractions;
using Contabot.Application.Ai;
using Contabot.Application.Categories;
using Contabot.Domain.Categories;
using Contabot.Domain.Security;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Api;

/// <summary>Categorías sugeridas por la IA para los movimientos sin categoría, y aplicarlas una vez la persona las acepta.</summary>
internal static class ApiCategorizeEndpoints
{
    public sealed record CategorizeRequest(List<Guid>? TransactionIds, Guid CategoryId, string? RulePattern);

    public static RouteGroupBuilder MapCategorizeEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/categories/suggest", async (ICategorySuggester suggester, CancellationToken ct) =>
            {
                var r = await suggester.SuggestAsync(ct);
                return Results.Ok(new
                {
                    succeeded = r.Succeeded, error = r.Error, pending = r.Pending,
                    items = r.Items.Select(i => new { text = i.Text, count = i.Count, total = i.Total, currency = i.Currency, categoryId = i.CategoryId, categoryName = i.CategoryName, transactionIds = i.TransactionIds }),
                });
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.AiChat))
            .WithSummary("Pide a la IA una categoría para los movimientos sin categoría, agrupados por comercio. No guarda nada: cada grupo trae sus transactionIds para aplicarlo con POST /transactions/categorize. Al proveedor solo se envían los textos y los nombres de categoría.");

        api.MapPost("/transactions/categorize", async (CategorizeRequest body, ICommandHandler<CategorizeTransactionsCommand, int> handler, CancellationToken ct) =>
            {
                var ids = (body.TransactionIds ?? []).Select(i => new TransactionId(i)).ToList();
                var result = await handler.HandleAsync(new CategorizeTransactionsCommand(ids, new CategoryId(body.CategoryId), body.RulePattern), ct);
                return result.IsFailure ? ApiEndpoints.Problem(result.Error!) : Results.Ok(new { categorized = result.Value });
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.TransactionsUpdate))
            .WithSummary("Pone la categoría a movimientos que siguen sin ella (no pisa los ya categorizados). Con rulePattern deja además una regla para los próximos. Responde cuántos categorizó.");

        return api;
    }
}
