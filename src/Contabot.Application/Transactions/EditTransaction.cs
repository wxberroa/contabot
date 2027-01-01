using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

/// <summary>
/// Corrige un movimiento. El tipo y la moneda no cambian. <paramref name="AccountId"/> es tu cuenta (origen de un gasto o
/// transferencia, destino de un ingreso); <paramref name="TargetAccountId"/> solo en transferencias.
/// </summary>
public sealed record EditTransactionCommand(
    TransactionId Id,
    DateOnly Date,
    decimal Amount,
    AccountId AccountId,
    string? Description = null,
    string? Payee = null,
    AccountId? TargetAccountId = null,
    CategoryId? CategoryId = null,
    decimal? DestinationAmount = null);

internal sealed class EditTransactionHandler(
    IAccountRepository accounts, ITransactionRepository transactions, ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<EditTransactionCommand, TransactionId>
{
    public Task<Result<TransactionId>> HandleAsync(EditTransactionCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<TransactionId>(async () =>
        {
            if (await transactions.GetAsync(c.Id, ct) is not { } transaction)
                return Error.NotFound("El movimiento no existe.");

            if (c.CategoryId is { } chosen && await categories.GetAsync(chosen, ct) is null)
                return Error.NotFound("La categoría no existe.");

            var currency = transaction.Amount.Currency;
            var own = await accounts.GetAsync(c.AccountId, ct);
            if (own is null) return Error.NotFound("La cuenta seleccionada no existe.");
            if (own.Group == AccountGroup.External) return Error.Validation("Selecciona una de tus cuentas.");

            Account source, destination;
            switch (transaction.Type)
            {
                case TransactionType.Expense:
                    source = own;
                    destination = await ExternalAccounts.ResolveAsync(accounts, c.Payee, AccountKind.Expense, currency, ct);
                    break;
                case TransactionType.Income:
                    source = await ExternalAccounts.ResolveAsync(accounts, c.Payee, AccountKind.Revenue, currency, ct);
                    destination = own;
                    break;
                default:
                    if (c.TargetAccountId is not { } targetId) return Error.Validation("Selecciona la cuenta de destino.");
                    var target = await accounts.GetAsync(targetId, ct);
                    if (target is null) return Error.NotFound("La cuenta de destino no existe.");
                    if (target.Group == AccountGroup.External)
                        return Error.Validation("El destino de una transferencia debe ser una cuenta tuya.");
                    source = own;
                    destination = target;
                    break;
            }

            transaction.Amend(c.Date, Money.Of(c.Amount, currency),
                string.IsNullOrWhiteSpace(c.Description) ? c.Payee : c.Description,
                c.CategoryId, source, destination, c.DestinationAmount);

            await uow.SaveChangesAsync(ct);
            return transaction.Id;
        });
}
