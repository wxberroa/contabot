using Contabot.Application.Abstractions;
using Contabot.Application.Institutions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Institutions;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Accounts;

/// <summary>
/// Corrige los datos de una cuenta propia. La moneda y el tipo no cambian. Las condiciones de tarjeta o préstamo que se
/// dejan vacías se conservan como están.
/// </summary>
public sealed record EditAccountCommand(
    AccountId Id,
    string Name,
    decimal OpeningBalance,
    DateOnly? OpeningDate,
    string? AccountNumber = null,
    decimal? CreditLimit = null,
    int? StatementDay = null,
    int? GraceDays = null,
    decimal? MonthlyPayment = null,
    int? TermMonths = null,
    decimal? AnnualRate = null,
    FinancialInstitutionId? InstitutionId = null,
    string? NewInstitutionName = null,
    decimal? OriginalPrincipal = null,
    DateOnly? LoanStartDate = null,
    int? PaymentDay = null);

/// <summary>Cambia la persona titular de una cuenta propia; <c>null</c> la deja sin titular.</summary>
public sealed record SetAccountHolderCommand(AccountId Id, string? HolderId);

/// <summary>Cerrar una cuenta la oculta del Resumen y de los formularios; el historial se conserva.</summary>
public sealed record SetAccountActiveCommand(AccountId Id, bool Active);

internal sealed class EditAccountHandler(
    IAccountRepository accounts, ITransactionRepository transactions, IFinancialInstitutionRepository institutions,
    IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<EditAccountCommand, AccountId>
{
    public Task<Result<AccountId>> HandleAsync(EditAccountCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<AccountId>(async () =>
        {
            if (await accounts.GetAsync(c.Id, ct) is not { } account) return Error.NotFound("La cuenta no existe.");
            if (account.Group == AccountGroup.External) return Error.Validation("Solo se editan tus cuentas.");

            if (await accounts.FindAsync(c.Name.Trim(), account.Kind, ct) is { } other && other.Id != c.Id)
                return Error.Conflict("Ya existe una cuenta «{0}» de ese tipo.", c.Name.Trim());
            if (c.OpeningDate is { } date && date > DateOnly.FromDateTime(clock.GetLocalNow().DateTime))
                return Error.Validation("La fecha del saldo no puede ser futura.");

            var institution = await InstitutionResolver.ResolveAsync(institutions, c.InstitutionId, c.NewInstitutionName, ct);
            if (institution.IsFailure) return institution.Error!;

            var currency = account.Currency;
            account.Rename(c.Name);
            account.CorrectOpeningBalance(Money.Of(c.OpeningBalance, currency));
            account.ChangeOpeningDate(c.OpeningDate, await transactions.EarliestDateAsync(c.Id, ct));
            account.ChangeAccountNumber(c.AccountNumber);
            account.AssignInstitution(institution.Value);

            if (account.Kind == AccountKind.CreditCard && c.CreditLimit is { } limit)
                account.ConfigureCreditCard(CreditCardTerms.Of(Money.Of(limit, currency),
                    c.StatementDay ?? account.CreditCardTerms?.StatementDay ?? 1,
                    c.GraceDays ?? account.CreditCardTerms?.GraceDays ?? CreditCardTerms.TypicalGraceDays,
                    account.CreditCardTerms?.AnnualRate));

            if (account.Kind is AccountKind.Loan or AccountKind.Mortgage && c.MonthlyPayment is { } payment && c.TermMonths is { } term)
            {
                var old = account.LoanTerms;
                account.ConfigureLoan(LoanTerms.Of(Money.Of(payment, currency), term, c.AnnualRate ?? old?.AnnualRate,
                    c.OriginalPrincipal ?? old?.OriginalPrincipal, c.LoanStartDate ?? old?.StartDate, c.PaymentDay ?? old?.PaymentDay));
            }

            await uow.SaveChangesAsync(ct);
            return account.Id;
        });
}

internal sealed class SetAccountActiveHandler(IAccountRepository accounts, IUnitOfWork uow)
    : ICommandHandler<SetAccountActiveCommand, AccountId>
{
    public async Task<Result<AccountId>> HandleAsync(SetAccountActiveCommand c, CancellationToken ct = default)
    {
        if (await accounts.GetAsync(c.Id, ct) is not { } account) return Error.NotFound("La cuenta no existe.");
        if (account.Group == AccountGroup.External) return Error.Validation("Solo se cierran tus cuentas.");

        if (c.Active) account.Activate();
        else account.Deactivate();
        await uow.SaveChangesAsync(ct);
        return account.Id;
    }
}

internal sealed class SetAccountHolderHandler(IAccountRepository accounts, Users.IUserDirectory users, IUnitOfWork uow)
    : ICommandHandler<SetAccountHolderCommand, AccountId>
{
    public Task<Result<AccountId>> HandleAsync(SetAccountHolderCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<AccountId>(async () =>
        {
            if (await accounts.GetAsync(c.Id, ct) is not { } account) return Error.NotFound("La cuenta no existe.");
            if (account.Group == AccountGroup.External) return Error.Validation("Solo tus cuentas tienen titular.");
            if (!string.IsNullOrWhiteSpace(c.HolderId) && await users.FindAsync(c.HolderId.Trim(), ct) is null)
                return Error.NotFound("El usuario no existe.");

            account.AssignHolder(c.HolderId);
            await uow.SaveChangesAsync(ct);
            return account.Id;
        });
}
