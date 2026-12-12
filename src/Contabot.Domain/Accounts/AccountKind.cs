using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Accounts;

/// <summary>Tipo concreto de cuenta. Determina su <see cref="AccountGroup"/>.</summary>
public enum AccountKind
{
    // Activos: lo que tienes
    Checking = 0,
    Savings = 1,
    Cash = 2,
    Investment = 3,

    // Pasivos: lo que debes
    CreditCard = 10,
    Loan = 11,
    Mortgage = 12,

    // Externas: origen o destino de las transacciones
    Expense = 20,
    Revenue = 21,
}

public enum AccountGroup
{
    Asset,
    Liability,
    External,
}

public static class AccountKindExtensions
{
    public static AccountGroup GroupOf(this AccountKind kind) => kind switch
    {
        AccountKind.Checking or AccountKind.Savings or AccountKind.Cash or AccountKind.Investment => AccountGroup.Asset,
        AccountKind.CreditCard or AccountKind.Loan or AccountKind.Mortgage => AccountGroup.Liability,
        AccountKind.Expense or AccountKind.Revenue => AccountGroup.External,
        _ => throw new DomainException("Tipo de cuenta no válido."),
    };
}
