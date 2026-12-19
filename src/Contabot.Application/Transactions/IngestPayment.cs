using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

/// <summary>
/// Un pago detectado fuera de Contabot (notificación de Google Wallet o del banco, Atajo de iOS…). El cliente manda lo que
/// sabe —importe, comercio y a qué tarjeta corresponde— y el servidor decide a qué cuenta tuya se refiere.
/// <see cref="Amount"/> va siempre en positivo; <see cref="IsIncome"/> distingue devoluciones y cobros.
/// La clave de idempotencia es obligatoria: el cliente reintenta sin conexión y un mismo pago no debe contarse dos veces.
/// </summary>
public sealed record IngestPaymentCommand(
    DateOnly Date,
    decimal Amount,
    string Merchant,
    IdempotencyKey Idempotency,
    string? CardLast4 = null,
    AccountId? AccountId = null,
    string? Currency = null,
    bool IsIncome = false);

internal sealed class IngestPaymentHandler(IAccountRepository accounts, ICommandHandler<RecordTransactionCommand, RecordedTransaction> record)
    : ICommandHandler<IngestPaymentCommand, RecordedTransaction>
{
    public async Task<Result<RecordedTransaction>> HandleAsync(IngestPaymentCommand c, CancellationToken ct = default)
    {
        if (c.Amount <= 0) return Error.Validation("El importe debe ser mayor que cero (el sentido lo indica el tipo de pago).");
        if (string.IsNullOrWhiteSpace(c.Merchant)) return Error.Validation("Falta el comercio.");

        var account = await ResolveAccountAsync(c, ct);
        if (account.IsFailure) return account.Error!;

        if (c.Currency is { Length: > 0 } currency && !string.Equals(currency.Trim(), account.Value.Currency.Code, StringComparison.OrdinalIgnoreCase))
            return Error.Validation("El pago está en {0} y «{1}» es una cuenta en {2}.", currency.Trim().ToUpperInvariant(), account.Value.Name, account.Value.Currency.Code);

        return await record.HandleAsync(new RecordTransactionCommand(
            c.IsIncome ? TransactionType.Income : TransactionType.Expense,
            c.Date, c.Amount, account.Value.Id, Payee: c.Merchant.Trim(), Idempotency: c.Idempotency), ct);
    }

    private async Task<Result<Account>> ResolveAccountAsync(IngestPaymentCommand c, CancellationToken ct)
    {
        if (c.AccountId is { } id)
        {
            var chosen = await accounts.GetAsync(id, ct);
            return chosen is { IsActive: true, Group: not AccountGroup.External }
                ? chosen
                : Error.NotFound("La cuenta indicada no existe o no está activa.");
        }

        var digits = (c.CardLast4 ?? string.Empty).Trim();
        if (digits.Length is < 3 or > 8 || !digits.All(char.IsAsciiLetterOrDigit))
            return Error.Validation("Indica la cuenta (accountId) o los últimos dígitos de la tarjeta (cardLast4).");

        var matches = await accounts.FindOwnByLastDigitsAsync(digits, ct);
        return matches.Count switch
        {
            1 => matches[0],
            0 => Error.NotFound("Ninguna cuenta activa termina en {0}. Guarda los últimos 4 dígitos en la cuenta o elige una.", digits),
            _ => Error.Conflict($"Varias cuentas terminan en {digits}: {string.Join(", ", matches.Select(m => m.Name))}. Indica cuál con accountId."),
        };
    }
}
