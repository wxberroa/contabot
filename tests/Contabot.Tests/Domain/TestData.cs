using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;

namespace Contabot.Tests.Domain;

internal static class TestData
{
    public static readonly DateOnly Day = new(2026, 12, 1);
    public static Money Eur(decimal amount) => Money.Of(amount, Currency.Eur);

    public static Account Own(string name, AccountKind kind, decimal opening = 0m) =>
        Account.Open(name, kind, Currency.Eur, Eur(opening));

    public static Account External(string name, AccountKind kind) => Account.Open(name, kind, Currency.Eur);
}
