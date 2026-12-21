using Contabot.Application.Abstractions;
using Contabot.Application.Transactions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Recurring;

/// <summary>
/// Gasto, ingreso o transferencia que se repite. Mismos campos que un movimiento normal más la frecuencia, la primera
/// fecha y, opcionalmente, la última. Las ocurrencias vencidas se crean solas (ver <see cref="ProcessDueRecurringCommand"/>).
/// </summary>
public sealed record CreateRecurringCommand(
    TransactionType Type,
    decimal Amount,
    AccountId AccountId,
    Frequency Frequency,
    DateOnly FirstDate,
    DateOnly? EndDate = null,
    string? Description = null,
    string? Payee = null,
    AccountId? TargetAccountId = null,
    CategoryId? CategoryId = null);

/// <summary>
/// Corrige la plantilla; <paramref name="NextDue"/> es la próxima fecha y fija el día de las siguientes. Por defecto el cambio
/// vale desde la próxima ocurrencia («esta y las siguientes»); con <paramref name="ApplyToPast"/> también se corrigen los
/// movimientos que ya creó («todas»: importe, comercio, categoría y cuentas).
/// </summary>
public sealed record EditRecurringCommand(
    RecurringTransactionId Id,
    decimal Amount,
    AccountId AccountId,
    Frequency Frequency,
    DateOnly NextDue,
    DateOnly? EndDate = null,
    string? Description = null,
    string? Payee = null,
    AccountId? TargetAccountId = null,
    CategoryId? CategoryId = null,
    bool ApplyToPast = false);

/// <summary>Salta la próxima ocurrencia («solo esta»): no se crea ese movimiento y el calendario sigue con la siguiente.</summary>
public sealed record SkipRecurringCommand(RecurringTransactionId Id);

public sealed record SetRecurringActiveCommand(RecurringTransactionId Id, bool Active);
public sealed record DeleteRecurringCommand(RecurringTransactionId Id);

/// <summary>Crea los movimientos de todas las recurrencias vencidas. Devuelve cuántos movimientos se crearon.</summary>
public sealed record ProcessDueRecurringCommand;

