using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Application.Institutions;
using Contabot.Domain.Currencies;
using Contabot.Domain.Institutions;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Accounts;

public sealed record OpenAccountCommand(
    string Name,
    AccountKind Kind,
    string Currency,
    decimal OpeningBalance,
    decimal? CreditLimit = null,
    int? StatementDay = null,
    int? GraceDays = null,
    decimal? MonthlyPayment = null,
    int? TermMonths = null,
    decimal? AnnualRate = null,
    FinancialInstitutionId? InstitutionId = null,
    string? NewInstitutionName = null,
    DateOnly? OpeningDate = null,
    string? AccountNumber = null,
    decimal? OriginalPrincipal = null,
    DateOnly? LoanStartDate = null,
    int? PaymentDay = null);

internal sealed class OpenAccountHandler(
    IAccountRepository accounts, ICurrencyRepository currencies, IFinancialInstitutionRepository institutions,
    IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<OpenAccountCommand, AccountId>
{
    public Task<Result<AccountId>> HandleAsync(OpenAccountCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<AccountId>(async () =>
        {
            if (await accounts.FindAsync(c.Name.Trim(), c.Kind, ct) is not null)
                return Error.Conflict("Ya existe una cuenta «{0}» de ese tipo.", c.Name.Trim());

            if (c.OpeningDate is { } date && date > DateOnly.FromDateTime(clock.GetLocalNow().DateTime))
                return Error.Validation("La fecha del saldo no puede ser futura.");

            var currency = Currency.Of(c.Currency);
            if (await currencies.GetAsync(currency, ct) is not { IsEnabled: true })
                return Error.Validation("La moneda {0} no está activa. Actívala en Monedas.", currency);

            var institution = await InstitutionResolver.ResolveAsync(institutions, c.InstitutionId, c.NewInstitutionName, ct);
            if (institution.IsFailure) return institution.Error!;

            var account = Account.Open(c.Name, c.Kind, currency, Money.Of(c.OpeningBalance, currency), institution.Value, c.OpeningDate, c.AccountNumber);

            if (c.Kind == AccountKind.CreditCard && c.CreditLimit is { } limit)
                account.ConfigureCreditCard(CreditCardTerms.Of(
                    Money.Of(limit, currency), c.StatementDay ?? 1, c.GraceDays ?? CreditCardTerms.TypicalGraceDays, c.AnnualRate));

            if (c.Kind is AccountKind.Loan or AccountKind.Mortgage && c.MonthlyPayment is { } payment && c.TermMonths is { } term)
            {
                if (c.LoanStartDate is { } start && start > DateOnly.FromDateTime(clock.GetLocalNow().DateTime).AddYears(1))
                    return Error.Validation("La fecha de inicio del préstamo no puede estar a más de un año en el futuro.");
                account.ConfigureLoan(LoanTerms.Of(Money.Of(payment, currency), term, c.AnnualRate,
                    c.OriginalPrincipal, c.LoanStartDate, c.PaymentDay));
            }

            accounts.Add(account);
            await uow.SaveChangesAsync(ct);
            return account.Id;
        });
}
