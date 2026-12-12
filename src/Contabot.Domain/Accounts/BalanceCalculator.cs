using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Accounts;

/// <summary>
/// Servicio de dominio puro: única fuente de verdad de la regla de saldos.
///   saldo = apertura (con signo) + entradas − salidas
/// El saldo de apertura de una deuda se toma en negativo.
///   Compra con tarjeta  → sale de la tarjeta  → la deuda crece (saldo más negativo).
///   Pago de la tarjeta  → entra en la tarjeta → la deuda baja (saldo hacia 0).
/// </summary>
public static class BalanceCalculator
{
    public static Money SignedBalance(Account account, Money inflow, Money outflow)
    {
        if (account.Group == AccountGroup.External)
            throw new DomainException("Las cuentas externas no tienen saldo.");

        var opening = account.Group == AccountGroup.Liability
            ? account.OpeningBalance.Negate()
            : account.OpeningBalance;
        return opening + inflow - outflow;
    }

    /// <summary>Deuda pendiente (positiva) de una cuenta de pasivo; 0 si está a favor.</summary>
    public static Money AmountOwed(Account account, Money inflow, Money outflow)
    {
        if (account.Group != AccountGroup.Liability)
            throw new DomainException("Solo las cuentas de pasivo tienen deuda.");
        return SignedBalance(account, inflow, outflow).Negate().Max(Money.Zero(account.Currency));
    }

    /// <summary>Crédito disponible de una tarjeta con límite definido.</summary>
    public static Money? AvailableCredit(Account card, Money inflow, Money outflow) =>
        card.Kind != AccountKind.CreditCard
            ? throw new DomainException("Solo aplica a tarjetas de crédito.")
            : card.CreditCardTerms is null
                ? null
                : card.CreditCardTerms.CreditLimit - AmountOwed(card, inflow, outflow);
}