internal sealed class CreateRecurringHandler(
    IAccountRepository accounts, IRecurringTransactionRepository recurring, ITransactionRepository transactions,
    IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<CreateRecurringCommand, RecurringTransactionId>
{
    public Task<Result<RecurringTransactionId>> HandleAsync(CreateRecurringCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<RecurringTransactionId>(async () =>
        {
            var parties = await MovementParties.ResolveAsync(accounts, c.Type, c.AccountId, c.Payee, c.TargetAccountId, ct);
            if (parties.IsFailure) return parties.Error!;
            var p = parties.Value;

            var item = RecurringTransaction.Create(
                string.IsNullOrWhiteSpace(c.Description) ? c.Payee : c.Description,
                Money.Of(c.Amount, p.Own.Currency), p.Source, p.Destination, c.CategoryId, c.Frequency, c.FirstDate, c.EndDate);
            recurring.Add(item);

            // Si la primera fecha ya pasó, se generan ahora mismo las ocurrencias vencidas.
            var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            RecurringProcessor.AddDue(item, p.Source, p.Destination, today, transactions);
            await uow.SaveChangesAsync(ct);
            return item.Id;
        });
}

internal sealed class EditRecurringHandler(
    IAccountRepository accounts, IRecurringTransactionRepository recurring, ITransactionRepository transactions, IUnitOfWork uow)
    : ICommandHandler<EditRecurringCommand, RecurringTransactionId>
{
    public Task<Result<RecurringTransactionId>> HandleAsync(EditRecurringCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<RecurringTransactionId>(async () =>
        {
            if (await recurring.GetAsync(c.Id, ct) is not { } item)
                return Error.NotFound("El movimiento recurrente no existe.");

            var parties = await MovementParties.ResolveAsync(accounts, item.Type, c.AccountId, c.Payee, c.TargetAccountId, ct);
            if (parties.IsFailure) return parties.Error!;
            var p = parties.Value;

            item.Amend(string.IsNullOrWhiteSpace(c.Description) ? c.Payee : c.Description,
                Money.Of(c.Amount, item.Amount.Currency), p.Source, p.Destination, c.CategoryId, c.Frequency, c.NextDue, c.EndDate);

            if (c.ApplyToPast)
                foreach (var past in await transactions.ListByRecurringAsync(item.Id.Value, ct))
                    past.Amend(past.Date, item.Amount, item.Description, item.CategoryId, p.Source, p.Destination);

            await uow.SaveChangesAsync(ct);
            return item.Id;
        });
}

internal sealed class SkipRecurringHandler(IRecurringTransactionRepository recurring, IUnitOfWork uow)
    : ICommandHandler<SkipRecurringCommand, RecurringTransactionId>
{
    public Task<Result<RecurringTransactionId>> HandleAsync(SkipRecurringCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<RecurringTransactionId>(async () =>
        {
            if (await recurring.GetAsync(c.Id, ct) is not { } item)
                return Error.NotFound("El movimiento recurrente no existe.");
            item.SkipNext();
            await uow.SaveChangesAsync(ct);
            return item.Id;
        });
}

internal sealed class SetRecurringActiveHandler(
    IRecurringTransactionRepository recurring, IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<SetRecurringActiveCommand, RecurringTransactionId>
{
    public Task<Result<RecurringTransactionId>> HandleAsync(SetRecurringActiveCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<RecurringTransactionId>(async () =>
        {
            if (await recurring.GetAsync(c.Id, ct) is not { } item)
                return Error.NotFound("El movimiento recurrente no existe.");

            if (c.Active) item.Resume(DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
            else item.Pause();
            await uow.SaveChangesAsync(ct);
            return item.Id;
        });
}

internal sealed class DeleteRecurringHandler(IRecurringTransactionRepository recurring, IUnitOfWork uow)
    : ICommandHandler<DeleteRecurringCommand, RecurringTransactionId>
{
    public async Task<Result<RecurringTransactionId>> HandleAsync(DeleteRecurringCommand c, CancellationToken ct = default)
    {
        if (await recurring.GetAsync(c.Id, ct) is not { } item)
            return Error.NotFound("El movimiento recurrente no existe.");
        recurring.Remove(item); // los movimientos ya creados se conservan
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}

internal sealed class ProcessDueRecurringHandler(
    IAccountRepository accounts, IRecurringTransactionRepository recurring, ITransactionRepository transactions,
    IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<ProcessDueRecurringCommand, int>
{
    // Una sola instancia de la app: basta un cerrojo en memoria para que el proceso periódico y un alta no se pisen.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<Result<int>> HandleAsync(ProcessDueRecurringCommand command, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            var total = 0;
            foreach (var item in await recurring.ListDueAsync(today, ct))
            {
                var source = await accounts.GetAsync(item.SourceAccountId, ct);
                var destination = await accounts.GetAsync(item.DestinationAccountId, ct);
                if (source is null || destination is null)
                    item.Pause();
                else
                    total += RecurringProcessor.AddDue(item, source, destination, today, transactions);
                await uow.SaveChangesAsync(ct); // movimientos + calendario avanzado, juntos
            }
            return total;
        }
        finally
        {
            Gate.Release();
        }
    }
}

internal static class RecurringProcessor
{
    /// <summary>Genera las ocurrencias vencidas, las registra en el repositorio y devuelve cuántas son.</summary>
    public static int AddDue(
        RecurringTransaction item, Account source, Account destination, DateOnly today, ITransactionRepository transactions)
    {
        var created = item.GenerateDue(today, source, destination);
        foreach (var tx in created) transactions.Add(tx);
        return created.Count;
    }
}
