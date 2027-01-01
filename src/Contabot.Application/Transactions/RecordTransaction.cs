using System.Security.Cryptography;
using System.Text;
using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Transactions;

/// <summary>
/// Alta de movimiento pensada para captura rápida.
/// Gasto: AccountId → comercio (Payee). Ingreso: fuente (Payee) → AccountId.
/// Transferencia: AccountId → TargetAccountId (aquí entran pagar tarjetas y amortizar préstamos). Si las dos cuentas son de
/// monedas distintas, <see cref="Amount"/> es lo que sale del origen y <see cref="DestinationAmount"/> lo que recibe el destino.
/// Con <see cref="Idempotency"/>, repetir la misma petición devuelve el mismo movimiento en vez de duplicarlo.
/// </summary>
public sealed record RecordTransactionCommand(
    TransactionType Type,
    DateOnly Date,
    decimal Amount,
    AccountId AccountId,
    string? Description = null,
    string? Payee = null,
    AccountId? TargetAccountId = null,
    CategoryId? CategoryId = null,
    IdempotencyKey? Idempotency = null,
    decimal? DestinationAmount = null);

/// <param name="Replayed">true si era una repetición y no se creó nada nuevo.</param>
public sealed record RecordedTransaction(TransactionId Id, bool Replayed);

internal sealed class RecordTransactionHandler(
    IAccountRepository accounts,
    ITransactionRepository transactions,
    IIdempotencyStore idempotency,
    Categories.CategoryResolver categoryResolver,
    ICategoryRepository categories,
    IUnitOfWork uow)
    : ICommandHandler<RecordTransactionCommand, RecordedTransaction>
{
    public async Task<Result<RecordedTransaction>> HandleAsync(RecordTransactionCommand c, CancellationToken ct = default)
    {
        if (c.Idempotency is not { } key)
            return await DomainGuard.RunAsync(() => RecordAsync(c, ct, fingerprint: null));

        if (!IsValidKey(key.Value))
            return Error.Validation("La clave de idempotencia debe tener entre 8 y 128 caracteres (letras, números, - _ . :).");

        await using var _ = await idempotency.LockAsync(key, ct);

        var fingerprint = Fingerprint(c);
        var existing = await idempotency.FindAsync(key, ct);
        if (existing is not null)
            return existing.Fingerprint == fingerprint
                ? new RecordedTransaction(existing.TransactionId, Replayed: true)
                : Error.Conflict("Esa clave de idempotencia ya se usó con una petición distinta.");

        return await DomainGuard.RunAsync(() => RecordAsync(c, ct, fingerprint));
    }

    private async Task<Result<RecordedTransaction>> RecordAsync(RecordTransactionCommand c, CancellationToken ct, string? fingerprint)
    {
        var own = await accounts.GetAsync(c.AccountId, ct);
        if (own is null) return Error.NotFound("La cuenta seleccionada no existe.");
        if (own.Group == AccountGroup.External) return Error.Validation("Selecciona una de tus cuentas.");

        if (!await CategoryExistsAsync(c.CategoryId, ct))
            return Error.NotFound("La categoría no existe.");

        Account source, destination;
        switch (c.Type)
        {
            case TransactionType.Expense:
                source = own;
                destination = await ExternalAsync(c.Payee, AccountKind.Expense, own.Currency, ct);
                break;
            case TransactionType.Income:
                source = await ExternalAsync(c.Payee, AccountKind.Revenue, own.Currency, ct);
                destination = own;
                break;
            case TransactionType.Transfer:
                if (c.TargetAccountId is not { } targetId) return Error.Validation("Selecciona la cuenta de destino.");
                var target = await accounts.GetAsync(targetId, ct);
                if (target is null) return Error.NotFound("La cuenta de destino no existe.");
                if (target.Group == AccountGroup.External)
                    return Error.Validation("El destino de una transferencia debe ser una cuenta tuya.");
                source = own;
                destination = target;
                break;
            default:
                return Error.Validation("Tipo de movimiento no válido.");
        }

        // Sin categoría elegida, se usan tus reglas y lo que ya haces con ese comercio.
        var category = c.CategoryId;
        if (category is null && c.Type != TransactionType.Transfer)
            category = await categoryResolver.ResolveAsync(c.Payee, c.Description, ct);

        var transaction = Transaction.Record(
            c.Date,
            string.IsNullOrWhiteSpace(c.Description) ? c.Payee : c.Description,
            Money.Of(c.Amount, own.Currency),
            source, destination, category, destinationAmount: c.DestinationAmount);

        transactions.Add(transaction);
        if (c.Idempotency is { } key && fingerprint is not null)
            idempotency.Remember(key, fingerprint, transaction.Id); // se confirma junto con el movimiento
        await uow.SaveChangesAsync(ct);
        return new RecordedTransaction(transaction.Id, Replayed: false);
    }

    private async Task<bool> CategoryExistsAsync(CategoryId? id, CancellationToken ct) =>
        id is not { } chosen || await categories.GetAsync(chosen, ct) is not null;

    private Task<Account> ExternalAsync(string? name, AccountKind kind, Currency currency, CancellationToken ct) =>
        ExternalAccounts.ResolveAsync(accounts, name, kind, currency, ct);

    private static bool IsValidKey(string value) =>
        value.Length is >= 8 and <= 128 && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or ':');

    /// <summary>Huella del contenido: la misma clave con datos distintos es un error del cliente, no un reintento.</summary>
    private static string Fingerprint(RecordTransactionCommand c)
    {
        var canonical = string.Join('|', c.Type, c.Date.ToString("O"), c.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            c.AccountId.Value, c.TargetAccountId?.Value, c.CategoryId?.Value, c.Payee?.Trim(), c.Description?.Trim(),
            c.DestinationAmount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
