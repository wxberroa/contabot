using Contabot.Application.Transactions;

namespace Contabot.Tests.Ingest;

public class MerchantMatchTests
{
    [Theory]
    [InlineData("LAB REF HIGUEY BONAO", "lab ref higuey bonao")]
    [InlineData("Supermercado Nacional", "NACIONAL")]
    [InlineData("Farmacia Carol", "FARMACIA CAROL #12")]
    [InlineData("Café Sol", "Cafe Sol")]
    [InlineData("LAB REF HIGUEY", "Laboratorio Referencia Higüey")]
    public void Parecidos(string a, string b) => Assert.True(MerchantMatch.Similar(a, b));

    [Theory]
    [InlineData("Farmacia Carol", "Supermercado Nacional")]
    [InlineData("Uber", "Netflix")]
    [InlineData("", "Netflix")]
    [InlineData("Bus 12", "Bus 13")]
    public void Distintos(string a, string b) => Assert.False(MerchantMatch.Similar(a, b));
}
