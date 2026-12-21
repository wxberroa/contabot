using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Categories;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

/// <summary>
/// Cambia la categoría de varios movimientos a la vez (<c>null</c> la quita). Las transferencias no llevan categoría y se
/// saltan. Devuelve cuántos cambiaron de verdad.
/// </summary>
public sealed record RecategorizeTransactionsCommand(IReadOnlyList<TransactionId> Ids, CategoryId? CategoryId);

internal sealed class RecategorizeTransactionsHandler(ITransactionRepository transactions, ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<RecategorizeTransactionsCommand, int>
{
    public Task<Result<int>> HandleAsync(RecategorizeTransactionsCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            if (c.Ids.Count == 0) return Error.Validation("Selecciona al menos un movimiento.");
            if (c.CategoryId is { } id && await categories.GetAsync(id, ct) is null) return Error.NotFound("La categoría no existe.");

            var changed = 0;
            foreach (var t in await transactions.ListAsync(c.Ids.Distinct().ToList(), ct))
            {
                if (t.Type == TransactionType.Transfer || t.CategoryId == c.CategoryId) continue;
                t.Recategorize(c.CategoryId);
                changed++;
            }

            if (changed > 0) await uow.SaveChangesAsync(ct);
            return changed;
        });
}

/// <summary>Envía varios movimientos a la papelera a la vez. Devuelve cuántos envió.</summary>
public sealed record DeleteTransactionsCommand(IReadOnlyList<TransactionId> Ids);

internal sealed class DeleteTransactionsHandler(ITransactionRepository transactions, IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<DeleteTransactionsCommand, int>
{
    public Task<Result<int>> HandleAsync(DeleteTransactionsCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            if (c.Ids.Count == 0) return Error.Validation("Selecciona al menos un movimiento.");

            var found = await transactions.ListAsync(c.Ids.Distinct().ToList(), ct);
            var now = clock.GetUtcNow();
            foreach (var t in found) t.MoveToTrash(now);
            if (found.Count > 0) await uow.SaveChangesAsync(ct);
            return found.Count;
        });
}
