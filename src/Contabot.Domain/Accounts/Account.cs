using Contabot.Domain.Institutions;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Accounts;

public readonly record struct AccountId(Guid Value)
{
    public static AccountId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

public sealed record AccountOpened(AccountId AccountId, string Name, AccountKind Kind) : IDomainEvent;

/// <summary>
/// Raíz del agregado Cuenta. Los importes se guardan SIEMPRE en positivo:
/// en una deuda, <see cref="OpeningBalance"/> es lo que se debía al abrir la cuenta.
/// El signo (deuda = negativo) solo se aplica al calcular el saldo (<see cref="BalanceCalculator"/>).
/// </summary>
public sealed class Account : AggregateRoot<AccountId>
{
    public string Name { get; private set; } = string.Empty;
    public AccountKind Kind { get; private set; }
    public Currency Currency { get; private set; }
    public Money OpeningBalance { get; private set; } = Money.Zero(Currency.Eur);
    public bool IsActive { get; private set; } = true;

    /// <summary>Banco o emisor de la cuenta, tarjeta o préstamo (opcional).</summary>
    public FinancialInstitutionId? InstitutionId { get; private set; }

    public CreditCardTerms? CreditCardTerms { get; private set; }
    public LoanTerms? LoanTerms { get; private set; }

    public AccountGroup Group => Kind.GroupOf();

    private Account() { }

    public static Account Open(string name, AccountKind kind, Currency currency, Money? openingBalance = null,
        FinancialInstitutionId? institutionId = null)
    {
        var opening = openingBalance ?? Money.Zero(currency);
        if (opening.IsNegative)
            throw new DomainException("El saldo inicial se guarda en positivo; el signo lo decide el tipo de cuenta.");
        if (opening.Currency != currency)
            throw new DomainException("El saldo inicial debe estar en la divisa de la cuenta.");
        if (kind.GroupOf() == AccountGroup.External && !opening.IsZero)
            throw new DomainException("Las cuentas externas no tienen saldo inicial.");

        var account = new Account
        {
            Id = AccountId.New(),
            Kind = kind,
            Currency = currency,
            OpeningBalance = opening,
        };
        if (institutionId is not null) account.AssignInstitution(institutionId);
        account.Rename(name);
        account.Raise(new AccountOpened(account.Id, account.Name, kind));
        return account;
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("La cuenta necesita un nombre.");
        Name = name.Trim();
    }

    public void CorrectOpeningBalance(Money amount)
    {
        if (Group == AccountGroup.External) throw new DomainException("Las cuentas externas no tienen saldo inicial.");
        if (amount.IsNegative) throw new DomainException("El saldo inicial se guarda en positivo.");
        if (amount.Currency != Currency) throw new DomainException("El saldo inicial debe estar en la divisa de la cuenta.");
        OpeningBalance = amount;
    }

    /// <summary>Solo las cuentas propias tienen entidad: un comercio o una fuente de ingreso no.</summary>
    public void AssignInstitution(FinancialInstitutionId? institutionId)
    {
        if (institutionId is not null && Group == AccountGroup.External)
            throw new DomainException("Los comercios y las fuentes de ingreso no tienen entidad.");
        InstitutionId = institutionId;
    }

    public void Activate() => IsActive = true;
    public void Deactivate() => IsActive = false;

    public void ConfigureCreditCard(CreditCardTerms terms)
    {
        if (Kind != AccountKind.CreditCard) throw new DomainException("Solo aplica a tarjetas de crédito.");
        if (terms.CreditLimit.Currency != Currency) throw new DomainException("El límite debe estar en la divisa de la cuenta.");
        CreditCardTerms = terms;
    }

    public void ConfigureLoan(LoanTerms terms)
    {
        if (Kind is not (AccountKind.Loan or AccountKind.Mortgage))
            throw new DomainException("Solo aplica a préstamos e hipotecas.");
        if (terms.MonthlyPayment.Currency != Currency) throw new DomainException("La cuota debe estar en la divisa de la cuenta.");
        LoanTerms = terms;
    }
}

public interface IAccountRepository
{
    Task<Account?> GetAsync(AccountId id, CancellationToken ct = default);
    Task<Account?> FindAsync(string name, AccountKind kind, CancellationToken ct = default);
    void Add(Account account);
}
