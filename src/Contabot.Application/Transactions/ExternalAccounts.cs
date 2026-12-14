using Contabot.Application.Abstractions;
using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

/// <summary>Comercios y fuentes de ingreso: cuentas externas que se crean la primera vez que se usan.</summary>
internal static class ExternalAccounts
{
    public static async Task<Account> ResolveAsync(
        IAccountRepository accounts, string? name, AccountKind kind, Currency currency, CancellationToken ct)
    {
        var fallback = kind == AccountKind.Expense ? "Sin comercio" : "Sin origen";
        var clean = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();

        var existing = await accounts.FindAsync(clean, kind, ct);
        if (existing is not null) return existing;

        var created = Account.Open(clean, kind, currency);
        accounts.Add(created);
        return created;
    }
}

/// <summary>Origen y destino de un movimiento a partir de «tu cuenta» + comercio/fuente o cuenta destino.</summary>
internal static class MovementParties
{
    public readonly record struct Pair(Account Source, Account Destination, Account Own);

    public static async Task<Result<Pair>> ResolveAsync(
        IAccountRepository accounts, TransactionType type, AccountId accountId, string? payee,
        AccountId? targetAccountId, CancellationToken ct)
    {
        var own = await accounts.GetAsync(accountId, ct);
        if (own is null) return Error.NotFound("La cuenta seleccionada no existe.");
        if (own.Group == AccountGroup.External) return Error.Validation("Selecciona una de tus cuentas.");

        switch (type)
        {
            case TransactionType.Expense:
                return new Pair(own, await ExternalAccounts.ResolveAsync(accounts, payee, AccountKind.Expense, own.Currency, ct), own);
            case TransactionType.Income:
                return new Pair(await ExternalAccounts.ResolveAsync(accounts, payee, AccountKind.Revenue, own.Currency, ct), own, own);
            case TransactionType.Transfer:
                if (targetAccountId is not { } targetId) return Error.Validation("Selecciona la cuenta de destino.");
                var target = await accounts.GetAsync(targetId, ct);
                if (target is null) return Error.NotFound("La cuenta de destino no existe.");
                if (target.Group == AccountGroup.External)
                    return Error.Validation("El destino de una transferencia debe ser una cuenta tuya.");
                return new Pair(own, target, own);
            default:
                return Error.Validation("Tipo de movimiento no válido.");
        }
    }
}
