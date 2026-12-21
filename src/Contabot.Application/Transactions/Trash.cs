using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

/// <summary>Cuántos días se guarda un movimiento en la papelera antes de borrarse definitivamente.</summary>
public static class TrashPolicy
{
    public const int RetentionDays = 30;
}

/// <summary>Saca movimientos de la papelera y vuelven a contar. Devuelve cuántos recuperó.</summary>
public sealed record RestoreTransactionsCommand(IReadOnlyList<TransactionId> Ids);

internal sealed class RestoreTransactionsHandler(ITransactionRepository transactions, IUnitOfWork uow)
    : ICommandHandler<RestoreTransactionsCommand, int>
{
    public Task<Result<int>> HandleAsync(RestoreTransactionsCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            if (c.Ids.Count == 0) return Error.Validation("Selecciona al menos un movimiento.");

            var found = await transactions.ListTrashedAsync(c.Ids.Distinct().ToList(), ct);
            foreach (var t in found) t.Restore();
            if (found.Count > 0) await uow.SaveChangesAsync(ct);
            return found.Count;
        });
}

/// <summary>
/// Borra para siempre lo que está en la papelera: los movimientos indicados o, sin lista, todos. Es irreversible.
/// Devuelve cuántos borró.
/// </summary>
public sealed record PurgeTrashCommand(IReadOnlyList<TransactionId>? Ids = null);

internal sealed class PurgeTrashHandler(ITransactionRepository transactions, IUnitOfWork uow)
    : ICommandHandler<PurgeTrashCommand, int>
{
    public Task<Result<int>> HandleAsync(PurgeTrashCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            if (c.Ids is { Count: 0 }) return Error.Validation("Selecciona al menos un movimiento.");

            var found = await transactions.ListTrashedAsync(c.Ids?.Distinct().ToList(), ct);
            foreach (var t in found) transactions.Remove(t);
            if (found.Count > 0) await uow.SaveChangesAsync(ct);
            return found.Count;
        });
}

/// <summary>Borra definitivamente lo que lleva en la papelera más de <see cref="TrashPolicy.RetentionDays"/> días.</summary>
public sealed record PurgeExpiredTrashCommand;

internal sealed class PurgeExpiredTrashHandler(ITransactionRepository transactions, IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<PurgeExpiredTrashCommand, int>
{
    public Task<Result<int>> HandleAsync(PurgeExpiredTrashCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            var expired = await transactions.ListTrashedBeforeAsync(clock.GetUtcNow().AddDays(-TrashPolicy.RetentionDays), ct);
            foreach (var t in expired) transactions.Remove(t);
            if (expired.Count > 0) await uow.SaveChangesAsync(ct);
            return expired.Count;
        });
}
