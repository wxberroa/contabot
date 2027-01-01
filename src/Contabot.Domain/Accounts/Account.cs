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
    public const int MaxNameLength = 120;
    public string Name { get; private set; } = string.Empty;
    public AccountKind Kind { get; private set; }
    public Currency Currency { get; private set; }
    public Money OpeningBalance { get; private set; } = Money.Zero(Currency.Eur);

    /// <summary>
    /// Fecha a la que corresponde <see cref="OpeningBalance"/>: los movimientos empiezan a contar desde ella y no puede
    /// haberlos anteriores. <c>null</c> = sin fecha (cuentas anteriores a esta función, comercios y fuentes de ingreso).
    /// </summary>
    public DateOnly? OpeningDate { get; private set; }

    /// <summary>
    /// Número de cuenta, IBAN o de préstamo. En tarjetas de crédito SOLO los últimos 4 dígitos: no se guarda el número
    /// completo (con él y el resto de datos de la tarjeta se podría pagar con ella).
    /// </summary>
    public string? AccountNumber { get; private set; }
    public const int MaxAccountNumberLength = 34; // longitud máxima de un IBAN
    public bool IsActive { get; private set; } = true;

    /// <summary>Banco o emisor de la cuenta, tarjeta o préstamo (opcional).</summary>
    public FinancialInstitutionId? InstitutionId { get; private set; }

    /// <summary>
    /// Persona titular de la cuenta (id de usuario). Es solo informativo: en una casa cada quien ve lo suyo y lo común según su rol, y el titular
    /// dice de quién es cada cuenta. Sin vínculo con la tabla de usuarios, que vive en otro contexto; si el usuario se elimina,
    /// la lectura ya no encuentra su nombre y la cuenta queda sin titular visible.
    /// </summary>
    public string? HolderId { get; private set; }
    public const int MaxHolderIdLength = 450;

    public CreditCardTerms? CreditCardTerms { get; private set; }
    public LoanTerms? LoanTerms { get; private set; }

    public AccountGroup Group => Kind.GroupOf();

    private Account() { }

    public static Account Open(string name, AccountKind kind, Currency currency, Money? openingBalance = null,
        FinancialInstitutionId? institutionId = null, DateOnly? openingDate = null, string? accountNumber = null)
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
            OpeningDate = openingDate,
        };
        if (institutionId is not null) account.AssignInstitution(institutionId);
        account.ChangeAccountNumber(accountNumber);
        account.Rename(name);
        account.Raise(new AccountOpened(account.Id, account.Name, kind));
        return account;
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("La cuenta necesita un nombre.");
        var clean = name.Trim();
        if (clean.Length > MaxNameLength) throw new DomainException("El nombre admite como máximo {0} caracteres.", MaxNameLength);
        Name = clean;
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

    /// <summary>
    /// Cambia la fecha del saldo inicial. <paramref name="earliestMovement"/> es la fecha del movimiento más antiguo de la
    /// cuenta (si lo hay): la apertura no puede quedar después de él.
    /// </summary>
    public void ChangeOpeningDate(DateOnly? date, DateOnly? earliestMovement = null)
    {
        if (Group == AccountGroup.External) throw new DomainException("Las cuentas externas no tienen fecha de apertura.");
        if (date is { } d && earliestMovement is { } first && d > first)
            throw new DomainException("La cuenta tiene movimientos desde el {0:dd/MM/yyyy}: la fecha de apertura no puede ser posterior.", first);
        OpeningDate = date;
    }

    public void ChangeAccountNumber(string? number)
    {
        var clean = string.Join(' ', (number ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (clean.Length == 0) { AccountNumber = null; return; }

        if (Group == AccountGroup.External) throw new DomainException("Los comercios y las fuentes de ingreso no tienen número de cuenta.");
        if (clean.Length > MaxAccountNumberLength) throw new DomainException("El número admite como máximo {0} caracteres.", MaxAccountNumberLength);
        if (!clean.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is ' ' or '-'))
            throw new DomainException("El número solo admite letras, dígitos, espacios y guiones.");
        if (Kind == AccountKind.CreditCard && !(clean.Length == 4 && clean.All(char.IsAsciiDigit)))
            throw new DomainException("En una tarjeta guarda solo los últimos 4 dígitos (no el número completo).");
        AccountNumber = clean;
    }

    /// <summary>Solo las cuentas propias tienen titular; <c>null</c> lo quita.</summary>
    public void AssignHolder(string? userId)
    {
        var clean = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
        if (clean is not null && Group == AccountGroup.External) throw new DomainException("Los comercios y las fuentes de ingreso no tienen titular.");
        if (clean is { Length: > MaxHolderIdLength }) throw new DomainException("El titular no es válido.");
        HolderId = clean;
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
    /// <summary>Una cuenta tuya (activo o deuda) por nombre, sin distinguir mayúsculas.</summary>
    Task<Account?> FindOwnByNameAsync(string name, CancellationToken ct = default);
    /// <summary>Cuentas tuyas activas cuyo número termina en esos dígitos (pensado para tarjetas: «…1234»).</summary>
    Task<IReadOnlyList<Account>> FindOwnByLastDigitsAsync(string digits, CancellationToken ct = default);
    void Add(Account account);
}
