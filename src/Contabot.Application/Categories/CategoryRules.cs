using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Categories;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Categories;

public sealed record CreateCategoryRuleCommand(string Pattern, CategoryId CategoryId);
public sealed record DeleteCategoryRuleCommand(CategoryRuleId Id);
/// <summary>Aplica las reglas (y lo aprendido del historial) a los movimientos que siguen sin categoría. Devuelve cuántos categorizó.</summary>
public sealed record ApplyCategoryRulesCommand;
/// <summary>
/// Pone la categoría a movimientos concretos (los que propone la IA y la persona acepta). Solo toca los que siguen sin categoría: lo
/// elegido a mano manda. Con <paramref name="RulePattern"/> deja además una regla para los próximos. Devuelve cuántos categorizó.
/// </summary>
public sealed record CategorizeTransactionsCommand(IReadOnlyList<TransactionId> Ids, CategoryId CategoryId, string? RulePattern = null);

/// <summary>Reglas ya cargadas: sirve para categorizar muchas filas (una importación) sin releerlas cada vez.</summary>
internal sealed class CategoryMatcher(IReadOnlyList<CategoryRule> rules)
{
    /// <summary>La regla más específica (texto más largo) que coincida con alguno de los textos.</summary>
    public CategoryId? Match(params string?[] texts) =>
        rules.Where(r => texts.Any(r.Matches)).OrderByDescending(r => r.Pattern.Length).Select(r => (CategoryId?)r.CategoryId).FirstOrDefault();
}

/// <summary>
/// Decide la categoría de un movimiento que llega sin ella: primero tus reglas; si no hay, la que ya usas de forma clara
/// para esa misma descripción. Así «Supermercado Nacional» acaba en Comida sin elegirlo cada vez.
/// </summary>
internal sealed class CategoryResolver(ICategoryRuleRepository rules, ITransactionRepository transactions)
{
    public async Task<CategoryMatcher> LoadAsync(CancellationToken ct = default) => new(await rules.ListAsync(ct));

    public async Task<CategoryId?> ResolveAsync(string? payee, string? description, CancellationToken ct = default)
    {
        if ((await LoadAsync(ct)).Match(payee, description) is { } byRule) return byRule;
        foreach (var text in new[] { description, payee })
            if (!string.IsNullOrWhiteSpace(text) && await transactions.MostUsedCategoryAsync(text, ct) is { } learned)
                return learned;
        return null;
    }
}

internal sealed class CreateCategoryRuleHandler(ICategoryRuleRepository rules, ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<CreateCategoryRuleCommand, CategoryRuleId>
{
    public Task<Result<CategoryRuleId>> HandleAsync(CreateCategoryRuleCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<CategoryRuleId>(async () =>
        {
            if (await categories.GetAsync(c.CategoryId, ct) is null) return Error.NotFound("La categoría no existe.");

            var pattern = CategoryRule.Normalize(c.Pattern);
            if (await rules.FindByPatternAsync(pattern, ct) is { } existing)
            {
                // Mismo texto: se reasigna a la nueva categoría en vez de fallar.
                existing.Change(pattern, c.CategoryId);
                await uow.SaveChangesAsync(ct);
                return existing.Id;
            }

            var rule = CategoryRule.Create(pattern, c.CategoryId);
            rules.Add(rule);
            await uow.SaveChangesAsync(ct);
            return rule.Id;
        });
}

internal sealed class DeleteCategoryRuleHandler(ICategoryRuleRepository rules, IUnitOfWork uow)
    : ICommandHandler<DeleteCategoryRuleCommand, CategoryRuleId>
{
    public async Task<Result<CategoryRuleId>> HandleAsync(DeleteCategoryRuleCommand c, CancellationToken ct = default)
    {
        if (await rules.GetAsync(c.Id, ct) is not { } rule) return Error.NotFound("La regla no existe.");
        rules.Remove(rule);
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}

internal sealed class ApplyCategoryRulesHandler(CategoryResolver resolver, ITransactionRepository transactions, IUnitOfWork uow)
    : ICommandHandler<ApplyCategoryRulesCommand, int>
{
    private const int MaxPerRun = 5000;

    public async Task<Result<int>> HandleAsync(ApplyCategoryRulesCommand command, CancellationToken ct = default)
    {
        var matcher = await resolver.LoadAsync(ct);
        var applied = 0;
        foreach (var t in await transactions.ListUncategorizedAsync(MaxPerRun, ct))
        {
            // Solo las reglas explícitas: reescribir el historial por lo «aprendido» sería sorprendente.
            if (matcher.Match(t.Description) is not { } category) continue;
            t.Recategorize(category);
            applied++;
        }
        if (applied > 0) await uow.SaveChangesAsync(ct);
        return applied;
    }
}

internal sealed class CategorizeTransactionsHandler(
    ITransactionRepository transactions, ICategoryRepository categories, ICategoryRuleRepository rules, IUnitOfWork uow)
    : ICommandHandler<CategorizeTransactionsCommand, int>
{
    private const int MaxIds = 500;

    public Task<Result<int>> HandleAsync(CategorizeTransactionsCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            if (await categories.GetAsync(c.CategoryId, ct) is null) return Error.NotFound("La categoría no existe.");
            if (c.Ids.Count > MaxIds) return Error.Validation("Son demasiados movimientos de una vez.");

            var done = 0;
            foreach (var id in c.Ids.Distinct())
            {
                if (await transactions.GetAsync(id, ct) is not { CategoryId: null, Type: not TransactionType.Transfer } t) continue;
                t.Recategorize(c.CategoryId);
                done++;
            }

            var pattern = CategoryRule.Normalize(c.RulePattern);
            if (done > 0 && pattern.Length >= CategoryRule.MinPatternLength && pattern.Length <= CategoryRule.MaxPatternLength
                && await rules.FindByPatternAsync(pattern, ct) is null)
                rules.Add(CategoryRule.Create(pattern, c.CategoryId));

            if (done > 0) await uow.SaveChangesAsync(ct);
            return done;
        });
}
