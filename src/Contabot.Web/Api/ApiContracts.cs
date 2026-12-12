using System.Text.Json.Serialization;
using Contabot.Application.Queries;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Api;

// Contrato público de la API v1. Es independiente del modelo interno: los ids son GUID planos
// y los nombres no cambian aunque el dominio se refactorice.

public sealed record ApiAccount(
    Guid Id, string Name, string Kind, string Group, string Currency,
    decimal Balance, bool IsActive, decimal? CreditLimit, decimal? AvailableCredit, string? Institution = null)
{
    public static ApiAccount From(AccountDto a) =>
        new(a.Id.Value, a.Name, a.Kind.ToString(), a.Group.ToString(), a.Currency, a.SignedBalance, a.IsActive, a.CreditLimit, a.AvailableCredit, a.InstitutionName);
}

public sealed record ApiCategory(Guid Id, string Name, string? Color)
{
    public static ApiCategory From(CategoryDto c) => new(c.Id.Value, c.Name, c.Color);
}

public sealed record ApiTransaction(
    Guid Id, DateOnly Date, string Description, decimal Amount, string Currency, TransactionType Type,
    Guid SourceAccountId, string SourceName, Guid DestinationAccountId, string DestinationName,
    Guid? CategoryId, string? CategoryName)
{
    public static ApiTransaction From(TransactionDto t) =>
        new(t.Id.Value, t.Date, t.Description, t.Amount, t.Currency, t.Type,
            t.SourceAccountId.Value, t.SourceName, t.DestinationAccountId.Value, t.DestinationName, t.CategoryId?.Value, t.CategoryName);
}

/// <param name="Type">expense | income | transfer</param>
/// <param name="AccountId">Tu cuenta: origen del gasto o de la transferencia, destino del ingreso.</param>
/// <param name="Payee">Comercio (gasto) o fuente (ingreso). Se crea la primera vez que se usa.</param>
/// <param name="TargetAccountId">Solo transferencias. Pagar una tarjeta o préstamo = transferencia hacia esa cuenta.</param>
public sealed record CreateTransactionRequest(
    TransactionType Type, DateOnly Date, decimal Amount, Guid AccountId,
    string? Description = null, string? Payee = null, Guid? TargetAccountId = null, Guid? CategoryId = null);

public sealed record CreatedTransaction(Guid Id, [property: JsonPropertyName("replayed")] bool Replayed);
